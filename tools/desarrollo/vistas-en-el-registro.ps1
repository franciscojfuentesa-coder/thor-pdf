# Bloque TEMPORAL para build.ps1: deja en el registro del CI las imágenes que guardan las pruebas (LookTests.Save), porque los artefactos no
# se pueden descargar desde una sesión de Claude. Péguelo dentro del «finally» de las pruebas, después de las líneas [MEDICION], lea el resultado con
# esperar-ci.sh y quítelo antes del commit final.
    # TEMPORAL: vistas de la interfaz en el registro
    Get-ChildItem (Join-Path $PSScriptRoot 'artifacts/mediciones/vistas') -Filter *.png -ErrorAction SilentlyContinue | ForEach-Object {
        $b64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($_.FullName))
        for ($k = 0; $k -lt $b64.Length; $k += 4000) { Write-Host "[VISTA] $($_.Name) $($b64.Substring($k, [Math]::Min(4000, $b64.Length - $k)))" }
    }
