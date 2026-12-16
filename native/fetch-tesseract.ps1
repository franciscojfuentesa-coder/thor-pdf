#Requires -Version 5.1
<#
.SYNOPSIS
  Descarga y verifica Tesseract OCR (instalador oficial para Windows x64) y los datos de idioma español e inglés,
  y deja lo necesario en native/tesseract/win-x64 (DLL) y native/tesseract/win-x64/tessdata.

.DESCRIPTION
  Origen: https://github.com/tesseract-ocr/tesseract (Apache-2.0) y https://github.com/tesseract-ocr/tessdata_fast
  (Apache-2.0). Todo está fijado en native/tesseract/tesseract.lock.json: la URL y el SHA-256 del instalador, la
  lista exacta de DLL necesarias (libtesseract y sus dependencias; se omiten las herramientas de entrenamiento) y
  el commit y el SHA-256 de cada archivo de idioma. Si algún hash no coincide, la compilación se detiene.
  El instalador no se ejecuta: se abre como archivo con 7-Zip.
#>
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$lock = Get-Content (Join-Path $root 'tesseract\tesseract.lock.json') -Raw | ConvertFrom-Json
$targetDir = Join-Path $root 'tesseract\win-x64'
$marker = Join-Path $targetDir '.version'
$expected = "$($lock.version) $($lock.installerSha256) $($lock.tessdataCommit)"

if ((Test-Path $marker) -and ((Get-Content $marker -Raw).Trim() -eq $expected)) {
    Write-Host "Tesseract $($lock.version) ya presente y verificado."
    exit 0
}

$sevenZip = @("$env:ProgramFiles\7-Zip\7z.exe", "${env:ProgramFiles(x86)}\7-Zip\7z.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $sevenZip) { $sevenZip = (Get-Command 7z -ErrorAction SilentlyContinue).Source }
if (-not $sevenZip) { throw 'Hace falta 7-Zip para abrir el instalador de Tesseract (winget install 7zip.7zip).' }

function Get-Verified([string]$Url, [string]$Path, [string]$Sha256) {
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        try {
            Invoke-WebRequest -Uri $Url -OutFile $Path -UseBasicParsing -Headers @{ 'User-Agent' = 'thor-pdf-build' }
            break
        }
        catch {
            if ($attempt -eq 3) { throw }
            Start-Sleep -Seconds (5 * $attempt)
        }
    }
    $hash = (Get-FileHash $Path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($hash -ne $Sha256) { throw "Hash distinto del fijado para $Url : $hash ≠ $Sha256" }
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("thorpdf-tess-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    $setup = Join-Path $tmp 'setup.exe'
    Write-Host "Descargando $($lock.installerUrl)"
    Get-Verified $lock.installerUrl $setup $lock.installerSha256
    $extract = Join-Path $tmp 'x'
    & $sevenZip x -y "-o$extract" $setup | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "7-Zip no pudo abrir el instalador (código $LASTEXITCODE)." }

    if (Test-Path $targetDir) { Remove-Item $targetDir -Recurse -Force }
    New-Item -ItemType Directory -Path (Join-Path $targetDir 'tessdata') -Force | Out-Null
    foreach ($dll in $lock.dlls) {
        $source = Join-Path $extract $dll
        if (-not (Test-Path $source)) { throw "El instalador de Tesseract no trae $dll." }
        Copy-Item $source $targetDir
    }
    $license = Join-Path $extract 'doc\LICENSE'
    if (Test-Path $license) { Copy-Item $license (Join-Path $targetDir 'LICENSE-tesseract.txt') }

    foreach ($entry in $lock.tessdata.PSObject.Properties) {
        $url = "https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/$($lock.tessdataCommit)/$($entry.Name)"
        Write-Host "Descargando $url"
        Get-Verified $url (Join-Path $targetDir "tessdata\$($entry.Name)") $entry.Value
    }
    Set-Content -Path $marker -Value $expected -Encoding ascii
    Write-Host "Tesseract $($lock.version) listo: $($lock.dlls.Count) DLL e idiomas $((($lock.tessdata.PSObject.Properties).Name -replace '\.traineddata','') -join ', ')."
}
finally {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
