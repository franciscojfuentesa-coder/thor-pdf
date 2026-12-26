#Requires -Version 5.1
<#
.SYNOPSIS
  Compila, prueba y empaqueta THOR PDF (versión portable win-x64).

.DESCRIPTION
  Sin -Fase hace todo, en orden. GitHub llama a cada fase por separado, para detenerse en la primera que falle y medir cada una (docs/integracion-continua.md):
    Compilar      versiones, motores, paquetes, vulnerabilidades de NuGet y compilación
    Prioritarias  primero las pruebas con más probabilidad de fallar; a la primera que falle, se detiene
    Regresion     la suite completa, siempre entera
    Publicar      carpeta portable y SBOM
    Empaquetar    ZIP, SHA-256 y MSIX, y comprobación de lo que se va a entregar

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\build.ps1
  powershell -ExecutionPolicy Bypass -File .\build.ps1 -SkipTests
#>
[CmdletBinding()]
param(
    [switch]$SkipTests,
    [ValidateSet('Todo', 'Compilar', 'Prioritarias', 'Regresion', 'Publicar', 'Empaquetar')] [string]$Fase = 'Todo',
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

. (Join-Path $root 'tools/ci/Comun.ps1')

function Step($text) { Write-Host "`n==> $text" -ForegroundColor Cyan }
function Run([string]$exe, [string[]]$argList) {
    & $exe @argList
    if ($LASTEXITCODE -ne 0) { throw "Falló: $exe $($argList -join ' ') (código $LASTEXITCODE)" }
}

# Hace una fase, si es la pedida, y anota cuánto duró aunque falle. El trabajo ve las variables de aquí antes que las del guion: por eso llevan nombres que nadie más usa.
function Phase([string]$phaseName, [scriptblock]$phaseWork) {
    if ($Fase -notin 'Todo', $phaseName) { return }
    $phaseStart = [datetime]::UtcNow; $phaseOk = $false
    try { & $phaseWork; $phaseOk = $true }
    finally { Save-Phase $phaseName $phaseStart $phaseOk }
}

# Ejecuta pruebas ya compiladas, sin volver a pasar por MSBuild. Devuelve si todas pasaron. Se corta en la primera que falle: las que siguen podrían quedarse esperando minutos por lo
# que esa dejó a medias, y el aviso llegaría tarde.
function Test-Assemblies([string]$folder, [System.Collections.IDictionary]$filters) {
    $passed = $true
    foreach ($project in $filters.Keys) {
        $dll = Join-Path $root "tests/$project/bin/$Configuration/$($testProjects[$project])/$project.dll"
        $expression = ($filters[$project] | ForEach-Object { "FullyQualifiedName=$_" }) -join '|'
        & dotnet test $dll --filter $expression --logger "trx;LogFilePrefix=$project" --logger 'console;verbosity=normal' --results-directory (Join-Path $root "artifacts/test-results/$folder") -- xUnit.StopOnFail=true | ForEach-Object { Write-Host $_ }
        if ($LASTEXITCODE -ne 0) { $passed = $false }
    }
    return $passed
}

# Antes que nada: enterarse al final de que falta un número costaría una compilación entera.
Step 'Número interno para la Microsoft Store'
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$storeVersion = & (Join-Path $root 'tools\Get-StoreVersion.ps1') -Version $version
Write-Host "  $version va a la Store como $storeVersion"

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

Phase 'Compilar' {
Step 'Comprobando el SDK de .NET 10'
$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
$sdks = if ($dotnet) { & dotnet --list-sdks } else { @() }
if (-not ($sdks | Where-Object { $_ -match '^10\.' })) {
    Write-Host 'No se encontró el SDK de .NET 10. Instálelo con:' -ForegroundColor Yellow
    Write-Host '  winget install Microsoft.DotNet.SDK.10' -ForegroundColor Yellow
    exit 1
}

Step 'Obteniendo y verificando PDFium'
& (Join-Path $root 'native\fetch-pdfium.ps1')
if ($LASTEXITCODE -ne 0) { throw 'No se pudo preparar PDFium.' }

Step 'Obteniendo y verificando qpdf (cifrado)'
& (Join-Path $root 'native\fetch-qpdf.ps1')
if ($LASTEXITCODE -ne 0) { throw 'No se pudo preparar qpdf.' }

Step 'Obteniendo y verificando Tesseract (OCR)'
& (Join-Path $root 'native\fetch-tesseract.ps1')
if ($LASTEXITCODE -ne 0) { throw 'No se pudo preparar Tesseract.' }

Step 'Compilando el traductor local (bergamot) y verificando sus modelos'
pwsh -NoProfile -File (Join-Path $root 'native\build-bergamot.ps1')
if ($LASTEXITCODE -ne 0) { throw 'No se pudo preparar el traductor.' }

Step 'Restaurando paquetes'
Run dotnet @('restore', 'ThorPdf.slnx')

Step 'Buscando vulnerabilidades conocidas en los paquetes NuGet (base de avisos de GitHub)'
$vuln = & dotnet list ThorPdf.slnx package --vulnerable --include-transitive 2>&1 | Out-String
Write-Host $vuln
if ($vuln -match 'has the following vulnerable packages') { throw 'Hay paquetes NuGet con vulnerabilidades conocidas: actualícelos.' }

Step 'Compilando'
Run dotnet @('build', 'ThorPdf.slnx', '-c', $Configuration, '--no-restore')
}

if (-not $SkipTests) { Phase 'Prioritarias' {
    Step 'Eligiendo las pruebas prioritarias'
    & (Join-Path $root 'tools/ci/Select-PriorityTests.ps1')
    foreach ($group in (Read-JsonFile (Join-Path $ciDir 'prioritarias.json')).grupos) {
        if (-not $group.pruebas) { continue }
        Step "Pruebas prioritarias: $($group.grupo) ($(@($group.pruebas).Count))"
        $filters = [ordered]@{}
        foreach ($p in $testProjects.Keys) { $names = @($group.pruebas | Where-Object { $_.proyecto -eq $p } | ForEach-Object { $_.prueba }); if ($names) { $filters[$p] = $names } }
        if (-not (Test-Assemblies "prioritarias-$($group.grupo)" $filters)) { throw "Falló una prueba prioritaria ($($group.grupo)). No se sigue con la suite completa ni con los paquetes." }
    }
} }

if (-not $SkipTests) { Phase 'Regresion' {
    Step 'Ejecutando pruebas'
    $results = Join-Path $root 'artifacts\test-results\completa'
    try {
        Run dotnet @('test', 'ThorPdf.slnx', '-c', $Configuration, '--no-build', '--logger', 'trx', '--results-directory', $results)
    }
    finally {
        # Mediciones de memoria y tiempos que dejan las pruebas: se muestran en el registro aunque alguna prueba falle.
        Get-ChildItem (Join-Path $PSScriptRoot 'artifacts/mediciones') -Filter *.txt -ErrorAction SilentlyContinue |
            ForEach-Object { Get-Content $_.FullName -Encoding UTF8 | ForEach-Object { Write-Host "[MEDICION] $_" } }
    }
} }

$name = "THOR-PDF-$version-win-x64-portable"
$out = Join-Path $root "artifacts\$name"
$sbom = Join-Path $root "artifacts\$name-sbom.cdx.json"

Phase 'Publicar' {
Step 'Publicando versión portable'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

foreach ($proj in @('src\ThorPdf.App\ThorPdf.App.csproj', 'src\ThorPdf.Worker\ThorPdf.Worker.csproj')) {
    Run dotnet @('publish', $proj, '-c', $Configuration, '-r', 'win-x64', '--self-contained', 'true',
        '-p:DebugType=none', '-o', $out)
}

if (-not (Test-Path (Join-Path $out 'pdfium.dll'))) { throw 'pdfium.dll no quedó en la publicación.' }
if (-not (Get-ChildItem (Join-Path $out 'qpdf') -Filter '*qpdf*.dll' -ErrorAction SilentlyContinue)) { throw 'libqpdf no quedó en la publicación (carpeta qpdf).' }
# Ninguna DLL de MinGW en la carpeta principal: en la versión instalada (MSIX) Windows la buscaría antes que la de
# la carpeta de cada motor y Tesseract o qpdf cargarían una copia ajena (error 127).
$mingwRoot = Get-ChildItem $out -File -Filter '*.dll' | Where-Object { $_.Name -match '^(libgcc|libstdc\+\+|libwinpthread)' }
if ($mingwRoot) { throw "Bibliotecas MinGW en la carpeta principal: $($mingwRoot.Name -join ', ')" }

# OCR en su propia carpeta: sus DLL (mingw) no deben mezclarse con las de qpdf, que tienen los mismos nombres.
$ocr = Join-Path $out 'ocr'
Copy-Item (Join-Path $root 'native\tesseract\win-x64') $ocr -Recurse
Remove-Item (Join-Path $ocr '.version') -ErrorAction SilentlyContinue
if (-not (Test-Path (Join-Path $ocr 'libtesseract-5.dll')) -or -not (Test-Path (Join-Path $ocr 'tessdata\spa.traineddata'))) {
    throw 'Tesseract no quedó en la publicación.'
}
& (Join-Path $root 'native\tesseract\Optimize-Ocr.ps1') -OcrDir $ocr -Strict:($env:CI -eq 'true')
if ($LASTEXITCODE -ne 0) { throw 'No se pudo aligerar el OCR.' }

# Traductor: motor, manifiesto (SHA-256) y modelos inglés↔español en su propia carpeta.
$translator = Join-Path $out 'traductor'
Copy-Item (Join-Path $root 'native\bergamot\win-x64') $translator -Recurse
Remove-Item (Join-Path $translator '.version'), (Join-Path $translator '.engine.sha256') -ErrorAction SilentlyContinue
if (-not (Test-Path (Join-Path $translator 'thorbergamot.dll')) -or -not (Test-Path (Join-Path $translator 'manifest.json'))) {
    throw 'El traductor no quedó en la publicación.'
}

# Avisos legales junto a los binarios.
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $out 'LICENSE.txt')
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') $out
Copy-Item (Join-Path $root 'native\pdfium\win-x64\LICENSE-pdfium.txt') $out -ErrorAction SilentlyContinue
Copy-Item (Join-Path $root 'native\qpdf\win-x64\LICENSE-qpdf.txt') (Join-Path $out 'qpdf') -ErrorAction SilentlyContinue

Step 'Tamaño por módulo'
function FolderMb([string]$path) { [math]::Round(((Get-ChildItem $path -Recurse -File | Measure-Object Length -Sum).Sum) / 1MB, 1) }
$sizeTotal = FolderMb $out
$sizeOcr = FolderMb $ocr
$sizeTranslator = FolderMb $translator
Write-Host ("  Total {0} MB · OCR {1} MB · traductor {2} MB · programa, .NET, PDFium y qpdf {3} MB" -f $sizeTotal, $sizeOcr, $sizeTranslator, [math]::Round($sizeTotal - $sizeOcr - $sizeTranslator, 1))

Step 'Generando la SBOM (inventario de componentes, CycloneDX)'
& (Join-Path $root 'tools\New-Sbom.ps1') -PublishDir $out -Version $version -Output $sbom
}

