# Code signing policy / Política de firma de código

Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org).

THOR PDF publica sus binarios para Windows desde su repositorio público [franciscojfuentesa-coder/thor-pdf](https://github.com/franciscojfuentesa-coder/thor-pdf). Esta política se aplica solo a los artefactos compilados desde ese repositorio.

## Estado

Postulación al programa de código abierto de SignPath Foundation en curso. Hasta su aprobación, las versiones se publican **sin firma** y el Control de aplicaciones inteligentes de Windows 11 puede bloquearlas.

## Team roles / Roles del equipo

| Rol | Miembros | Responsabilidad |
| --- | --- | --- |
| Committers and reviewers (autores y revisores) | [Francisco Caudillo Fuentes (@franciscojfuentesa-coder)](https://github.com/franciscojfuentesa-coder) | Pueden modificar el código; revisan todo cambio de personas externas (pull requests) |
| Approvers (aprobadores) | [Francisco Caudillo Fuentes (@franciscojfuentesa-coder)](https://github.com/franciscojfuentesa-coder) | Aprueban manualmente cada solicitud de firma |

Todos los miembros usan autenticación de dos factores (MFA) en GitHub y en SignPath.

## Qué se firma

- `ThorPdf.exe`, `ThorPdf.dll`, `ThorPdf.Worker.exe`, `ThorPdf.Worker.dll`, `ThorPdf.Core.dll`, `ThorPdf.Sandbox.dll` y, cuando exista, el instalador.
- Todos los binarios firmados declaran el nombre de producto «THOR PDF» y la misma versión de producto en cada compilación.
- Componentes de terceros: `pdfium.dll` (PDFium, compilación de [pdfium-binaries](https://github.com/bblanchon/pdfium-binaries)) se incluye sin firmar con este certificado, como permiten las condiciones de SignPath Foundation. Los archivos del runtime de .NET ya vienen firmados por Microsoft.

## Cómo se compila

1. Solo se firman binarios generados por GitHub Actions, en ejecutores alojados por GitHub, desde la rama `main` del repositorio público.
2. El proceso de compilación está en [`.github/workflows/ci.yml`](../.github/workflows/ci.yml) y [`build.ps1`](../build.ps1).
3. Las dependencias se fijan por versión y hash (archivos de bloqueo de NuGet y `native/pdfium/pdfium.lock.json`).
4. Cada solicitud de firma requiere la aprobación manual del aprobador.

## Privacy policy / Privacidad

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

THOR PDF no establece conexiones de red, no recopila datos ni envía telemetría. Los documentos se procesan solo en el equipo, en un motor aislado sin acceso a la red. Ver [SECURITY.md](../SECURITY.md).
