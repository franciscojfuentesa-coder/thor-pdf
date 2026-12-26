<#
.SYNOPSIS
  Elige qué pruebas se ejecutan primero y en qué orden, y lo deja en artifacts/ci/prioritarias.json.

.DESCRIPTION
  Orden: 1) las que fallaron la última vez que se ejecutaron; 2) las nuevas desde la versión anterior; 3) las de errores corregidos hace poco; 4) las que a veces fallan;
  5) las relacionadas con lo que cambió en src/. Sale del historial de ejecuciones, de git y del propio código; tests/prioridad.json solo agrega lo que nada de eso puede saber.
  Ninguna se repite entre grupos. Lo que no cabe en el tiempo previsto se deja para la suite completa, que siempre se ejecuta entera: esto cambia el orden, nunca qué se prueba.
#>
param([double]$BudgetSeconds = 240, [double]$RelatedSeconds = 45, [double]$UnknownSeconds = 3)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Comun.ps1')
Set-Location $ciRoot

function Git-Text([string]$ref, [string]$path) { $t = & git show "${ref}:$path" 2>$null; if ($LASTEXITCODE -eq 0) { $t -join "`n" } else { '' } }
function Known([string]$sha) { if ($sha -notmatch '^[0-9a-f]{40}$') { return $false }; & git merge-base --is-ancestor $sha HEAD 2>$null; return $LASTEXITCODE -eq 0 }

# --- Las pruebas que hay
$all = [ordered]@{}; $classText = @{}; $classTests = @{}
foreach ($project in $testProjects.Keys) {
    foreach ($file in Get-ChildItem (Join-Path $ciRoot "tests/$project") -Filter *.cs | Sort-Object Name) {
        $text = [IO.File]::ReadAllText($file.FullName)
        foreach ($t in (Get-SourceTests $text).GetEnumerator()) {
            $class = $t.Key.Substring(0, $t.Key.LastIndexOf('.'))
            $all[$t.Key] = [pscustomobject]@{ Proyecto = $project; Archivo = "tests/$project/$($file.Name)"; Clase = $class; Texto = $t.Value }
            $classText[$class] = "$($classText[$class])`n$text"; $classTests[$class] = @($classTests[$class] | Where-Object { $_ }) + $t.Key
        }
    }
}

# --- De dónde se parte
$history = Read-JsonFile $historyPath
$past = @{}
if ($history) { foreach ($p in $history.pruebas.PSObject.Properties) { $past[$p.Name] = $p.Value } }
$versions = @(& git log --format=%H -G'<Version>' -- Directory.Build.props)
$release = if ($versions.Count -gt 1) { $versions[1] } else { $null }                       # donde empezó la versión anterior
$green = if ($history -and (Known $history.completa)) { $history.completa } else { $release } # la última vez que pasó todo
if (-not $versions) { Write-Host '  Sin historial de git: no se sabe qué es nuevo ni qué cambió.' }

$groups = [ordered]@{ fallaron = @(); nuevas = @(); corregidas = @(); intermitentes = @(); relacionadas = @() }
$why = @{}; $always = @{} # lo que va aunque no quepa: lo que falló y lo anotado a mano
foreach ($name in $all.Keys) {
    $o = "$($past[$name].ultimas)"
    if ($o -match '[0m]$') { $groups.fallaron += $name; $why[$name] = 'falló la última vez'; $always[$name] = $true }
    # «m»: en una misma ejecución pasó una vez y falló otra. Dos fallos separados por aciertos también son una intermitente.
    if ($o -match 'm' -or $o -match '0+1+0') { $groups.intermitentes += $name; if (-not $why[$name]) { $why[$name] = "resultados: $o" } }
    elseif ($o.Length -gt 0 -and $o.Substring([math]::Max(0, $o.Length - 10)) -match '0') { $groups.corregidas += $name; if (-not $why[$name]) { $why[$name] = "falló hace poco: $o" } }
}

# --- Nuevas: no estaban en la versión anterior
$changedTests = @()
if ($release) {
    foreach ($path in @(& git diff --name-only $release -- tests) | Where-Object { $_ -like '*.cs' }) {
        $before = Get-SourceTests (Git-Text $release $path)
        foreach ($name in $all.Keys) {
            if ($all[$name].Archivo -ne $path) { continue }
            if (-not $before.Contains($name)) { $groups.nuevas += $name; $why[$name] = 'nueva' }
            elseif ($before[$name] -ne $all[$name].Texto) { $changedTests += $name }
        }
    }
}