Phase 'Empaquetar' {
Step 'Empaquetando y calculando hashes'
$zip = Join-Path $root "artifacts\$name.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
# Se usa .NET directamente: el módulo Compress-Archive no siempre carga (p. ej. en Windows Sandbox).
# La carpeta raíz del ZIP se llama como el paquete, para descomprimir y abrir ThorPdf.exe sin pasos extra.
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($out, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $true)
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
$sbomHash = (Get-FileHash $sbom -Algorithm SHA256).Hash.ToLowerInvariant()
@("$hash  $name.zip", "$sbomHash  $name-sbom.cdx.json") | Set-Content (Join-Path $root 'artifacts\SHA256SUMS.txt') -Encoding ASCII

# Licencias junto a cada versión (también van dentro del ZIP y del MSIX).
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $root 'artifacts\LICENSE.txt') -Force
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') (Join-Path $root 'artifacts\THIRD-PARTY-NOTICES.md') -Force

if (($IsWindows -or $env:OS -eq 'Windows_NT') -and $PSVersionTable.PSVersion.Major -ge 7) {
    Step 'Empaquetando MSIX (Microsoft Store y copias de prueba firmadas con certificado de prueba)'
    $msixDir = Join-Path $root 'artifacts\msix'
    $msixArgs = @{ PublishDir = $out; Version = $version; StoreVersion = $storeVersion; OutputDir = $msixDir }
    if ($env:MSIX_IDENTITY_NAME) { $msixArgs.IdentityName = $env:MSIX_IDENTITY_NAME }
    if ($env:MSIX_PUBLISHER) { $msixArgs.Publisher = $env:MSIX_PUBLISHER }
    if ($env:MSIX_PUBLISHER_DISPLAY_NAME) { $msixArgs.PublisherDisplayName = $env:MSIX_PUBLISHER_DISPLAY_NAME }
    & (Join-Path $root 'tools\New-Msix.ps1') @msixArgs
    Get-ChildItem $msixDir -File | ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)" } |
        Set-Content (Join-Path $msixDir 'SHA256SUMS-msix.txt') -Encoding ASCII
}

