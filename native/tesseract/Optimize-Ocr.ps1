#Requires -Version 5.1
<#
.SYNOPSIS
  Aligera la carpeta del OCR publicada (de ~51 MB a ~24 MB) sin cambiar Tesseract.

.DESCRIPTION
  1. libcurl y libarchive se reemplazan por sustitutos mínimos compilados aquí (native/tesseract/stubs, sin
     dependencias): Tesseract solo los usa para leer imágenes desde una URL o idiomas comprimidos, algo que THOR no
     hace. Así se dejan de distribuir 12 DLL de red y compresión (libcurl, libssh2, libidn2, libpsl, brotli…), y el
     motor de OCR no contiene código de red.
  2. A libstdc++-6.dll se le quitan los símbolos de depuración (25 MB → 4,6 MB) con objcopy --strip-debug, como hace
     MSYS2 con sus propias bibliotecas. Las funciones exportadas no cambian.
  3. Se comprueba que cada DLL de la carpeta encuentra todas las funciones que importa (tools/PeImports.cs).
  Con -Strict (CI), si falta clang/lld-link u objcopy la compilación falla; sin él, se avisa y se deja como estaba.
#>
param(
    [Parameter(Mandatory)][string]$OcrDir,
    [switch]$Strict
)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

function Find-Tool([string]$name, [string[]]$extra) {
    $cmd = Get-Command $name -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($cmd) { return $cmd.Source }
    foreach ($dir in $extra) {
        $p = Join-Path $dir "$name.exe"
        if (Test-Path $p) { return $p }
    }
    return $null
}
function Skip([string]$what) {
    if ($Strict) { throw "No se encontró $what para aligerar el OCR." }
    Write-Warning "No se encontró $what; el OCR queda sin aligerar."
}

$llvm = @("$env:ProgramFiles\LLVM\bin")
$clang = Find-Tool 'clang' $llvm
$lld = Find-Tool 'lld-link' $llvm
$objcopy = Find-Tool 'objcopy' @('C:\mingw64\bin', 'C:\msys64\mingw64\bin', 'C:\msys64\usr\bin', 'C:\Strawberry\c\bin')
$before = [math]::Round(((Get-ChildItem $OcrDir -Recurse -File | Measure-Object Length -Sum).Sum) / 1MB, 1)

# 1. Sustitutos de libcurl y libarchive.
if ($clang -and $lld) {
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ("thorpdf-stubs-" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tmp | Out-Null
    try {
        foreach ($name in 'libcurl-4', 'libarchive-13') {
            $obj = Join-Path $tmp "$name.obj"
            & $clang --target=x86_64-pc-windows-msvc -O2 -ffreestanding -fno-stack-protector -fno-builtin -Wall -Werror `
                -c (Join-Path $here "stubs\$name.c") -o $obj
            if ($LASTEXITCODE -ne 0) { throw "clang no pudo compilar $name." }
            & $lld /dll /nodefaultlib /entry:DllEntry /machine:x64 "/def:$(Join-Path $here "stubs\$name.def")" `
                "/out:$(Join-Path $tmp "$name.dll")" $obj | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "lld-link no pudo enlazar $name." }
            Copy-Item (Join-Path $tmp "$name.dll") $OcrDir -Force
        }
    }
    finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
    # Bibliotecas que solo usaban libcurl y libarchive.
    $unused = 'libb2-1', 'libbrotlicommon', 'libbrotlidec', 'libbz2-1', 'libexpat-1', 'libiconv-2', 'libidn2-0',
              'libintl-8', 'liblz4', 'libpsl-5', 'libssh2-1', 'libunistring-5'
    foreach ($u in $unused) { Remove-Item (Join-Path $OcrDir "$u.dll") -ErrorAction SilentlyContinue }
}
else { Skip 'clang y lld-link (LLVM)' }

# 2. Símbolos de depuración de libstdc++.
$stdcpp = Join-Path $OcrDir 'libstdc++-6.dll'
if ($objcopy) {
    & $objcopy --strip-debug $stdcpp
    if ($LASTEXITCODE -ne 0) { throw 'objcopy no pudo quitar los símbolos de libstdc++.' }
}
else { Skip 'objcopy (binutils de MinGW)' }

# 3. Comprobación de importaciones: ninguna DLL puede pedir una función que no está.
if (-not ('PeImports' -as [type])) { Add-Type -Path (Join-Path $here '..\..\tools\PeImports.cs') -IgnoreWarnings }
$errors = [PeImports]::Check($OcrDir, (Join-Path $env:SystemRoot 'System32'))
if ($errors.Count -gt 0) { throw "El OCR quedó incompleto:`n  $($errors -join "`n  ")" }

$after = [math]::Round(((Get-ChildItem $OcrDir -Recurse -File | Measure-Object Length -Sum).Sum) / 1MB, 1)
Write-Host "  OCR aligerado: $before MB → $after MB; todas las importaciones resueltas."
