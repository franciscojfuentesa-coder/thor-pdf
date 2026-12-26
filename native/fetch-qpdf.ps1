#Requires -Version 5.1
<#
.SYNOPSIS
  Descarga y verifica qpdf (compilación oficial mingw64 para Windows x64) y deja sus DLL en native/qpdf/win-x64.

.DESCRIPTION
  Origen: https://github.com/qpdf/qpdf (licencia Apache-2.0). THOR PDF usa la API en C de libqpdf dentro del motor
  aislado para cifrar documentos (PDFium no sabe cifrar).

  - Con native/qpdf/qpdf.lock.json se descarga EXACTAMENTE esa versión y se aborta si el hash no coincide.
  - Sin él (primera vez) se usa la última versión publicada y se comprueba contra el resumen SHA-256 que publica
    GitHub para el archivo; se informa el hash para fijarlo en el bloqueo (confianza en el primer uso, ADR-0002).
#>
[CmdletBinding()]
param([string]$Tag)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $root 'Descargar.ps1')
$lockPath = Join-Path $root 'qpdf\qpdf.lock.json'
$targetDir = Join-Path $root 'qpdf\win-x64'
$marker = Join-Path $targetDir '.version'
$repo = 'qpdf/qpdf'

$lock = $null
if (Test-Path $lockPath) {
    $lock = Get-Content $lockPath -Raw | ConvertFrom-Json
    if (-not $Tag) { $Tag = $lock.tag }
}

if ($lock -and (Test-Path $marker) -and ((Get-Content $marker -Raw).Trim() -eq "$($lock.tag) $($lock.archiveSha256)")) {
    Write-Host "qpdf $($lock.tag) ya presente y verificado."
    exit 0
}

# Con la versión, el archivo y el hash fijados no hace falta preguntar nada a la API de GitHub.
if ($lock -and $lock.asset -and $Tag -eq $lock.tag) {
    $asset = [pscustomobject]@{ name = $lock.asset; browser_download_url = "https://github.com/$repo/releases/download/$([uri]::EscapeDataString($Tag))/$($lock.asset)"; digest = $null }
}
else {
$headers = @{ 'User-Agent' = 'thor-pdf-build' }
if ($env:GITHUB_TOKEN) { $headers['Authorization'] = "Bearer $env:GITHUB_TOKEN" }
$releaseUrl = if ($Tag) { "https://api.github.com/repos/$repo/releases/tags/$([uri]::EscapeDataString($Tag))" } else { "https://api.github.com/repos/$repo/releases/latest" }
$release = Invoke-RestMethod -Uri $releaseUrl -Headers $headers
$Tag = $release.tag_name
$asset = $release.assets | Where-Object { $_.name -match '^qpdf-[0-9][0-9.]*-mingw64\.zip$' } | Select-Object -First 1
if (-not $asset) { throw "La versión $Tag de qpdf no tiene el paquete mingw64 para Windows." }
if ($lock -and $lock.asset -and $lock.asset -ne $asset.name) { throw "El paquete de qpdf no coincide con el bloqueo ($($asset.name) ≠ $($lock.asset))." }
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("thorpdf-qpdf-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    $archive = Join-Path $tmp $asset.name
    $hash = Get-Download $asset.browser_download_url $archive $(if ($lock) { $lock.archiveSha256 })
    if ($lock) { Write-Host 'Hash del archivo verificado.' }
    elseif ($asset.digest) {
        if ($asset.digest -ne "sha256:$hash") { throw "Hash de qpdf distinto del publicado por GitHub: $hash ≠ $($asset.digest)" }
        Write-Host "::notice::qpdf $Tag ($($asset.name)) sha256 $hash — fijar en native/qpdf/qpdf.lock.json"
    }
    else {
        Write-Host "::warning::qpdf $Tag sin resumen publicado por GitHub; sha256 $hash — fijar en native/qpdf/qpdf.lock.json"
    }

    $extract = Join-Path $tmp 'x'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::ExtractToDirectory($archive, $extract)
    $dlls = Get-ChildItem $extract -Recurse -Filter *.dll | Where-Object { $_.Directory.Name -eq 'bin' }
    if (-not ($dlls | Where-Object { $_.Name -like '*qpdf*' })) { throw 'El paquete de qpdf no trae libqpdf.' }

    if (Test-Path $targetDir) { Remove-Item $targetDir -Recurse -Force }
    New-Item -ItemType Directory -Path $targetDir | Out-Null
    $dlls | ForEach-Object { Copy-Item $_.FullName $targetDir }
    $license = Get-ChildItem $extract -Recurse -File | Where-Object { $_.Name -match '^(LICENSE|Artistic)' } | Select-Object -First 1
    if ($license) { Copy-Item $license.FullName (Join-Path $targetDir 'LICENSE-qpdf.txt') }
    Set-Content -Path $marker -Value "$Tag $hash" -Encoding ascii
    Write-Host "qpdf $Tag listo: $((Get-ChildItem $targetDir -Filter *.dll).Name -join ', ')"
}
finally {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
