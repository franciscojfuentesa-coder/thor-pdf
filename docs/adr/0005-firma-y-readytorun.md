# ADR-0005: Firma de código con SignPath y precompilación ReadyToRun

> **Actualización 2026-12-09:** SignPath Foundation no aprobó la postulación. La distribución firmada pasa a la Microsoft Store: ver [ADR-0006](0006-distribucion-microsoft-store.md).
>
> **Revisión 2026-12-24:** se contrastaron las pruebas originales, el historial y los binarios. La decisión no cambia; se precisa la conclusión: ver [Revisión de la evidencia](#revisión-de-la-evidencia-2026-12-24).

- Estado: aceptada (8 de diciembre de 2026, decisión D4)

## Contexto

El Control de aplicaciones inteligentes de Windows 11 bloquea binarios sin firma cuando no tiene reputación suficiente para ellos. En las pruebas:

- Alfa 5: bloqueo parcial de la aplicación sin firma.
- Alfa 6 (ensamblados .NET solo con código intermedio): se ejecutó correctamente.
- Alfa 7 (ensamblados precompilados ReadyToRun, con código nativo): `ThorPdf.Sandbox.dll` bloqueada con 0x800711C7.
- Alfa 8 (sin ReadyToRun): `ThorPdf.dll` bloqueada con 0x800711C7 y la aplicación no arranca (visor de eventos, .NET Runtime 1026).

Conclusión: el bloqueo no requiere ReadyToRun: también ocurre sin él. Cada compilación nueva produce archivos sin reputación en la nube y, sin firma, Windows puede bloquear cualquiera de ellos. Que la alfa 6 se ejecutara no es reproducible. Ningún cambio de código lo evita: el bloqueo ocurre antes de que se ejecute código de THOR PDF.

## Decisión

1. Firmar los binarios oficiales con Authenticode mediante el programa gratuito de SignPath Foundation, compilando en GitHub Actions desde el repositorio público.
2. Mientras no haya firma, publicar sin ReadyToRun.
3. Reactivar ReadyToRun (arranque más rápido) cuando las versiones estén firmadas.

## Consecuencias

- Windows mostrará «SignPath Foundation» como editor; la autoría de Francisco Caudillo Fuentes figura en Acerca de, en las propiedades de los archivos y en el repositorio.
- Hasta la firma, el arranque de cada motor es algo más lento (JIT en lugar de código precompilado).
- No se pedirá al usuario desactivar el Control de aplicaciones inteligentes.

## Revisión de la evidencia (2026-12-24)

Pruebas de Francisco en su equipo con Windows 11, el 2026-12-08 ([registro](../pruebas/registro-pruebas.md)):

| Versión | ReadyToRun | Resultado |
|---|---|---|
| Alfa 5 | No (`build.ps1` lo desactivaba) | Bloqueada en parte |
| Alfa 6 | No (`build.ps1` lo desactivaba) | Funciona |
| Alfa 7 | **Sí** (única versión que lo usó) | `ThorPdf.Sandbox.dll` bloqueada; la ventana abre, los documentos no |
| Alfa 8 | No | `ThorPdf.dll` bloqueada; la aplicación no arranca |

**Comprobado**

- Dos de las tres versiones bloqueadas no usaban ReadyToRun. La primera explicación, escrita con la alfa 7, quedó desmentida minutos después por la alfa 8.
- En los ZIP publicados de la alfa 8 y la 1.3.5, las DLL de THOR PDF contienen solo código intermedio y no tienen firma. La alfa 8 publicada se compiló después en GitHub: no es el mismo archivo que se probó.
- El ZIP de la 1.0.0-rc.3, sin ReadyToRun, funcionó con el control activo, pero con unos 28 s de espera en las primeras aperturas.

**No comprobado**

- Si ReadyToRun aumenta la probabilidad de bloqueo. Hay una sola prueba por versión y cada compilación genera archivos nuevos, con otra reputación: no permite afirmarlo ni descartarlo.
- Cuánto acelera el arranque. No hay ninguna medición con y sin ReadyToRun; «más rápido» es lo esperable, no un resultado.

**Consecuencia**

- Se mantiene desactivado por precaución: no hay una ventaja medida que justifique cambiarlo.
- El punto 3 de la decisión se cumple solo en parte: Microsoft firma la versión de la Store, pero el ZIP sigue sin firma y ambos se arman con los mismos binarios. Antes de reactivarlo habría que medir arranque, memoria y tamaño, y probar el bloqueo.
