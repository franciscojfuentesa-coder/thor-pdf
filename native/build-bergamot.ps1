#Requires -Version 7
<#
.SYNOPSIS
  Compila el traductor local (bergamot-translator, el motor de Firefox) como thorbergamot.dll y descarga los modelos
  inglés↔español, verificando cada archivo con SHA-256. Deja todo en native/bergamot/win-x64 (motor + manifiesto + modelos).

.DESCRIPTION
  Todo está fijado en native/bergamot/bergamot.lock.json: el commit de https://github.com/mozilla/translations
  (MPL-2.0) y la ubicación, tamaño y SHA-256 de cada archivo de modelo (Mozilla, MPL-2.0). Si un hash no coincide,
  se detiene. Requiere Visual Studio con C++ y CMake (la compilación tarda unos 20 minutos; en CI se guarda en caché).
#>
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$env:CMAKE_POLICY_VERSION_MINIMUM = '3.5'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$here = Join-Path $root 'bergamot'
$lockPath = Join-Path $here 'bergamot.lock.json'
$lock = Get-Content $lockPath -Raw | ConvertFrom-Json
$target = Join-Path $here 'win-x64'
$sourcesHash = (Get-FileHash -InputStream ([IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes(
    ((Get-ChildItem $here -File | Where-Object { $_.Extension -in '.cpp', '.txt', '.json' } | Sort-Object Name |
      ForEach-Object { Get-Content $_.FullName -Raw }) -join "`n"))))).Hash
$marker = Join-Path $target '.version'

