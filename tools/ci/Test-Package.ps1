<#
.SYNOPSIS
  Comprueba el ZIP portable ya cerrado, como lo va a recibir quien lo descargue: huella, contenido, versión y que el programa abra documentos.
#>
param([Parameter(Mandatory)] [string]$Version, [Parameter(Mandatory)] [string]$StoreVersion, [Parameter(Mandatory)] [string]$Zip, [Parameter(Mandatory)] [string]$PublishDir)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Comun.ps1')

$sums = Get-Content (Join-Path $ciRoot 'artifacts/SHA256SUMS.txt')
foreach ($line in $sums) {
    $hash, $file = $line -split '\s+', 2
    if ((Get-FileHash (Join-Path $ciRoot "artifacts/$file") -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hash) { throw "La huella de $file no coincide con SHA256SUMS.txt." }
}

$check = Join-Path $ciRoot 'artifacts/comprobacion'
if (Test-Path $check) { Remove-Item $check -Recurse -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($Zip, $check)
$folder = Join-Path $check (Split-Path $PublishDir -Leaf)
$expected = @(Get-ChildItem $PublishDir -Recurse -File); $found = @(Get-ChildItem $folder -Recurse -File)
if ($expected.Count -ne $found.Count -or ($expected | Measure-Object Length -Sum).Sum -ne ($found | Measure-Object Length -Sum).Sum) { throw "El ZIP no trae lo mismo que se publicó: $($found.Count) archivos de $($expected.Count)." }
foreach ($needed in 'ThorPdf.exe', 'ThorPdf.Worker.exe', 'ThorPdf.Worker.dll', 'pdfium.dll', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.md', 'ocr/libtesseract-5.dll', 'traductor/thorbergamot.dll') {
    if (-not (Test-Path (Join-Path $folder $needed))) { throw "Falta $needed en el ZIP." }
}
$foreign = $found | Where-Object { $_.Name -match '\.(pdb|pdf|trx|log|pfx|cer)$|xunit|Tests\.dll$' }
if ($foreign) { throw "El ZIP trae archivos que no son del programa: $($foreign.Name -join ', ')" }
$visible = (Get-Item (Join-Path $folder 'ThorPdf.exe')).VersionInfo.ProductVersion.Split('+')[0]
if ($visible -ne $Version) { throw "El ZIP trae la versión $visible y se esperaba $Version." }

# El programa del paquete, abierto de verdad: dos mil páginas ficticias en una, dos, cinco y diez pestañas, cada una con su motor aislado.
$report = Join-Path $check 'informe.txt'
$clock = [Diagnostics.Stopwatch]::StartNew()
$thor = Start-Process (Join-Path $folder 'ThorPdf.exe') -ArgumentList '--prueba-memoria', 'generar-2000', "`"$report`"" -PassThru
if (-not $thor.WaitForExit(240000)) {
    $thor.Kill($true)
    throw "El programa del paquete no terminó la prueba en 4 minutos. $(Get-Content "$report.avance" -Tail 5 -ErrorAction SilentlyContinue)"
}
Get-Content $report -Encoding UTF8 | ForEach-Object { Write-Host "[PAQUETE] $_" }
if ($thor.ExitCode -ne 0) { throw "El programa del paquete falló al abrir documentos (código $($thor.ExitCode))." }
New-Item -ItemType Directory -Force (Join-Path $ciRoot 'artifacts/mediciones') | Out-Null
Copy-Item $report (Join-Path $ciRoot 'artifacts/mediciones/paquete-memoria.txt')
Write-Host ("  {0} archivos, versión {1} (Store {2}); el programa abrió y cerró los documentos en {3:0} s." -f $found.Count, $visible, $StoreVersion, $clock.Elapsed.TotalSeconds)
