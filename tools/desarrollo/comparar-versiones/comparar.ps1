<#
.SYNOPSIS
  Compara versiones de THOR en la misma máquina, con documentos ficticios.
.DESCRIPTION
  Compila todas y después alterna una ronda de cada una (un proceso nuevo por ronda), girando el orden, para que lo que cambie en la
  máquina las afecte por igual. Los resultados quedan en -Out; los resume resumen.py, que compara con la primera.
  Documentos: imagenes-300 o texto-100 (MB: abrir, saltar, guardar y cerrar), limite-511 (MB), navegar-texto-500, navegar-escaneo-100,
  navegar-mixto-1000 (páginas: rueda, saltos y zoom), pestanas (1, 3, 5 y 10 documentos) y ciclos-imagenes-300 (abrir, editar, guardar y cerrar 20 veces).
.EXAMPLE
  ./comparar.ps1 -Variants ([ordered]@{ 'v1.3.5' = '..\v135'; actual = '.' }) -Work D:\medir -Document imagenes-500 -Out resultados.csv
#>
param([System.Collections.IDictionary]$Variants, [string]$Work, [string]$Out, [string]$Document = 'imagenes-100', [int]$Rounds = 9)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Work | Out-Null
$roots = [ordered]@{}
foreach ($name in $Variants.Keys) { $roots[$name] = (Resolve-Path $Variants[$name]).Path }

foreach ($root in $roots.Values) {
    foreach ($file in 'LargeDocumentMeasure.cs', 'ViewerMeasure.cs') { Copy-Item (Join-Path $PSScriptRoot $file) (Join-Path $root "tests\ThorPdf.App.Tests\$file") }
    dotnet build (Join-Path $root 'tests\ThorPdf.App.Tests') -c Release -v quiet -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) { throw "No compiló: $root" }
}

function Measure-Round([string]$root, [string]$test, [hashtable]$vars) {
    foreach ($key in $vars.Keys) { Set-Item "env:$key" $vars[$key] }
    $log = dotnet test (Join-Path $root 'tests\ThorPdf.App.Tests') -c Release --no-build --filter "FullyQualifiedName=ThorPdf.App.Tests.$test" 2>&1
    $ok = $LASTEXITCODE -eq 0
    foreach ($key in $vars.Keys) { Remove-Item "env:$key" }
    if (-not $ok) { Write-Host ($log | Out-String); throw "Falló $test en $root" }
}

$last = @($roots.Values)[-1]
$generator = 'LargeDocumentMeasure.Generate'
$test = 'LargeDocumentMeasure.Measure'
$variable = 'THOR_MEDIR'
$source = $Document
if ($Document -like 'navegar-*') { $generator = 'ViewerMeasure.GeneratePages'; $test = 'ViewerMeasure.Navigate'; $variable = 'THOR_NAVEGAR' }
if ($Document -eq 'pestanas') { $source = 'pestanas-mixto-100'; $generator = 'ViewerMeasure.GeneratePages'; $test = 'ViewerMeasure.ManyTabs'; $variable = 'THOR_PESTANAS' }
if ($Document -like 'ciclos-*') { $source = $Document.Substring(7); $test = 'ViewerMeasure.Cycles'; $variable = 'THOR_CICLOS' }
Measure-Round $last $generator @{ THOR_GENERAR = $Work; THOR_DOCUMENTO = $source }
$pdf = Join-Path $Work "$source.pdf"
Write-Host ("  {0}: {1:N1} MB" -f $source, ((Get-Item $pdf).Length / 1MB))
$result = Join-Path $Work 'ronda.txt'

if ($Document -like 'limite*') {
    foreach ($name in $roots.Keys) {
        try { Measure-Round $roots[$name] 'LargeDocumentMeasure.OverTheLimit' @{ THOR_LIMITE = $pdf; THOR_MEDIR_SALIDA = $result } }
        catch { Write-Host "[LIMITE] ${name}: la prueba no terminó" }
        Write-Host "[LIMITE] ${name}: $(Get-Content $result -Raw -Encoding UTF8)"
    }
    exit 0
}

'documento;ronda;variante;valores' | Set-Content $Out -Encoding UTF8
$names = @($roots.Keys)
$first = if ($Rounds -gt 1) { 0 } else { 1 } # la 0 es de calentamiento y no se cuenta
foreach ($round in $first..$Rounds) {
    for ($i = 0; $i -lt $names.Count; $i++) {
        $name = $names[($i + $round) % $names.Count]
        Measure-Round $roots[$name] $test @{ $variable = $pdf; THOR_MEDIR_SALIDA = $result }
        if ($round -gt 0) { "$Document;$round;$name;$(Get-Content $result -Raw)" | Add-Content $Out -Encoding UTF8 }
    }
    Write-Host "Ronda $round terminada: $(Get-Date -Format HH:mm:ss)"
}
