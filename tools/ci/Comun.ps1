# Lo que comparten la selección, la ejecución y el informe de pruebas. Se carga con «. tools/ci/Comun.ps1». Ver docs/integracion-continua.md.
$ciRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$ciDir = Join-Path $ciRoot 'artifacts/ci'
$historyPath = Join-Path $ciRoot 'artifacts/historial/pruebas.json'
$testProjects = [ordered]@{ 'ThorPdf.Core.Tests' = 'net10.0'; 'ThorPdf.Engine.Tests' = 'net10.0-windows/win-x64'; 'ThorPdf.App.Tests' = 'net10.0-windows/win-x64' }

function Write-JsonFile($value, [string]$path) {
    New-Item -ItemType Directory -Force (Split-Path -Parent $path) | Out-Null
    [IO.File]::WriteAllText($path, (ConvertTo-Json $value -Depth 8), [Text.UTF8Encoding]::new($false))
}

function Read-JsonFile([string]$path) {
    if (-not (Test-Path $path)) { return $null }
    try { return [IO.File]::ReadAllText($path) | ConvertFrom-Json } catch { return $null } # un archivo dañado es como no tenerlo
}

# Anota cuánto duró una fase, haya terminado bien o no.
function Save-Phase([string]$name, [datetime]$start, [bool]$ok) {
    $file = Join-Path $ciDir 'fases.json'
    $phases = @(Read-JsonFile $file | ForEach-Object { $_ } | Where-Object { $_ -and $_.fase -ne $name })
    $phases += [pscustomobject]@{ fase = $name; inicio = $start.ToUniversalTime().ToString('o'); segundos = [math]::Round(([datetime]::UtcNow - $start.ToUniversalTime()).TotalSeconds, 1); bien = $ok }
    Write-JsonFile $phases $file
}

# Las pruebas que hay en el código, sin ejecutarlo: «Espacio.Clase.Método» → texto de la prueba.
function Get-SourceTests([string]$text) {
    $found = [ordered]@{}
    if ($text -notmatch '(?m)^namespace\s+([\w.]+)') { return $found }
    $namespace = $Matches[1]
    $class = $null; $name = $null; $marked = $false
    foreach ($line in $text -split '\r?\n') {
        if ($line -match '^(?:public|internal)\s+(?:\w+\s+)*class\s+(\w+)') { $class = $Matches[1]; $name = $null; continue }
        if ($line -match '^\s*\[(?:\w+,\s*)*(Fact|Theory)\b') { $marked = $true; $name = $null }
        if ($marked -and $line -match '^\s*public\s+(?:async\s+)?[\w<>]+\s+(\w+)\s*\(') { $name = "$namespace.$class.$($Matches[1])"; $found[$name] = ''; $marked = $false }
        if ($name) { $found[$name] += $line.Trim() + "`n" }
    }
    return $found
}

# Resultados de los .trx: un renglón por caso.
function Read-Results([string]$folder) {
    foreach ($file in Get-ChildItem $folder -Recurse -Filter *.trx -ErrorAction SilentlyContinue) {
        $phase = $file.Directory.Name
        try { [xml]$trx = [IO.File]::ReadAllText($file.FullName) } catch { Write-Host "  No se pudo leer $($file.Name)"; continue }
        foreach ($r in $trx.TestRun.Results.UnitTestResult) {
            if (-not $r) { continue }
            $duration = [timespan]::Zero; [void][timespan]::TryParse($r.duration, [ref]$duration)
            [pscustomobject]@{
                Fase = $phase; Caso = $r.testName; Prueba = $r.testName -replace '\(.*$', ''; Bien = $r.outcome -eq 'Passed'; Omitida = $r.outcome -eq 'NotExecuted'
                Segundos = $duration.TotalSeconds; Fin = ([datetimeoffset]$r.endTime).UtcDateTime
                Motivo = "$($r.Output.ErrorInfo.Message)".Trim(); Lugar = "$($r.Output.ErrorInfo.StackTrace)".Trim()
            }
        }
    }
}
