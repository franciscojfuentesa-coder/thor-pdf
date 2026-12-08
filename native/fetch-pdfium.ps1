#Requires -Version 5.1
<#
.SYNOPSIS
  Descarga y verifica pdfium.dll (win-x64, compilación SIN motor JavaScript V8).

.DESCRIPTION
  Origen: proyecto pdfium-binaries (https://github.com/bblanchon/pdfium-binaries),
  que compila PDFium de Google sin modificaciones.

  La versión y el hash SHA-256 quedan fijados en native/pdfium/pdfium.lock.json.
  - Si el archivo de bloqueo existe, se descarga EXACTAMENTE esa versión y se aborta si el hash no coincide.
  - Si no existe (primera vez), se usa la última versión publicada, se calcula su hash y se crea el bloqueo.
    Ese primer fijado debe revisarse y confirmarse en Git (confianza en el primer uso, documentado en ADR-0002).
#>
[CmdletBinding()]
param(
    [string]$Tag
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$lockPath = Join-Path $root 'pdfium\pdfium.lock.json'
$targetDir = Join-Path $root 'pdfium\win-x64'
$asset = 'pdfium-win-x64.tgz'
$repo = 'bblanchon/pdfium-binaries'

$lock = $null
if (Test-Path $lockPath) {
    $lock = Get-Content $lockPath -Raw | ConvertFrom-Json
    if (-not $Tag) { $Tag = $lock.tag }
}

if (-not $Tag) {
    Write-Host "Sin archivo de bloqueo: consultando la última versión de $repo…"
    $headers = @{ 'User-Agent' = 'thor-pdf-build' }
    if ($env:GITHUB_TOKEN) { $headers['Authorization'] = "Bearer $env:GITHUB_TOKEN" }
    $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/latest" -Headers $headers
    $Tag = $release.tag_name
}

$dll = Join-Path $targetDir 'pdfium.dll'
if ($lock -and $lock.tag -eq $Tag -and (Test-Path $dll)) {
    $current = (Get-FileHash $dll -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($current -eq $lock.dllSha256) {
        Write-Host "pdfium.dll $Tag ya presente y verificado."
        exit 0
    }
}

$url = "https://github.com/$repo/releases/download/$([uri]::EscapeDataString($Tag))/$asset"
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("thorpdf-pdfium-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    $archive = Join-Path $tmp $asset
    Write-Host "Descargando $url"
    Invoke-WebRequest -Uri $url -OutFile $archive -UseBasicParsing
    $archiveHash = (Get-FileHash $archive -Algorithm SHA256).Hash.ToLowerInvariant()

    if ($lock -and $lock.tag -eq $Tag) {
        if ($archiveHash -ne $lock.archiveSha256) {
            throw "El hash SHA-256 del archivo descargado ($archiveHash) no coincide con el fijado ($($lock.archiveSha256)). Abortado."
        }
        Write-Host "Hash del archivo verificado."
    }

    # tar.exe viene con Windows 10 1803 y posteriores.
    $extract = Join-Path $tmp 'x'
    New-Item -ItemType Directory -Path $extract | Out-Null
    & tar.exe -xzf $archive -C $extract
    if ($LASTEXITCODE -ne 0) { throw "No se pudo extraer $asset." }

    $srcDll = Join-Path $extract 'bin\pdfium.dll'
    if (-not (Test-Path $srcDll)) { throw "El paquete no contiene bin\pdfium.dll." }

    New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
    Copy-Item $srcDll $dll -Force
    if (Test-Path (Join-Path $extract 'LICENSE')) {
        Copy-Item (Join-Path $extract 'LICENSE') (Join-Path $targetDir 'LICENSE-pdfium.txt') -Force
    }
    if (Test-Path (Join-Path $extract 'licenses')) {
        Copy-Item (Join-Path $extract 'licenses') (Join-Path $targetDir 'licenses') -Recurse -Force
    }
    $dllHash = (Get-FileHash $dll -Algorithm SHA256).Hash.ToLowerInvariant()

    if ($lock -and $lock.tag -eq $Tag -and $lock.dllSha256 -and $dllHash -ne $lock.dllSha256) {
        throw "El hash de pdfium.dll ($dllHash) no coincide con el fijado. Abortado."
    }

    if (-not ($lock -and $lock.tag -eq $Tag)) {
        [ordered]@{
            source        = "https://github.com/$repo"
            tag           = $Tag
            asset         = $asset
            archiveSha256 = $archiveHash
            dllSha256     = $dllHash
            pinnedOn      = (Get-Date -Format 'yyyy-MM-dd')
            note          = 'Fijado en el primer uso. Revisar y confirmar en Git.'
        } | ConvertTo-Json | Set-Content -Path $lockPath -Encoding UTF8
        Write-Warning "Se creó $lockPath con la versión $Tag. Revíselo y confírmelo en Git."
    }
    Write-Host "pdfium.dll $Tag listo (SHA-256 $dllHash)."
}
finally {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
