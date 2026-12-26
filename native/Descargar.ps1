# Descarga de los motores nativos, compartida por los fetch-*.ps1. Se carga con «. native/Descargar.ps1».
#
# Si THORPDF_DESCARGAS nombra una carpeta, lo descargado se guarda ahí con su SHA-256 como nombre y la próxima vez se toma de ahí. No es una excepción a la verificación: lo guardado
# se vuelve a comparar con el hash del archivo de bloqueo cada vez, y si no coincide se descarta y se descarga. Sirve para que un corte de un servidor ajeno no detenga la compilación.
function Get-Download([string]$Url, [string]$Path, [string]$Sha256) {
    $store = if ($env:THORPDF_DESCARGAS -and $Sha256 -match '^[0-9a-f]{64}$') { Join-Path $env:THORPDF_DESCARGAS $Sha256 }
    if ($store -and (Test-Path $store)) {
        Copy-Item $store $Path
        if ((Get-FileHash $Path -Algorithm SHA256).Hash.ToLowerInvariant() -eq $Sha256) {
            Write-Host "Ya descargado, con el hash fijado: $Url"
            return $Sha256
        }
        Write-Host "::warning::Lo guardado para $Url no tiene el hash fijado: se descarta y se descarga."
        Remove-Item $store, $Path -Force
    }
    for ($attempt = 1; ; $attempt++) {
        try {
            Write-Host "Descargando $Url"
            Invoke-WebRequest -Uri $Url -OutFile $Path -UseBasicParsing -Headers @{ 'User-Agent' = 'thor-pdf-build' }
            break
        }
        catch {
            if ($attempt -eq 3) { throw }
            Start-Sleep -Seconds (5 * $attempt)
        }
    }
    $hash = (Get-FileHash $Path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($Sha256 -and $hash -ne $Sha256) { throw "El hash SHA-256 de lo descargado no coincide con el fijado. $Url : $hash ≠ $Sha256. Abortado." }
    if ($store) { New-Item -ItemType Directory -Force $env:THORPDF_DESCARGAS | Out-Null; Copy-Item $Path $store }
    return $hash
}
