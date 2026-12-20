#Requires -Version 5.1
<#
.SYNOPSIS
  Genera la SBOM (CycloneDX 1.5, JSON) de la versión portable de THOR PDF a partir de lo que realmente se publica.

.DESCRIPTION
  Inventario sin herramientas externas:
  - cada DLL nativa (PDFium, qpdf y sus bibliotecas, Tesseract y sus 33 bibliotecas, el traductor) con su versión de
    archivo y SHA-256; las bibliotecas conocidas llevan su CPE para que Grype las cruce con la base NVD;
  - los paquetes de ejecución de .NET incluidos (según ThorPdf.deps.json) como paquetes NuGet;
  - los datos de idioma del OCR y los modelos del traductor, con su SHA-256 fijado.
  La SBOM no contiene datos del usuario ni rutas del equipo de compilación.

.EXAMPLE
  ./tools/New-Sbom.ps1 -PublishDir artifacts/THOR-PDF-x-win-x64-portable -Version 0.4.0 -Output artifacts/sbom.cdx.json
#>
param(
    [Parameter(Mandatory)] [string]$PublishDir,
    [Parameter(Mandatory)] [string]$Version,
    [Parameter(Mandatory)] [string]$Output
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$PublishDir = (Resolve-Path $PublishDir).Path

# Vendor:producto de NVD para las bibliotecas conocidas (nombre de archivo → CPE sin versión).
$cpeMap = [ordered]@{
    '^pdfium'            = $null   # PDFium no usa versiones propias en NVD: se revisa por las notas de Chromium.
    'qpdf'               = 'qpdf_project:qpdf'
    '^libtesseract'      = 'tesseract_project:tesseract'
    '^libleptonica'      = 'leptonica:leptonica'
    '^libcurl'           = 'haxx:libcurl'
    '^libssh2'           = 'libssh2:libssh2'
    '^libarchive'        = 'libarchive:libarchive'
    '^libpng'            = 'libpng:libpng'
    '^libtiff'           = 'libtiff:libtiff'
    '^libjpeg'           = 'libjpeg-turbo:libjpeg-turbo'
    '^libwebp'           = 'webmproject:libwebp'
    '^libopenjp2'        = 'uclouvain:openjpeg'
    '^libgif'            = 'giflib_project:giflib'
    '^zlib1'             = 'zlib:zlib'
    '^liblzma'           = 'tukaani:xz'
    '^libzstd'           = 'facebook:zstandard'
    '^liblz4'            = 'lz4_project:lz4'
    '^libbz2'            = 'bzip:bzip2'
    '^libexpat'          = 'libexpat_project:libexpat'
    '^libidn2'           = 'gnu:libidn2'
    '^libbrotli'         = 'google:brotli'
    '^libiconv'          = 'gnu:libiconv'
    '^libintl'           = 'gnu:gettext'
    '^libunistring'      = 'gnu:libunistring'
    '^libpsl'            = 'libpsl_project:libpsl'
    '^libdeflate'        = 'libdeflate_project:libdeflate'
    '^libstdc\+\+|^libgcc' = 'gnu:gcc'
}

function Get-Sha256([string]$path) { (Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant() }

function Get-FileVersion([string]$path) {
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($path)
    foreach ($v in @($info.ProductVersion, $info.FileVersion)) {
        if ($v -and $v.Trim() -match '^\d+(\.\d+)*') { return $Matches[0] }
    }
    return $null
}

$components = [Collections.Generic.List[object]]::new()

function Add-Native([IO.FileInfo]$file, [string]$group, [string]$knownVersion) {
    $name = [IO.Path]::GetFileNameWithoutExtension($file.Name)
    $version = if ($knownVersion) { $knownVersion } else { Get-FileVersion $file.FullName }
    $relative = $file.FullName.Substring($PublishDir.Length).TrimStart('\', '/') -replace '\\', '/'
    $c = [ordered]@{
        type    = 'library'
        'bom-ref' = "native:$relative"
        group   = $group
        name    = $name
        hashes  = @(@{ alg = 'SHA-256'; content = (Get-Sha256 $file.FullName) })
        properties = @(@{ name = 'thor:path'; value = $relative })
    }
    if ($version) {
        $c.version = $version
        $c.purl = "pkg:generic/$($name.ToLowerInvariant())@$version"
        foreach ($pattern in $cpeMap.Keys) {
            if ($name -match $pattern) {
                if ($cpeMap[$pattern]) { $c.cpe = "cpe:2.3:a:$($cpeMap[$pattern]):$($version):*:*:*:*:*:*:*" }
                break
            }
        }
    }
    $components.Add($c)
}

# Versiones fijadas en los archivos de bloqueo (más fiables que el recurso de versión de algunas DLL).
$pdfiumLock = Get-Content (Join-Path $root 'native/pdfium/pdfium.lock.json') -Raw | ConvertFrom-Json
$qpdfLock = Get-Content (Join-Path $root 'native/qpdf/qpdf.lock.json') -Raw | ConvertFrom-Json
$tessLock = Get-Content (Join-Path $root 'native/tesseract/tesseract.lock.json') -Raw | ConvertFrom-Json
$bergLock = Get-Content (Join-Path $root 'native/bergamot/bergamot.lock.json') -Raw | ConvertFrom-Json
$qpdfVersion = $qpdfLock.tag.TrimStart('v')

# DLL nativas: PDFium en la carpeta principal; qpdf y sus bibliotecas MinGW en la carpeta «qpdf». Las de .NET
# (firmadas por Microsoft) se describen abajo por paquete.
foreach ($f in Get-ChildItem $PublishDir -Filter pdfium.dll -File) { Add-Native $f 'pdfium' $pdfiumLock.pdfiumVersion }
foreach ($f in Get-ChildItem (Join-Path $PublishDir 'qpdf') -Filter *.dll -File) {
    if ($f.Name -like '*qpdf*') { Add-Native $f 'qpdf' $qpdfVersion; continue }
    Add-Native $f 'qpdf (dependencias)' $null
}
foreach ($f in Get-ChildItem (Join-Path $PublishDir 'ocr') -Filter *.dll -File) {
    # Sustitutos propios de libcurl y libarchive (native/tesseract/stubs): no son esas bibliotecas.
    if ($f.Length -lt 16KB -and $f.Name -match '^(libcurl-4|libarchive-13)\.dll$') { Add-Native $f 'thor-pdf (sustituto)' $null; continue }
    Add-Native $f 'tesseract' ($(if ($f.Name -like 'libtesseract*') { $tessLock.version } else { $null }))
}
foreach ($f in Get-ChildItem (Join-Path $PublishDir 'traductor') -Filter *.dll -File) {
    Add-Native $f 'bergamot' "0.0.0-$($bergLock.translationsCommit.Substring(0, 12))"
}

# Datos y modelos (no ejecutables, pero se distribuyen y verifican).
foreach ($p in $tessLock.tessdata.PSObject.Properties) {
    $components.Add([ordered]@{
        type = 'data'; 'bom-ref' = "data:tessdata/$($p.Name)"; group = 'tesseract'; name = $p.Name; version = $tessLock.tessdataCommit
        hashes = @(@{ alg = 'SHA-256'; content = $p.Value }); licenses = @(@{ license = @{ id = 'Apache-2.0' } })
    })
}
foreach ($pair in $bergLock.models.PSObject.Properties) {
    foreach ($kind in 'model', 'lex', 'vocab') {
        $m = $pair.Value.$kind
        $components.Add([ordered]@{
            type = 'machine-learning-model'; 'bom-ref' = "model:$($pair.Name)/$kind"; group = 'bergamot'
            name = "translations-$($pair.Name)-$kind"; version = $pair.Value.version
            hashes = @(@{ alg = 'SHA-256'; content = $m.sha256 }); licenses = @(@{ license = @{ id = 'MPL-2.0' } })
        })
    }
}

# Paquetes de ejecución de .NET incluidos en la versión autocontenida (los que Grype cruza con los avisos de GitHub).
foreach ($deps in Get-ChildItem $PublishDir -Filter '*.deps.json' -File) {
    $json = Get-Content $deps.FullName -Raw | ConvertFrom-Json
    foreach ($lib in $json.libraries.PSObject.Properties) {
        if ($lib.Value.type -notin 'runtimepack', 'package') { continue }
        $id, $ver = $lib.Name -split '/', 2
        $id = $id -replace '^runtimepack\.', ''
        $ref = "nuget:$id@$ver"
        if ($components | Where-Object { $_.'bom-ref' -eq $ref }) { continue }
        $components.Add([ordered]@{ type = 'framework'; 'bom-ref' = $ref; group = 'dotnet'; name = $id; version = $ver; purl = "pkg:nuget/$id@$ver" })
    }
}

$bom = [ordered]@{
    bomFormat    = 'CycloneDX'
    specVersion  = '1.5'
    serialNumber = "urn:uuid:$([guid]::NewGuid())"
    version      = 1
    metadata     = [ordered]@{
        timestamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
        tools     = @(@{ vendor = 'THOR PDF'; name = 'tools/New-Sbom.ps1' })
        component = [ordered]@{
            type = 'application'; 'bom-ref' = 'thor-pdf'; name = 'THOR PDF'; version = $Version
            licenses = @(@{ license = @{ id = 'Apache-2.0' } }); purl = "pkg:github/franciscojfuentesa-coder/thor-pdf@v$Version"
        }
    }
    components   = $components
}
$bom | ConvertTo-Json -Depth 8 | Set-Content $Output -Encoding utf8
$withCpe = ($components | Where-Object { $_.cpe }).Count
Write-Host "SBOM: $($components.Count) componentes ($withCpe con CPE) → $Output"
