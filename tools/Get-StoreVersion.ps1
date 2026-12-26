#Requires -Version 5.1
<#
.SYNOPSIS
  Devuelve el número interno con que una versión de THOR PDF va a la Microsoft Store, según packaging\msix\versiones-store.json.

.DESCRIPTION
  La Store exige que el cuarto número sea 0 y solo entiende números: 1.3.9-beta.7 no se puede escribir, y 1.3.9.0 gastaría el de la versión final. Por eso cada paquete que se
  envía, privado o público, toma el siguiente número libre, y qué versión es se lee en «Acerca de». Aquí se revisa que la lista siempre suba y que la versión que se compila sea la
  última: un paquete con un número repetido o menor no llegaría a quien ya tiene otro. Ver docs\distribucion-privada.md.
#>
param(
    [Parameter(Mandatory)] [string]$Version,
    [string]$List = (Join-Path (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)) 'packaging/msix/versiones-store.json')
)
$ErrorActionPreference = 'Stop'

# En dos pasos: PowerShell 5.1 entrega la lista entera como un solo elemento.
$entries = Get-Content $List -Raw -Encoding UTF8 | ConvertFrom-Json
$entries = @($entries | ForEach-Object { $_ })
$previous = [version]'0.0.0.0'
foreach ($e in $entries) {
    if ($e.interna -notmatch '^[1-9]\d{0,4}\.\d{1,5}\.\d{1,5}\.0$') { throw "Número interno no válido: $($e.interna). Son cuatro números y el último debe ser 0." }
    $number = [version]$e.interna
    if (@($number.Major, $number.Minor, $number.Build) -gt 65535) { throw "Número interno no válido: $($e.interna). Cada parte llega hasta 65535." }
    if ($number -le $previous) { throw "$($e.interna) no es mayor que $previous, el anterior de la lista." }
    if ($e.canal -notin @('pública', 'privada')) { throw "Canal no reconocido en $($e.interna): $($e.canal)." }
    if ($e.canal -eq 'pública' -and $e.visible -match '-') { throw "$($e.visible) es una versión de prueba: solo puede ir al canal privado." }
    $previous = $number
}
$last = $entries[-1]
if ($last.visible -ne $Version) {
    throw "La versión $Version no es la última de packaging/msix/versiones-store.json ($($last.visible)). Agréguela al final, con un número interno mayor que $($last.interna)."
}
$last.interna
