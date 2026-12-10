# ADR-0006: Distribución por Microsoft Store (MSIX) en lugar de firma con SignPath

- Estado: aceptada (2026-12-09)
- Reemplaza en parte a: [ADR-0005](0005-firma-y-readytorun.md) (la firma con SignPath Foundation)

## Contexto

SignPath Foundation rechazó la postulación (2026-12-09) porque el proyecto aún no tiene suficiente visibilidad pública.
Sin firma, Windows muestra SmartScreen y el Control de aplicaciones inteligentes bloquea los binarios en equipos donde
está activo. Un certificado comercial tiene costo recurrente y, aun firmado, SmartScreen avisa hasta que el archivo
gana reputación.

## Decisión

1. Para la versión estable (1.0), empaquetar THOR PDF como **MSIX** y publicarlo en la **Microsoft Store** con una
   cuenta gratuita de desarrollador individual. Microsoft firma el paquete tras la certificación; no hay avisos de
   SmartScreen y la Store entrega las actualizaciones.
2. Seguir publicando el **ZIP portable sin firma** en GitHub Releases para quien prefiera no usar la Store, con la
   indicación de «Desbloquear» y los hashes SHA-256.
3. Volver a postular a SignPath Foundation cuando el proyecto tenga más difusión, para firmar también el ZIP.
4. ReadyToRun sigue desactivado en el ZIP sin firma (motivo en ADR-0005).

## Consecuencias

- Hay que verificar que el motor aislado (AppContainer creado por la aplicación, Job Object, tuberías heredadas)
  funcione dentro de un paquete MSIX de confianza total (`runFullTrust`). Es la principal tarea técnica.
- La cuenta de desarrollador y la verificación de identidad las hace el autor; la Store publicará con su nombre.
- La política de privacidad del README sirve para la ficha de la Store.