if ($IsWindows -or $env:OS -eq 'Windows_NT') {
    Step 'Comprobando los paquetes que se van a entregar'
    & (Join-Path $root 'tools/ci/Test-Package.ps1') -Version $version -StoreVersion $storeVersion -Zip $zip -PublishDir $out
    if (-not $SkipTests) {
        # La autoprueba de aislamiento de siempre, ahora con el motor que va dentro del paquete.
        $env:THORPDF_PAQUETE = Join-Path $root 'artifacts/comprobacion' | Join-Path -ChildPath $name
        try { if (-not (Test-Assemblies 'paquete' ([ordered]@{ 'ThorPdf.App.Tests' = @('ThorPdf.App.Tests.IsolationTests.TheEngine_CannotReachFilesNetworkProcessesOrTheRegistry') }))) { throw 'El motor del paquete no pasó la autoprueba de aislamiento.' } }
        finally { Remove-Item Env:THORPDF_PAQUETE }
    }
    Remove-Item (Join-Path $root 'artifacts/comprobacion') -Recurse -Force
}

Write-Host "`nListo:" -ForegroundColor Green
Write-Host "  Ejecutable: $out\ThorPdf.exe"
Write-Host "  Paquete:    $zip"
Write-Host "  SHA-256:    $hash"
}
