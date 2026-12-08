# Política de firma de código

THOR PDF publica sus binarios para Windows desde su repositorio público de GitHub. Esta política se aplica solo a los artefactos compilados desde ese repositorio.

Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org).

## Estado

Postulación al programa de código abierto de SignPath Foundation pendiente. Hasta su aprobación, los binarios se publican sin firma y Windows puede bloquearlos o advertir sobre ellos.

## Roles

| Rol | Persona | Responsabilidad |
| --- | --- | --- |
| Autor y responsable del proyecto | Francisco Caudillo Fuentes | Mantiene el repositorio, revisa los cambios y aprueba cada solicitud de firma |
| Aprobador de firmas | Francisco Caudillo Fuentes | Aprueba manualmente cada versión antes de firmarla |

Todas las cuentas con permisos en GitHub y SignPath usan autenticación de dos factores.

## Qué se firma

- `ThorPdf.exe`, `ThorPdf.dll`, `ThorPdf.Worker.exe`, `ThorPdf.Worker.dll`, `ThorPdf.Core.dll`, `ThorPdf.Sandbox.dll` y, cuando exista, el instalador.
- Los componentes de terceros (PDFium) no se firman con este certificado salvo autorización expresa de SignPath Foundation. El plan es compilar PDFium desde su código fuente en el mismo proceso automático.
- Los archivos del runtime de .NET ya vienen firmados por Microsoft.

## Cómo se compila

1. Solo se firman binarios generados por GitHub Actions, en ejecutores alojados por GitHub, a partir de una etiqueta de versión del repositorio público.
2. El proceso de compilación está en `.github/workflows/` y en `build.ps1`, ambos públicos.
3. Las dependencias se fijan por versión y hash (archivos de bloqueo de NuGet y `native/pdfium/pdfium.lock.json`).
4. Cada solicitud de firma requiere la aprobación manual del responsable.

## Privacidad

THOR PDF no establece conexiones de red, no recopila datos ni envía telemetría. Ver `SECURITY.md`.
