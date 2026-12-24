<#
.SYNOPSIS
  Compara dos versiones de THOR en la misma máquina, con documentos ficticios de 100 a 500 MB.
.DESCRIPTION
  Compila las dos, y después alterna una ronda de cada una (un proceso nuevo por ronda) para que lo que cambie en la máquina las
  afecte por igual. El orden dentro de cada par también se alterna. Los resultados quedan en -Out; los resume resumen.py.
.EXAMPLE
  ./comparar.ps1 -Reference ..\thor-1.3.5 -Candidate . -Work D:\medir -Out resultados.csv
#>
param([string]$Reference, [string]$Candidate, [string]$Work, [string]$Out, [int]$Rounds = 9)
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'LargeDocumentMeasure.cs'
$variants = [ordered]@{ referencia = (Resolve-Path $Reference).Path; candidata = (Resolve-Path $Candidate).Path }
New-Item -ItemType Directory -Force $Work | Out-Null

foreach ($root in $variants.Values) {
    Copy-Item $source (Join-Path $root 'tests\ThorPdf.App.Tests\LargeDocumentMeasure.cs')
    dotnet build (Join-Path $root 'tests\ThorPdf.App.Tests') -c Release -v quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw "No compiló: $root" }
}

function Measure-Round([string]$root, [string]$test, [hashtable]$vars) {
    foreach ($key in $vars.Keys) { Set-Item "env:$key" $vars[$key] }
    $log = dotnet test (Join-Path $root 'tests\ThorPdf.App.Tests') -c Release --no-build --filter "FullyQualifiedName=ThorPdf.App.Tests.LargeDocumentMeasure.$test" 2>&1
    $ok = $LASTEXITCODE -eq 0
    foreach ($key in $vars.Keys) { Remove-Item "env:$key" }
    if (-not $ok) { Write-Host ($log | Out-String); throw "Falló $test en $root" }
}

Measure-Round $variants.candidata 'Generate' @{ THOR_GENERAR = $Work }
Get-ChildItem $Work -Filter *.pdf | ForEach-Object { Write-Host ("  {0}: {1:N1} MB" -f $_.Name, ($_.Length / 1MB)) }
$result = Join-Path $Work 'ronda.txt'

foreach ($name in $variants.Keys) {
    Measure-Round $variants[$name] 'OverTheLimit' @{ THOR_LIMITE = (Join-Path $Work 'limite-511.pdf'); THOR_MEDIR_SALIDA = $result }
    Write-Host "[LIMITE] ${name}: $(Get-Content $result -Raw -Encoding UTF8)"
}

'documento;ronda;variante;valores' | Set-Content $Out -Encoding UTF8
foreach ($round in 0..$Rounds) { # la 0 es de calentamiento y no se cuenta
    foreach ($doc in Get-ChildItem $Work -Filter *.pdf | Where-Object Name -notlike 'limite*' | Sort-Object Name) {
        $order = @($variants.Keys); if ($round % 2) { [array]::Reverse($order) }
        foreach ($name in $order) {
            Measure-Round $variants[$name] 'Measure' @{ THOR_MEDIR = $doc.FullName; THOR_MEDIR_SALIDA = $result }
            if ($round -gt 0) { "$($doc.BaseName);$round;$name;$(Get-Content $result -Raw)" | Add-Content $Out -Encoding UTF8 }
        }
    }
    Write-Host "Ronda $round terminada: $(Get-Date -Format HH:mm:ss)"
}
