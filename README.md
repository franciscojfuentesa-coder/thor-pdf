# THOR PDF

Creado por **Francisco Caudillo Fuentes**.

Lector y editor de PDF para Windows 11, de código abierto (Apache-2.0), que procesa los documentos solo en el equipo y dentro de un motor aislado. Sin cuentas, sin telemetría, sin publicidad y sin conexiones de red.

> **Estado: 0.1.0-alpha.15 (fase 1: visor).** Versión de prueba. No usar todavía con documentos críticos.

## Qué hace esta alfa

- Abrir PDF (diálogo, arrastrar y soltar, o línea de comandos), incluidos PDF con contraseña.
- Varios documentos en pestañas; cada uno con su propio motor aislado.
- Desplazamiento continuo con carga diferida de páginas, zoom (Ctrl+rueda, Ctrl++ / Ctrl+−), ajustar al ancho, ajustar a la página, tamaño real.
- Ir a página, primera y última página, pantalla completa (F11).
- Copiar el texto de la página actual (Ctrl+Mayús+C).
- Buscar texto con resaltado de coincidencias (Ctrl+F, F3 / Mayús+F3).
- Panel lateral con miniaturas e índice (marcadores) del documento (F4).
- Girar la vista (Ctrl+R / Ctrl+Mayús+R) sin modificar el archivo.
- Propiedades y metadatos, incluido cifrado y restricciones declaradas (Ctrl+D).
- Imprimir con selección de páginas (Ctrl+P). Se imprimen imágenes de las páginas, nunca el PDF original.
- Tema claro u oscuro según Windows.
- Panel **Seguridad** con autoprueba del aislamiento.

- Seleccionar texto arrastrando con el ratón y copiarlo (Ctrl+C).
- Enlaces: los internos saltan de página; los externos piden confirmación mostrando la dirección; las acciones que lanzan programas se bloquean.
- Lista de archivos adjuntos y guardado de una copia (nunca se abren ni ejecutan).

- Modos de vista: continua, una página y dos páginas.

Todavía no: edición, anotaciones, conversión, OCR, firma, instalador. Ver la [hoja de ruta](docs/hoja-de-ruta.md).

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

## Descargar

Las versiones de prueba están en [Releases](https://github.com/franciscojfuentesa-coder/thor-pdf/releases): descargue el ZIP, descomprímalo y abra `ThorPdf.exe`. Mientras no estén firmadas, Windows 11 puede bloquearlas; se pueden probar en Windows Sandbox.

**Cambios que hace en el sistema:** al abrir el primer documento, THOR PDF crea un perfil de aislamiento de Windows (AppContainer) llamado `ThorPdf.Worker.Render` y concede a ese perfil permiso de solo lectura sobre su propia carpeta. No instala servicios, no se inicia con Windows y no modifica la configuración de seguridad.

**Desinstalar:** cierre THOR PDF y borre su carpeta. Para quitar también el perfil de aislamiento, borre `%LOCALAPPDATA%\Packages\thorpdf.worker.render`.

## Firma de código

Por ahora las versiones se publican **sin firma digital**: Windows puede mostrar el aviso de SmartScreen («Editor desconocido»).
Para evitarlo al probar, antes de descomprimir haga clic derecho en el ZIP › Propiedades › marque **Desbloquear**.
La versión estable se distribuirá también por la **Microsoft Store**, donde Microsoft firma el paquete.
Detalles: [política de firma](docs/politica-de-firma.md) y [ADR-0006](docs/adr/0006-distribucion-microsoft-store.md).

## Privacidad

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

THOR PDF no envía documentos ni datos a ningún servidor, no tiene telemetría ni publicidad y no requiere cuenta.

Las firmas manuscritas que guarde se almacenan solo en su equipo, en `%LOCALAPPDATA%\ThorPdf\Firmas`, cifradas con DPAPI
para su usuario de Windows. Para quitarlas, elimínelas desde la ventana «Firmar» o borre esa carpeta.

Las contraseñas de los documentos no se guardan, no se registran en logs ni archivos temporales y no pasan por la
línea de comandos; ver [docs/contrasenas.md](docs/contrasenas.md).

## Seguridad

Ver [SECURITY.md](SECURITY.md). Las variables `THORPDF_UNSAFE_NO_APPCONTAINER=1` (desactiva el aislamiento) y `THORPDF_LPAC=1` (aislamiento reforzado experimental) existen solo para diagnóstico.
