<#
.SYNOPSIS
  Resume una ejecución —tiempos, pruebas y fallos—, la compara con la última completa y la agrega al historial del que sale la prioridad de la siguiente.

.DESCRIPTION
  Se ejecuta siempre, también si algo falló. No cambia el resultado: solo lo cuenta. En GitHub escribe el resumen de la página y anota cada fallo.
#>
param([datetime]$Start = [datetime]::MinValue)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Comun.ps1')
Set-Location $ciRoot

$phases = @(Read-JsonFile (Join-Path $ciDir 'fases.json') | ForEach-Object { $_ } | Where-Object { $_ })
function Moment($value) { if ($value -is [datetime]) { $value.ToUniversalTime() } else { [datetimeoffset]::Parse($value, [cultureinfo]::InvariantCulture).UtcDateTime } }
if ($Start -eq [datetime]::MinValue) { $Start = if ($phases) { Moment $phases[0].inicio } else { [datetime]::UtcNow } }
$Start = $Start.ToUniversalTime()
$results = @(Read-Results (Join-Path $ciRoot 'artifacts/test-results'))
$full = @($results | Where-Object { $_.Fase -eq 'completa' })
$first = @($results | Where-Object { $_.Fase -like 'prioritarias-*' })
$failed = @($results | Where-Object { -not $_.Bien -and -not $_.Omitida } | Sort-Object Fin)
$total = ([datetime]::UtcNow - $Start).TotalSeconds
[xml]$props = Get-Content (Join-Path $ciRoot 'Directory.Build.props')
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
# En un pull request GitHub compila una fusión de prueba que después no existe: el commit de la rama es su segundo padre.
$sha = "$(& git rev-parse $(if ($env:GITHUB_EVENT_NAME -eq 'pull_request') { 'HEAD^2' } else { 'HEAD' }))"

$order = 'Compilar', 'Prioritarias', 'Regresion', 'Publicar', 'Vulnerabilidades', 'Empaquetar'
$broken = @($phases | Where-Object { -not $_.bien } | Sort-Object { [array]::IndexOf($order, $_.fase) })
$missing = @($order | Where-Object { $_ -notin $phases.fase })
$complete = -not $broken -and -not $missing -and -not $failed
$detected = if ($failed) { ($failed[0].Fin - $Start).TotalSeconds } elseif ($broken) { ((Moment $broken[0].inicio) - $Start).TotalSeconds + $broken[0].segundos } else { $null }

# --- Historial
$history = Read-JsonFile $historyPath
$runs = @($history.ejecuciones | Where-Object { $_ })
$last = $runs | Where-Object { $_.completa } | Select-Object -Last 1
$tests = @{}
if ($history) { foreach ($p in $history.pruebas.PSObject.Properties) { if ($p.Name -match '^[\w.]+$') { $tests[$p.Name] = $p.Value } } }
foreach ($group in $results | Where-Object { -not $_.Omitida } | Group-Object Prueba) {
    $bad = @($group.Group | Where-Object { -not $_.Bien })
    # Falló en una fase y pasó en otra, con el mismo programa: a veces falla.
    $badPhases = @($bad.Fase | Select-Object -Unique); $goodPhases = @($group.Group.Fase | Select-Object -Unique | Where-Object { $_ -notin $badPhases })
    $mark = if (-not $bad) { '1' } elseif ($goodPhases) { 'm' } else { '0' }
    $seconds = ($group.Group | Group-Object Fase | ForEach-Object { ($_.Group | Measure-Object Segundos -Sum).Sum } | Measure-Object -Maximum).Maximum
    $marks = "$($tests[$group.Name].ultimas)$mark"
    $tests[$group.Name] = [pscustomobject]@{ segundos = [math]::Round($seconds, 2); ultimas = $marks.Substring([math]::Max(0, $marks.Length - 30)) }
}
$exists = @{}
foreach ($project in $testProjects.Keys) { foreach ($f in Get-ChildItem "tests/$project" -Filter *.cs) { foreach ($n in (Get-SourceTests ([IO.File]::ReadAllText($f.FullName))).Keys) { $exists[$n] = $true } } }
$kept = [ordered]@{}; foreach ($n in $tests.Keys | Where-Object { $exists[$_] } | Sort-Object) { $kept[$n] = $tests[$n] }
$run = [pscustomobject]@{
    commit = $sha; version = $version; fecha = $Start.ToString('o'); ejecucion = "$env:GITHUB_RUN_ID"; completa = $complete; total = [math]::Round($total)
    primerFallo = if ($null -ne $detected) { [math]::Round($detected) } else { $null }; fases = [pscustomobject]@{}
    pruebas = $full.Count; prioritarias = $first.Count; fallidas = @($failed.Prueba | Select-Object -Unique)
}
foreach ($p in $phases) { $run.fases | Add-Member $p.fase $p.segundos }
$green = if ($full.Count -gt 0 -and -not $failed -and ($phases | Where-Object { $_.fase -eq 'Regresion' }).bien) { $sha } else { $history.completa }
Write-JsonFile ([pscustomobject]@{ completa = $green; ejecuciones = @($runs + $run | Select-Object -Last 30); pruebas = [pscustomobject]$kept }) $historyPath
Write-JsonFile $run (Join-Path $ciDir 'ejecucion.json')