# Integridad de lo que viene de la caché (o de una compilación anterior): cada modelo contra el SHA-256 del bloqueo y
# el motor contra el hash que se anotó al compilarlo. Si algo no coincide, se descarta y se compila de nuevo.
function Test-CachedTranslator {
    $engine = Join-Path $target 'thorbergamot.dll'
    $engineHashFile = Join-Path $target '.engine.sha256'
    if (-not (Test-Path $marker) -or (Get-Content $marker -Raw).Trim() -ne $sourcesHash) { return 'fuentes distintas o sin compilar' }
    if (-not (Test-Path $engine) -or -not (Test-Path $engineHashFile)) { return 'falta el motor o su hash' }
    if ((Get-FileHash $engine -Algorithm SHA256).Hash.ToLowerInvariant() -ne (Get-Content $engineHashFile -Raw).Trim()) { return 'el motor no coincide con su hash' }
    foreach ($pair in $lock.models.PSObject.Properties) {
        foreach ($kind in 'model', 'lex', 'vocab') {
            $file = Join-Path $target "$($pair.Name)/$kind.bin"
            if (-not (Test-Path $file)) { return "falta $($pair.Name)/$kind" }
            if ((Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant() -ne $pair.Value.$kind.sha256) { return "hash distinto en $($pair.Name)/$kind" }
        }
    }
    return $null
}
$problem = Test-CachedTranslator
if (-not $problem) {
    Write-Host 'Traductor en caché: motor y modelos verificados (SHA-256).'
    exit 0
}
Write-Host "Se compila el traductor: $problem."

$work = Join-Path ([IO.Path]::GetTempPath()) ("thorpdf-bergamot-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory $work | Out-Null
try {
    Push-Location $work
    git init --quiet src
    Set-Location src
    git remote add origin $lock.translationsRepo
    git fetch --quiet --depth 1 origin $lock.translationsCommit
    git checkout --quiet FETCH_HEAD
    $subs = @(
        'inference/3rd_party/ssplit-cpp',
        'inference/marian-fork/src/3rd_party/sentencepiece',
        'inference/marian-fork/src/3rd_party/intgemm',
        'inference/marian-fork/src/3rd_party/ruy',
        'inference/marian-fork/src/3rd_party/simd_utils',
        'inference/marian-fork/src/3rd_party/onnxjs',
        'inference/marian-fork/src/3rd_party/fbgemm',
        'inference/marian-fork/src/3rd_party/simple-websocket-server'
    )
    git submodule update --quiet --init --depth 1 --recursive @subs
    if ($LASTEXITCODE -ne 0) { throw 'No se pudieron obtener las dependencias de bergamot.' }
    New-Item -ItemType Directory inference/thor | Out-Null
    Copy-Item (Join-Path $here 'thor_bergamot.cpp'), (Join-Path $here 'smoke_test.cpp'), (Join-Path $here 'CMakeLists.txt') inference/thor/
    Add-Content inference/CMakeLists.txt "`nadd_subdirectory(thor)`n"
    # pcre2 va enlazado estático: ssplit debe compilarse con PCRE2_STATIC.
    $third = 'inference/3rd_party/CMakeLists.txt'
    Set-Content $third ("add_compile_definitions(PCRE2_STATIC)`n" + (Get-Content $third -Raw))
    Set-Location $work

    cmake -S src/inference -B build -A x64 `
        -DUSE_WASM_COMPATIBLE_SOURCE=ON -DSSPLIT_USE_INTERNAL_PCRE2=ON -DGIT_SUBMODULE=OFF `
        -DCOMPILE_TESTS=OFF -DBUILD_ARCH=x86-64 -DCMAKE_BUILD_TYPE=Release `
        "-DCMAKE_POLICY_VERSION_MINIMUM=3.5" -DCMAKE_DISABLE_FIND_PACKAGE_Doxygen=TRUE
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo configurar bergamot.' }
    cmake --build build --config Release --target pcre2 --parallel
    if ($LASTEXITCODE -ne 0) { throw 'pcre2 no compiló.' }
    Copy-Item build/lib/pcre2-8-static.lib build/lib/pcre2-8.lib -Force
    cmake --build build --config Release --target thorbergamot thorbergamot-smoke --parallel
    if ($LASTEXITCODE -ne 0) { throw 'El traductor no compiló.' }
    Pop-Location

    if (Test-Path $target) { Remove-Item $target -Recurse -Force }
    New-Item -ItemType Directory $target | Out-Null
    $dll = Get-ChildItem (Join-Path $work 'build') -Recurse -Filter thorbergamot.dll | Select-Object -First 1
    Copy-Item $dll.FullName $target
    # Hash del motor recién compilado: permite verificar la caché en las próximas compilaciones.
    (Get-FileHash (Join-Path $target 'thorbergamot.dll') -Algorithm SHA256).Hash.ToLowerInvariant() |
        Set-Content (Join-Path $target '.engine.sha256') -Encoding ascii

    # Modelos: cada archivo verificado con el SHA-256 fijado, y un manifiesto que el motor vuelve a comprobar al cargar.
    $manifest = [ordered]@{ engine = 'thorbergamot.dll'; source = 'Mozilla Firefox Translations (MPL-2.0)'; pairs = [ordered]@{} }
    foreach ($pair in $lock.models.PSObject.Properties) {
        $dir = Join-Path $target $pair.Name
        New-Item -ItemType Directory $dir | Out-Null
        $entry = [ordered]@{ version = $pair.Value.version }
        foreach ($kind in 'model', 'lex', 'vocab') {
            $f = $pair.Value.$kind
            $file = Join-Path $dir "$kind.bin"
            for ($attempt = 1; $attempt -le 3; $attempt++) {
                try { Invoke-WebRequest -Uri ($lock.attachmentsBase + $f.location) -OutFile $file -UseBasicParsing; break }
                catch { if ($attempt -eq 3) { throw }; Start-Sleep -Seconds (5 * $attempt) }
            }
            $hash = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($hash -ne $f.sha256) { throw "Hash distinto en $($pair.Name)/$kind : $hash ≠ $($f.sha256)" }
            $entry[$kind] = [ordered]@{ file = "$($pair.Name)/$kind.bin"; size = $f.size; sha256 = $f.sha256 }
        }
        $manifest.pairs[$pair.Name] = $entry
    }
    $manifest | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $target 'manifest.json') -Encoding utf8
    Copy-Item (Join-Path $here 'LICENSE-modelos.txt') $target -ErrorAction SilentlyContinue
    Set-Content $marker $sourcesHash -Encoding ascii
    Write-Host "Traductor listo: $([math]::Round($dll.Length / 1MB, 1)) MB de motor y modelos $(($lock.models.PSObject.Properties.Name) -join ', ')."
}
finally {
    Pop-Location -ErrorAction SilentlyContinue
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