# --- Las anotadas a mano
foreach ($note in Read-JsonFile (Join-Path $ciRoot 'tests/prioridad.json') | ForEach-Object { $_ }) {
    $match = @($all.Keys | Where-Object { ($_ -split '\.') -contains $note.prueba })
    if (-not $match) { throw "tests/prioridad.json nombra una prueba que no existe: $($note.prueba)" }
    $group = if ($note.tipo -eq 'intermitente') { 'intermitentes' } else { 'corregidas' }
    $groups[$group] = @($match) + $groups[$group]
    foreach ($m in $match) { $why[$m] = $note.motivo; $always[$m] = $true }
}

# --- Relacionadas: las clases de prueba que nombran lo que cambió. Un nombre que está en todas partes no dice nada; uno raro, mucho.
$score = @{}
if ($green) {
    $words = @{}
    foreach ($path in @(& git diff --name-only $green -- src native) | Where-Object { $_ -match '\.(cs|xaml|ps1|json)$' -and $_ -notmatch 'Idiomas/|ThorPdf\.Android' }) {
        $stem = ([IO.Path]::GetFileNameWithoutExtension($path) -split '\.')[-1]
        $words[$stem] = $path
        foreach ($line in @(& git diff -U0 $green -- $path) -match '^[+-][^+-]|^@@ ') {
            # Lo que se declara en las líneas cambiadas o el método que las contiene (git lo pone después de «@@» por .gitattributes).
            foreach ($m in [regex]::Matches($line, '(?:public|private|internal|protected)\s[^=(;]*?(\w{5,})\s*(?:[({;=<]|$)|x:Name="(\w{5,})"')) { $words["$($m.Groups[1].Value)$($m.Groups[2].Value)"] = $path }
        }
    }
    foreach ($word in $words.Keys) {
        $in = @($classText.Keys | Where-Object { $classText[$_] -cmatch "\b$([regex]::Escape($word))\b" })
        if ($in.Count -eq 0 -or $in.Count -gt 8) { continue }
        foreach ($class in $in) { $score[$class] += 1 / $in.Count; $classWhy = "usa $word"; foreach ($t in $classTests[$class]) { if (-not $why[$t]) { $why[$t] = $classWhy } } }
    }
    foreach ($name in $changedTests) { $groups.relacionadas += $name; $why[$name] = 'cambió la propia prueba' }
    foreach ($class in $score.Keys | Sort-Object { -$score[$_] }, { $_ }) { $groups.relacionadas += $classTests[$class] }
}

# --- Sin repetir y dentro del tiempo previsto. Lo que falló la última vez y lo anotado a mano van siempre.
$taken = @{}; $used = 0.0; $late = 0; $plan = @()
foreach ($group in $groups.Keys) {
    $tests = @()
    $limit = if ($group -eq 'relacionadas') { [math]::Min($BudgetSeconds, $used + $RelatedSeconds) } else { $BudgetSeconds }
    foreach ($name in $groups[$group]) {
        if ($taken[$name]) { continue }
        $taken[$name] = $true
        $cost = if ($past[$name].segundos) { [double]$past[$name].segundos } else { $UnknownSeconds }
        if (-not $always[$name] -and $used + $cost -gt $limit) { $late++; continue }
        $used += $cost
        $tests += [pscustomobject]@{ prueba = $name; proyecto = $all[$name].Proyecto; motivo = $why[$name]; segundos = [math]::Round($cost, 2) }
    }
    $plan += [pscustomobject]@{ grupo = $group; pruebas = $tests }
}
Write-JsonFile ([pscustomobject]@{ desde = $green; version = $release; previsto = [math]::Round($used); paraDespues = $late; grupos = $plan }) (Join-Path $ciDir 'prioritarias.json')

Write-Host ("  Historial: {0} ejecuciones. Nuevas desde {1}; cambios desde {2}." -f @($history.ejecuciones | Where-Object { $_ }).Count, "$release".PadRight(7).Substring(0, 7), "$green".PadRight(7).Substring(0, 7))
foreach ($g in $plan) {
    Write-Host ("  {0}: {1}" -f $g.grupo, $g.pruebas.Count)
    foreach ($t in $g.pruebas) { Write-Host "    $($t.prueba -replace '^ThorPdf\.', '') · $($t.motivo)" }
}
Write-Host "  Previsto: $([math]::Round($used)) s. $late quedan para la suite completa."
$global:LASTEXITCODE = 0 # git avisa con un 1 que un commit no es anterior a otro
