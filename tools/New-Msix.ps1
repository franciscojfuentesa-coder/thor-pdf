#Requires -Version 7
<#
.SYNOPSIS
  Empaqueta la publicación de THOR PDF como MSIX (sin firmar, para la Microsoft Store) y, para pruebas locales, dos
  copias firmadas con un certificado de prueba generado en el momento (versión N y N+1, para probar la actualización).

.DESCRIPTION
  - La Store vuelve a firmar el paquete con un certificado de Microsoft: el MSIX para la Store va sin firma.
  - Las copias de prueba solo se instalan donde se confíe en el certificado de prueba (.cer). Úselas en Windows
    Sandbox, nunca en un equipo real: el certificado se genera en cada compilación y su clave se descarta.
  - Sin herramientas de pago: makeappx.exe y signtool.exe del SDK de Windows (incluido en los ejecutores de GitHub).
#>
param(
    [Parameter(Mandatory)] [string]$PublishDir,
    [Parameter(Mandatory)] [string]$Version,          # 1.0.0, 1.0.0-rc.1 …
    [Parameter(Mandatory)] [string]$OutputDir,
    [string]$IdentityName = 'THORPDF.Pruebas',
    [string]$Publisher = 'CN=THOR PDF Pruebas',
    [string]$PublisherDisplayName = 'Francisco Caudillo Fuentes'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)

# MSIX exige cuatro números.
# - Store: el cuarto número es de uso de la Store y debe ser 0 (si no, la Store rechaza el paquete): 1.0.0 → 1.0.0.0.
#   Las versiones de la Store suben con los tres primeros números (1.0.0 → 1.0.1 …); las candidatas no se envían.
# - Pruebas (instalación local con certificado de prueba): 1.0.0-rc.3 → 1.0.0.3; 1.0.0 → 1.0.0.100, para que la
#   final quede por encima de sus candidatas al probar la actualización. Una corrección (beta.2.1) usa el número de su beta.
if ($Version -notmatch '^(\d+)\.(\d+)\.(\d+)(?:-[A-Za-z]+\.?(\d+)(?:\.\d+)?)?$') { throw "Versión no reconocida: $Version" }
$storeVersion = "$($Matches[1]).$($Matches[2]).$($Matches[3]).0"
$revision = if ($Matches[4]) { [int]$Matches[4] } else { 100 }
$msixVersion = "$($Matches[1]).$($Matches[2]).$($Matches[3]).$revision"

$kit = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
    Sort-Object { [version]($_.Directory.Parent.Name) } -Descending | Select-Object -First 1
if (-not $kit) { throw 'No se encontró makeappx.exe (SDK de Windows).' }
$makeappx = $kit.FullName
$signtool = Join-Path $kit.DirectoryName 'signtool.exe'
$makepri = Join-Path $kit.DirectoryName 'makepri.exe'

function New-Layout([string]$version) {
    $layout = Join-Path $OutputDir "msix-layout-$version"
    if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
    Copy-Item $PublishDir $layout -Recurse
    Copy-Item (Join-Path $root 'packaging\msix\Assets') (Join-Path $layout 'Assets') -Recurse
    $manifest = (Get-Content (Join-Path $root 'packaging\msix\AppxManifest.template.xml') -Raw).
        Replace('{{IDENTITY_NAME}}', $IdentityName).Replace('{{PUBLISHER}}', [Security.SecurityElement]::Escape($Publisher)).
        Replace('{{PUBLISHER_DISPLAY_NAME}}', [Security.SecurityElement]::Escape($PublisherDisplayName)).Replace('{{VERSION}}', $version)
    Set-Content (Join-Path $layout 'AppxManifest.xml') $manifest -Encoding utf8
    New-ResourceIndex $layout
    return $layout
}