# --- Resumen
function Time($seconds) { if ($null -eq $seconds) { return '—' }; $t = [timespan]::FromSeconds([math]::Round([double]$seconds)); if ($t.TotalMinutes -ge 1) { '{0} min {1:00} s' -f [math]::Floor($t.TotalMinutes), $t.Seconds } else { "$($t.Seconds) s" } }
$text = [Collections.Generic.List[string]]::new()
$text.Add("### THOR PDF $version · $(if ($complete) { 'completa' } elseif ($broken) { "se detuvo en: $($broken[0].fase)" } elseif ($failed) { 'con pruebas fallidas' } else { "incompleta: faltó $($missing -join ', ')" })")
$text.Add(''); $text.Add('| Fase | Tiempo | Última completa | Resultado |'); $text.Add('|---|---|---|---|')
foreach ($name in $order) {
    $p = $phases | Where-Object { $_.fase -eq $name }
    $text.Add("| $name | $(Time $p.segundos) | $(Time $last.fases.$name) | $(if (-not $p) { 'no se ejecutó' } elseif ($p.bien) { 'bien' } else { '**falló**' }) |")
}
$text.Add("| **Total** | **$(Time $total)** | $(Time $last.total) | |")
$text.Add("| Hasta el primer fallo | $(Time $detected) | | |")
$text.Add(''); $text.Add('| Pruebas | Ejecutadas | Aprobadas | Fallidas |'); $text.Add('|---|---|---|---|')
foreach ($pair in @(@('Prioritarias', $first), @('Suite completa', $full), @('Con el paquete', @($results | Where-Object { $_.Fase -eq 'paquete' })))) {
    $ran = @($pair[1] | Where-Object { $_ -and -not $_.Omitida }); $text.Add("| $($pair[0]) | $($ran.Count) | $(@($ran | Where-Object Bien).Count) | $(@($ran | Where-Object { -not $_.Bien }).Count) |")
}
if ($failed) {
    $text.Add(''); $text.Add('**Fallos, en orden:**'); $text.Add('')
    foreach ($f in $failed) {
        $reason = ($f.Motivo -split '\r?\n' | Where-Object { $_.Trim() } | Select-Object -First 3) -join ' '
        $text.Add("- ``$($f.Caso -replace '^ThorPdf\.', '')`` ($($f.Fase), a los $(Time ($f.Fin - $Start).TotalSeconds)): $($reason.Substring(0, [math]::Min(400, $reason.Length)))")
        if ($env:GITHUB_ACTIONS) { Write-Host "::error title=$($f.Prueba -replace '^.*\.(\w+\.\w+)$', '$1')::$($reason -replace '%', '%25')" }
        Write-Host "[FALLO] $($f.Caso)`n$($f.Motivo)`n$($f.Lugar)"
    }
}
$slow = @($results | Where-Object { $_.Fase -eq 'completa' } | Group-Object Prueba | ForEach-Object { [pscustomobject]@{ N = $_.Name; S = ($_.Group | Measure-Object Segundos -Sum).Sum } } | Sort-Object S -Descending | Select-Object -First 5)
if ($slow) { $text.Add(''); $text.Add("Las más lentas: $(($slow | ForEach-Object { "$($_.N -replace '^.*\.(\w+\.\w+)$', '$1') ($(Time $_.S))" }) -join ', ').") }
[IO.File]::WriteAllLines((Join-Path $ciDir 'resumen.md'), $text)
$text | ForEach-Object { Write-Host "[RESUMEN] $_" }
if ($env:GITHUB_STEP_SUMMARY) { [IO.File]::AppendAllText($env:GITHUB_STEP_SUMMARY, ($text -join "`n") + "`n") }
$global:LASTEXITCODE = 0
