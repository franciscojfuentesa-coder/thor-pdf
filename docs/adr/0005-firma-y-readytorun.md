# ADR-0005: Firma de código con SignPath y precompilación ReadyToRun

- Estado: aceptada (8 de diciembre de 2026, decisión D4)

## Contexto

El Control de aplicaciones inteligentes de Windows 11 bloquea binarios sin firma cuando no tiene reputación suficiente para ellos. En las pruebas:

- Alfa 5: bloqueo parcial de la aplicación sin firma.
- Alfa 6 (ensamblados .NET solo con código intermedio): se ejecutó correctamente.
- Alfa 7 (ensamblados precompilados ReadyToRun, con código nativo): `ThorPdf.Sandbox.dll` bloqueada con 0x800711C7.

## Decisión

1. Firmar los binarios oficiales con Authenticode mediante el programa gratuito de SignPath Foundation, compilando en GitHub Actions desde el repositorio público.
2. Mientras no haya firma, publicar sin ReadyToRun.
3. Reactivar ReadyToRun (arranque más rápido) cuando las versiones estén firmadas.

## Consecuencias

- Windows mostrará «SignPath Foundation» como editor; la autoría de Francisco Caudillo Fuentes figura en Acerca de, en las propiedades de los archivos y en el repositorio.
- Hasta la firma, el arranque de cada motor es algo más lento (JIT en lugar de código precompilado).
- No se pedirá al usuario desactivar el Control de aplicaciones inteligentes.