# Índice de recursos (resources.pri). Sin él Windows no encuentra las variantes por tamaño de los íconos
# (Assets\*.targetsize-NN*.png) y estira siempre la imagen base: el ícono de los PDF se veía pequeño en el
# Explorador. Se indexan solo la carpeta Assets y los textos del paquete (Strings, español e inglés), no los binarios.
function New-ResourceIndex([string]$layout) {
    $work = Join-Path $OutputDir "pri-$([guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Force $work | Out-Null
    try {
        Copy-Item (Join-Path $layout 'Assets') (Join-Path $work 'Assets') -Recurse
        Copy-Item (Join-Path $root 'packaging\msix\Strings') (Join-Path $work 'Strings') -Recurse
        Copy-Item (Join-Path $layout 'AppxManifest.xml') $work
        $config = Join-Path $work 'priconfig.xml'
        & $makepri createconfig /cf $config /dq es-CL /pv 10.0.0 /o | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "makepri createconfig falló ($LASTEXITCODE)." }
        # Un solo resources.pri con los dos idiomas: sin esto makepri aparta el inglés para un paquete de recursos separado.
        [xml]$xml = Get-Content $config -Raw
        if ($xml.resources['packaging']) { [void]$xml.resources.RemoveChild($xml.resources['packaging']); $xml.Save($config) }
        & $makepri new /pr $work /cf $config /mn (Join-Path $work 'AppxManifest.xml') /of (Join-Path $layout 'resources.pri') /o | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "makepri new falló ($LASTEXITCODE)." }
        $dump = Join-Path $work 'resources.pri.xml'
        & $makepri dump /if (Join-Path $layout 'resources.pri') /of $dump /dt Detailed /o | Out-Null
        $text = Get-Content $dump -Raw
        foreach ($needed in @('Square44x44Logo.targetsize-256_altform-unplated.png', 'PdfFileLogo.targetsize-256_altform-unplated.png',
                'Lector y editor de PDF seguro', 'Secure, private, local PDF reader', 'Documento PDF', 'PDF document')) {
            if ($text -notmatch [regex]::Escape($needed)) { throw "resources.pri no incluye $needed." }
        }
    }
    finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
}

function Pack([string]$layout, [string]$file) {
    & $makeappx pack /d $layout /p $file /o /h SHA256 | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "makeappx falló ($LASTEXITCODE)." }
}

New-Item -ItemType Directory -Force $OutputDir | Out-Null
$name = "THOR-PDF-$Version"

# 1. Para la Store: sin firma.
$layout = New-Layout $storeVersion
$store = Join-Path $OutputDir "$name-store.msix"
Pack $layout $store
Remove-Item $layout -Recurse -Force
Write-Host "MSIX para la Store: $store (versión $storeVersion, identidad $IdentityName)"

# 2. Para pruebas: firmado con un certificado de prueba nuevo; versión N y N+1 (para probar la actualización).
$cert = New-SelfSignedCertificate -Type Custom -Subject $Publisher -KeyUsage DigitalSignature -FriendlyName 'THOR PDF - solo pruebas' `
    -CertStoreLocation 'Cert:\CurrentUser\My' -NotAfter (Get-Date).AddDays(30) `
    -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
$pfx = Join-Path $env:RUNNER_TEMP "thor-prueba-$([guid]::NewGuid()).pfx"
if (-not $env:RUNNER_TEMP) { $pfx = Join-Path ([IO.Path]::GetTempPath()) "thor-prueba-$([guid]::NewGuid()).pfx" }
$secret = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
$securePwd = ConvertTo-SecureString $secret -AsPlainText -Force
Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $securePwd | Out-Null
Export-Certificate -Cert $cert -FilePath (Join-Path $OutputDir 'THOR-PDF-certificado-de-prueba.cer') | Out-Null
try {
    $parts = $msixVersion.Split('.')
    $next = "$($parts[0]).$($parts[1]).$($parts[2]).$([int]$parts[3] + 1)"
    foreach ($pair in @(@($msixVersion, "$name-prueba.msix"), @($next, "$name-prueba-actualizacion.msix"))) {
        $l = New-Layout $pair[0]
        $file = Join-Path $OutputDir $pair[1]
        Pack $l $file
        & $signtool sign /fd SHA256 /f $pfx /p $secret $file | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "signtool falló ($LASTEXITCODE)." }
        Remove-Item $l -Recurse -Force
    }
}
finally {
    Remove-Item $pfx -Force -ErrorAction SilentlyContinue
    Remove-Item "Cert:\CurrentUser\My\$($cert.Thumbprint)" -ErrorAction SilentlyContinue  # la clave privada se descarta
}
Write-Host "MSIX de prueba firmados ($msixVersion y $next) y certificado de prueba en $OutputDir"
