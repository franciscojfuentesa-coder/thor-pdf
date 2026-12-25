# THOR PDF

*Secure, private, local PDF reader and editor for Windows 11. No account, no telemetry, no ads, no network connections.
Available in English and Spanish — [user manual](docs/user-manual.md) · [privacy policy](PRIVACY.md#english).*

Creado por **Francisco Caudillo Fuentes**.

Lector y editor de PDF para Windows 11, de código abierto (Apache-2.0), que procesa los documentos solo en el equipo y dentro de un motor aislado. Sin cuentas, sin telemetría, sin publicidad y sin conexiones de red.

> **Versión estable: 1.3.6**, en [GitHub](https://github.com/franciscojfuentesa-coder/thor-pdf/releases/latest) y en la
> [Microsoft Store](https://apps.microsoft.com/detail/9PCGN08WX336), donde cada versión llega después de su certificación. Sigue la 1.4 (comparar dos PDF).
> [Requisitos](docs/requisitos.md) · Manual: [español](docs/manual-usuario.md) · [English](docs/user-manual.md)

## Qué hace esta versión

**Visor (fase 1)**
- Abrir PDF (diálogo, arrastrar y soltar, línea de comandos), incluidos PDF con contraseña; pestañas, cada una con su motor aislado.
- Zoom, ajustes, vista continua, una página o dos páginas; ir a página; pantalla completa (F11); girar la vista.
- Buscar (Ctrl+F), seleccionar y copiar texto, miniaturas e índice, propiedades (Ctrl+D), imprimir (Ctrl+P).
- Enlaces seguros (los externos piden confirmación) y adjuntos (se guardan, nunca se abren ni ejecutan).
- Panel **Seguridad** con autoprueba del aislamiento.

**Organizar (fase 2)**
- Extraer, reordenar, eliminar, girar, dividir y combinar páginas, también con miniaturas arrastrables.
- Comprimir y procesar varios archivos a la vez. El original nunca se modifica.

**Comentar, formularios y seguridad (fase 3)**
- Resaltar, subrayar, tachar (y quitar), notas, dibujo a mano, formas, sellos, cuadro de texto; mover, ajustar y deshacer.
- Firma manuscrita guardada en el equipo (cifrada), con tamaño ajustable.
- Rellenar formularios desde el panel o con clic directamente en los campos de la página.
- Proteger con contraseña para abrir y/o restricciones (AES-256); quitar la protección con la contraseña de permisos.
- Limpiar datos ocultos y ocultar información de forma permanente (redacción).

**Convertir, OCR y traducir (fase 4)**
- Exportar páginas como imágenes o texto; crear un PDF desde fotos e imágenes.
- Reconocer texto (OCR) en español e inglés para que los escaneos se puedan buscar y copiar.
- Exportar un PDF a Word, Excel y PowerPoint, sin necesidad de Office. Con Microsoft Word instalado, la exportación a Word usa Word.
- Crear un PDF desde Word, Excel o PowerPoint: necesita Microsoft Office o LibreOffice (gratuito) instalado.
- Traductor inglés ↔ español sin conexión (motor de Firefox Translations).

**Editar (1.2)**
- Editar el texto de un párrafo, moverlo con guías de alineación y agregar texto nuevo; lo de abajo se corre solo.
- Mover, cambiar de tamaño, agregar, reemplazar y eliminar imágenes. Deshacer hasta 30 pasos.
- Identificar formularios: convertir recuadros, líneas, casillas y círculos en campos rellenables.
- Pantalla de inicio con archivos recientes; una sola ventana con pestañas.

**Preferencias e inglés (1.3)**
- Idioma español o inglés, tema claro u oscuro, color de acento y archivos recientes, sin reiniciar.
- Modos de lectura: original, sepia, oscuro y gris suave (el PDF y la impresión no cambian).

**Comentarios y lectura (1.3.5)**
- Responder, resolver, aceptar, rechazar, cancelar y reabrir comentarios, con historial; panel con búsqueda, filtros y contadores.
- Recuperar los cambios sin guardar si el motor se detiene; aviso al apagar Windows.
- Leer con el teclado, panel lateral que se contrae, barra de página que se oculta y pantalla completa.
- Guardar una copia sin perder contraseña, permisos, firma ni formulario.

**Guardado, avisos y privacidad (1.3.6)**
- El archivo guardado se comprueba entero antes de reemplazar al anterior; aviso si otro programa lo cambió, si se eliminó o si falta espacio.
- Aviso de lo que se perdería al organizar, dividir, combinar o comprimir.
- Limpieza más profunda, con un informe que dice si la verificación fue completa, parcial o fallida.

Todavía no: firma digital con certificado, instalador `.exe`, versión ARM64.
Ver la [hoja de ruta](docs/hoja-de-ruta.md).

## Compilar en Windows 11

Requisitos: Windows 10/11 x64, [SDK de .NET 10](https://dotnet.microsoft.com/download) (`winget install Microsoft.DotNet.SDK.10`) y PowerShell 7 y conexión a Internet **solo durante la compilación** (motores nativos y paquetes de prueba). El traductor necesita además las herramientas de C++ de Visual Studio y CMake.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Resultado en `artifacts\`:

- `THOR-PDF-<versión>-win-x64-portable\ThorPdf.exe` — la aplicación, lista para ejecutar.
- `THOR-PDF-<versión>-win-x64-portable.zip` y `SHA256SUMS.txt`.

Para continuar el desarrollo: [CLAUDE.md](CLAUDE.md), [estado actual](docs/estado-actual.md) y [entorno](docs/entorno-desarrollo.md).

## Estructura

| Carpeta | Contenido |
| --- | --- |
| `src/ThorPdf.App` | Interfaz WPF y broker (único proceso con acceso a archivos) |
| `src/ThorPdf.Worker` | Motor aislado: PDFium, qpdf, Tesseract y Bergamot |
| `src/ThorPdf.Sandbox` | Lanzamiento en AppContainer + Job Object |
| `src/ThorPdf.Core` | Protocolo, límites, textos y formato PDF |
| `tests/` | Pruebas automatizadas |
| `native/` | Descarga verificada de dependencias nativas |
| `docs/adr/` | Decisiones de arquitectura |
| `docs/pruebas/` | Mediciones y registros de pruebas |
| `tools/` | Empaquetado, SBOM y ayudas de desarrollo |

## Descargar

- **[Microsoft Store](https://apps.microsoft.com/detail/9PCGN08WX336):** instalación y actualizaciones automáticas, firmado por Microsoft.
- **Portable:** en [Releases](https://github.com/franciscojfuentesa-coder/thor-pdf/releases) descargue el ZIP,
  descomprímalo en una carpeta suya y abra `ThorPdf.exe`. No está firmado: Windows 11 puede bloquearlo. Cada versión
  incluye `SHA256SUMS.txt`, la SBOM (`*-sbom.cdx.json`), las licencias y una atestación de procedencia
  (`gh attestation verify <archivo> --repo franciscojfuentesa-coder/thor-pdf`).

**Cambios que hace en el sistema:** al abrir el primer documento, THOR PDF crea un perfil de aislamiento de Windows (AppContainer) llamado `ThorPdf.Worker.Render` y concede a ese perfil permiso de solo lectura sobre su propia carpeta. No instala servicios, no se inicia con Windows y no modifica la configuración de seguridad.

**Desinstalar:** versión de la Store: desde Inicio o Configuración › Aplicaciones (se borra todo, firmas guardadas
incluidas). Versión portable: cierre THOR PDF y borre su carpeta. Para quitar también el perfil de aislamiento, borre `%LOCALAPPDATA%\Packages\thorpdf.worker.render`.

## Firma de código

La versión de la Microsoft Store la firma Microsoft. El ZIP portable se publica **sin firma digital**: Windows puede mostrar el aviso de SmartScreen («Editor desconocido»).
Para evitarlo al probar, antes de descomprimir haga clic derecho en el ZIP › Propiedades › marque **Desbloquear**.
Detalles: [política de firma](docs/politica-de-firma.md) y [ADR-0006](docs/adr/0006-distribucion-microsoft-store.md).

## Privacidad

Política completa: [PRIVACY.md](PRIVACY.md).

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

THOR PDF no envía documentos ni datos a ningún servidor, no tiene telemetría ni publicidad y no requiere cuenta.

Las firmas manuscritas que guarde se almacenan solo en su equipo, en `%LOCALAPPDATA%\ThorPdf\Firmas`, cifradas con DPAPI
para su usuario de Windows. Para quitarlas, elimínelas desde la ventana «Firmar» o borre esa carpeta.

Las contraseñas de los documentos no se guardan, no se registran en logs ni archivos temporales y no pasan por la
línea de comandos; ver [docs/contrasenas.md](docs/contrasenas.md).

## Seguridad

Ver [SECURITY.md](SECURITY.md). Las variables `THORPDF_UNSAFE_NO_APPCONTAINER=1` (desactiva el aislamiento) y `THORPDF_LPAC=1` (aislamiento reforzado experimental) existen solo para diagnóstico.
