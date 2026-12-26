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

# El programa del paquete, abierto de verdad con un PDF ficticio: la ventana dice cuántas páginas tiene, y eso solo lo sabe el motor aislado que viene en el mismo paquete.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$sample = Join-Path $check 'ficticio.pdf'
Copy-Item (Join-Path $ciRoot 'tests/ThorPdf.Engine.Tests/Lectores/libreoffice.pdf') $sample
function Get-ShownTexts([int]$id) {
    $mine = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ProcessIdProperty, $id)
    foreach ($window in [Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $mine)) {
        "Ventana: $($window.Current.Name)"
        foreach ($e in $window.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)) { try { $e.Current.Name } catch { } }
    }
}
$clock = [Diagnostics.Stopwatch]::StartNew()
$thor = Start-Process (Join-Path $folder 'ThorPdf.exe') -ArgumentList "`"$sample`"" -PassThru
$opened = $null; $texts = @()
try {
    while (-not $opened -and -not $thor.HasExited -and $clock.Elapsed.TotalSeconds -lt 60) {
        Start-Sleep -Milliseconds 250
        $texts = @(Get-ShownTexts $thor.Id | Where-Object { $_ })
        $opened = $texts | Where-Object { $_ -match 'ficticio\.pdf: \d+ (páginas?|pages?)' } | Select-Object -First 1
    }
    $seconds = $clock.Elapsed.TotalSeconds
    $engine = @(Get-Process ThorPdf.Worker -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($folder, 'OrdinalIgnoreCase') })
    if (-not $opened -or -not $engine) {
        $texts | Select-Object -First 60 | ForEach-Object { Write-Host "[PAQUETE] $_" }
        throw "El programa del paquete no abrió el documento$(if ($thor.HasExited) { ": terminó con el código $($thor.ExitCode)" })."
    }
    [void]$thor.CloseMainWindow()
    if (-not $thor.WaitForExit(20000)) { throw 'El programa del paquete no se cerró.' }
    if ($thor.ExitCode -ne 0) { throw "El programa del paquete terminó con el código $($thor.ExitCode)." }
}
finally { if (-not $thor.HasExited) { $thor.Kill($true) } }
Write-Host ("[PAQUETE] {0} archivos, versión {1} (Store {2}). Abrió «{3}» en {4:0.0} s y se cerró bien." -f $found.Count, $visible, $StoreVersion, $opened, $seconds)
