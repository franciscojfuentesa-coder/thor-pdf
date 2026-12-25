# Ficha de THOR PDF en la Microsoft Store (textos para copiar)

| Campo de Partner Center | Valor |
|---|---|
| Nombre | THOR PDF |
| Categoría | Productividad |
| Precio | Gratis |
| Mercados | Todos |
| Idiomas de la ficha | Español (es-CL) e inglés (en-US), los dos que declara el paquete desde la 1.3 |
| Política de privacidad (URL) | https://github.com/franciscojfuentesa-coder/thor-pdf/blob/main/PRIVACY.md |
| Sitio web | https://github.com/franciscojfuentesa-coder/thor-pdf |
| Soporte (URL) | https://github.com/franciscojfuentesa-coder/thor-pdf/issues |
| Requisitos | Windows 11 x64; 4 GB de RAM (8 GB recomendado); no requiere internet |
| Capacidad declarada | `runFullTrust` — justificación: «La aplicación crea un proceso aislado (AppContainer sin capacidades) para procesar los documentos de forma segura; necesita confianza total para crearlo.» |
| Clasificación por edades (IARC) | Sin violencia, sin contenido sexual, sin compras, sin interacción entre usuarios, sin datos de ubicación, no comparte datos personales → previsiblemente «Para todos (3+)» |
| Logo de la Store (300 × 300) | `docs/store/logo-300.png` |
| Capturas (1920 × 1080) | Las de español se publicaron con la 1.0. Para rehacerlas o hacer las de inglés: `docs/store/ejemplo-capturas.pdf` y `sample-screenshots.pdf`, que son ficticios. **Nunca con datos personales.** |

## Descripción breve (hasta 100 caracteres)

Lector y editor de PDF seguro, privado y sin internet: comenta, firma, protege, limpia y traduce.

## Descripción

THOR PDF es un lector y editor de PDF de código abierto que trabaja solo en su equipo. Los documentos se procesan en
un motor aislado de Windows, sin acceso a internet ni a sus archivos, y la aplicación no tiene telemetría, publicidad
ni cuentas.

• Leer, buscar, organizar, girar, unir y comprimir páginas
• Resaltar, comentar, dibujar, agregar texto y firmar con su firma manuscrita
• Responder y resolver comentarios, con historial, búsqueda y filtros
• Rellenar formularios
• Proteger con contraseña (AES-256) y controlar permisos
• Limpiar datos ocultos antes de compartir: metadatos, adjuntos, scripts, formularios y capas ocultas, con informe
• Ocultar información de forma permanente, con verificación de que el texto no quede en otra parte
• Reconocer texto de documentos escaneados (OCR en español e inglés, sin internet)
• Traducir inglés ↔ español sin internet
• Guardar como Word, Excel, PowerPoint, texto o imágenes, sin necesidad de Microsoft Office
• Editar texto e imágenes, e identificar formularios
• Español e inglés, tema claro u oscuro y modos de lectura sepia, oscuro y gris suave

Código fuente, licencias de terceros y lista de componentes (SBOM): github.com/franciscojfuentesa-coder/thor-pdf

## Novedades de la versión (1.3.6)

• Limpiar datos ocultos llega a adjuntos y metadatos que antes podían quedar. Si limpió documentos con una versión anterior, conviene repetirlo
• El informe de limpieza dice si la verificación fue completa, parcial o fallida
• Cada archivo guardado se comprueba entero antes de reemplazar al anterior
• Avisos si otro programa cambió el archivo, si se eliminó o si falta espacio
• Saltar entre páginas es más rápido y guardar usa menos memoria
• Avisos claros de lo que se perdería al organizar, dividir, combinar o comprimir
• Correcciones de seguridad en un componente que procesa los PDF
• Mejoras para el lector de pantalla y pantallas pequeñas

## Palabras clave (hasta 7)

PDF, editor PDF, privacidad, OCR, traductor, firmar PDF, proteger PDF

# English listing (en-US)

Screenshots: THOR in English (Preferences › Language › English) with `docs/store/sample-screenshots.pdf`.

## Short description

Secure, private, offline PDF reader and editor: comment, sign, protect, clean and translate.

## Description

THOR PDF is an open-source PDF reader and editor that works only on your computer. Documents are processed in an isolated
Windows engine with no access to the internet or to your files, and the app has no telemetry, ads or accounts.

• Read, search, organize, rotate, merge and compress pages
• Edit text and images, and turn blank forms into fillable ones
• Highlight, comment, draw, add text and sign with your handwritten signature
• Reply to and resolve comments, with history, search and filters
• Fill in forms
• Protect with a password (AES-256) and control permissions
• Clean hidden data before sharing: metadata, attachments, scripts, forms and hidden layers, with a report
• Permanently redact information, checking that the text is not left elsewhere
• Recognize text in scanned documents (OCR in Spanish and English, offline)
• Translate English ↔ Spanish offline
• Save as Word, Excel, PowerPoint, text or images, without Microsoft Office
• English and Spanish interface, light or dark theme, and sepia, dark and soft gray reading modes

Source code, third-party licenses and component list (SBOM): github.com/franciscojfuentesa-coder/thor-pdf

## What's new in this version (1.3.6)

• Clean hidden data now reaches attachments and metadata that could be left behind. If you cleaned documents with an earlier version, clean them again
• The cleaning report says whether verification was full, partial or failed
• Every saved file is fully checked before it replaces the previous one
• Warnings if another program changed the file, if it was deleted or if space is missing
• Faster jumps between pages, and less memory when saving
• Clear warnings about what would be lost when organizing, splitting, merging or compressing
• Security fixes in a component that processes PDF files
• Improvements for screen readers and small screens

## Keywords (up to 7)

PDF, PDF editor, privacy, OCR, translator, sign PDF, protect PDF

---

## Notas para la certificación (campo «Notes for certification»)

The app is a full-trust desktop app (WPF, .NET 10). It launches its own document engine (ThorPdf.Worker.exe) inside an
AppContainer with no capabilities and a Job Object, which is why runFullTrust is required. The app makes no network
connections. No account or test credentials are needed. Sample PDFs: any PDF file.
