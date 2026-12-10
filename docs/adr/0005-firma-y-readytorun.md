# ADR-0005: Firma de código con SignPath y precompilación ReadyToRun

> **Actualización 2026-12-09:** SignPath Foundation no aprobó la postulación. La distribución firmada pasa a la Microsoft Store: ver [ADR-0006](0006-distribucion-microsoft-store.md).

- Estado: aceptada (8 de diciembre de 2026, decisión D4)

## Contexto

El Control de aplicaciones inteligentes de Windows 11 bloquea binarios sin firma cuando no tiene reputación suficiente para ellos. En las pruebas:

- Alfa 5: bloqueo parcial de la aplicación sin firma.
- Alfa 6 (ensamblados .NET solo con código intermedio): se ejecutó correctamente.
- Alfa 7 (ensamblados precompilados ReadyToRun, con código nativo): `ThorPdf.Sandbox.dll` bloqueada con 0x800711C7.
- Alfa 8 (sin ReadyToRun): `ThorPdf.dll` bloqueada con 0x800711C7 y la aplicación no arranca (visor de eventos, .NET Runtime 1026).

Conclusión: el bloqueo no depende de ReadyToRun. Cada compilación nueva produce archivos sin reputación en la nube y, sin firma, Windows puede bloquear cualquiera de ellos. Que la alfa 6 se ejecutara no es reproducible. Ningún cambio de código lo evita: el bloqueo ocurre antes de que se ejecute código de THOR PDF.

## Decisión

1. Firmar los binarios oficiales con Authenticode mediante el programa gratuito de SignPath Foundation, compilando en GitHub Actions desde el repositorio público.
2. Mientras no haya firma, publicar sin ReadyToRun.
3. Reactivar ReadyToRun (arranque más rápido) cuando las versiones estén firmadas.

## Consecuencias

- Windows mostrará «SignPath Foundation» como editor; la autoría de Francisco Caudillo Fuentes figura en Acerca de, en las propiedades de los archivos y en el repositorio.
- Hasta la firma, el arranque de cada motor es algo más lento (JIT en lugar de código precompilado).
- No se pedirá al usuario desactivar el Control de aplicaciones inteligentes.
