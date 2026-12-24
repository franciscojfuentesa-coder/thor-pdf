<#
.SYNOPSIS
  Compara el arranque de versiones publicadas de THOR (carpetas con ThorPdf.exe), en la misma máquina y alternando.
.DESCRIPTION
  «Frío»: antes de cada inicio se vacía la caché de archivos de Windows, así todo se vuelve a leer del disco (necesita administrador). No equivale a
  reiniciar el equipo: los servicios de Windows siguen cargados. «Caliente»: inmediatamente después de otro inicio.
#>
param([System.Collections.IDictionary]$Variants, [string]$Hook, [string]$Pdf, [string]$Second, [string]$Out, [int]$Rounds = 9)
$ErrorActionPreference = 'Stop'
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Cache {
  [DllImport("ntdll.dll")] static extern int NtSetSystemInformation(int kind, ref int command, int size);
  [DllImport("ntdll.dll")] static extern int RtlAdjustPrivilege(int privilege, bool enable, bool thread, out bool before);
  public static int Empty() { bool b; RtlAdjustPrivilege(13, true, false, out b); int last = 0; foreach (int c in new[] { 2, 3, 4 }) { int command = c; last |= NtSetSystemInformation(80, ref command, 4); } return last; }
}
'@
$code = [Cache]::Empty()
Write-Host "Vaciar la caché de archivos: $(if ($code -eq 0) { 'sí' } else { "no ($code)" })"
'documento;ronda;variante;valores' | Set-Content $Out -Encoding UTF8
$result = Join-Path ([IO.Path]::GetTempPath()) 'arranque.txt'
$names = @($Variants.Keys)
foreach ($scenario in 'frio-sin', 'frio-pdf', 'caliente-sin', 'caliente-pdf') {
    foreach ($round in 0..$Rounds) {
        for ($i = 0; $i -lt $names.Count; $i++) {
            $name = $names[($i + $round) % $names.Count]
            Remove-Item $result, "$result.error" -ErrorAction SilentlyContinue
            if ($scenario -like 'frio*') { [void][Cache]::Empty(); Start-Sleep -Milliseconds 700 }
            $env:DOTNET_STARTUP_HOOKS = $Hook; $env:THOR_ARRANQUE = $result
            if ($scenario -like '*pdf') { $env:THOR_ARRANQUE_SEGUNDO = $Second }
            $start = @{ FilePath = Join-Path $Variants[$name] 'ThorPdf.exe'; PassThru = $true }
            if ($scenario -like '*pdf') { $start.ArgumentList = "`"$Pdf`"" }
            $process = Start-Process @start
            Remove-Item env:DOTNET_STARTUP_HOOKS, env:THOR_ARRANQUE, env:THOR_ARRANQUE_SEGUNDO -ErrorAction SilentlyContinue
            if (-not $process.WaitForExit(90000)) { $process.Kill(); throw "$name no terminó ($scenario)" }
            if (Test-Path "$result.error") { throw (Get-Content "$result.error" -Raw) }
            if ($round -gt 0) { "arranque-$scenario;$round;$name;$(Get-Content $result -Raw)" | Add-Content $Out -Encoding UTF8 }
        }
    }
    Write-Host "$scenario terminado: $(Get-Date -Format HH:mm:ss)"
}
