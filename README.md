# THOR PDF

Lector y editor de PDF para Windows 11, de código abierto (Apache-2.0), que procesa los documentos solo en el equipo y dentro de un motor aislado. Sin cuentas, sin telemetría, sin publicidad y sin conexiones de red.

> **Estado: 0.1.0-alpha.4 (fase 0 y comienzo de fase 1).** Versión de prueba. No usar todavía con documentos críticos.

## Qué hace esta alfa

- Abrir PDF (diálogo, arrastrar y soltar, o línea de comandos), incluidos PDF con contraseña.
- Varios documentos en pestañas; cada uno con su propio motor aislado.
- Desplazamiento continuo con carga diferida de páginas, zoom (Ctrl+rueda, Ctrl++ / Ctrl+−), ajustar al ancho, ajustar a la página, tamaño real.
- Ir a página, primera y última página, pantalla completa (F11).
- Copiar el texto de la página actual (Ctrl+Mayús+C).
- Tema claro u oscuro según Windows.
- Panel **Seguridad** con autoprueba del aislamiento.

Todavía no: búsqueda, miniaturas, índice, impresión, edición, anotaciones, conversión, OCR, firma, instalador. Ver el roadmap en el documento de arquitectura.

## Compilar en Windows 11

Requisitos: Windows 10/11 x64, [SDK de .NET 10](https://dotnet.microsoft.com/download) (`winget install Microsoft.DotNet.SDK.10`) y conexión a Internet **solo durante la compilación** (paquetes NuGet y PDFium).

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Resultado en `artifacts\`:

- `THOR-PDF-<versión>-win-x64-portable\ThorPdf.exe` — la aplicación, lista para ejecutar.
- `THOR-PDF-<versión>-win-x64-portable.zip` y `SHA256SUMS.txt`.

La primera compilación fija la versión de PDFium en `native\pdfium\pdfium.lock.json`; confírmela en Git.

## Estructura

| Carpeta | Contenido |
| --- | --- |
| `src/ThorPdf.App` | Interfaz WPF y broker (único proceso con acceso a archivos) |
| `src/ThorPdf.Worker` | Motor de render con PDFium, aislado |
| `src/ThorPdf.Sandbox` | Lanzamiento en AppContainer + Job Object |
| `src/ThorPdf.Core` | Protocolo IPC y límites |
| `tests/` | Pruebas automatizadas |
| `native/` | Descarga verificada de dependencias nativas |
| `docs/adr/` | Decisiones de arquitectura |
| `docs/pruebas/` | Guion de verificación manual y registros |

## Seguridad

Ver [SECURITY.md](SECURITY.md). Las variables `THORPDF_UNSAFE_NO_APPCONTAINER=1` (desactiva el aislamiento) y `THORPDF_LPAC=1` (aislamiento reforzado experimental) existen solo para diagnóstico.
