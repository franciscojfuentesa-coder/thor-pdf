# Ficha de THOR PDF en la Microsoft Store (borrador listo para copiar)

| Campo de Partner Center | Valor |
|---|---|
| Nombre | THOR PDF |
| Categoría | Productividad |
| Precio | Gratis |
| Mercados | Todos |
| Idioma de la ficha | Español (es-CL); opcional: inglés |
| Política de privacidad (URL) | https://github.com/franciscojfuentesa-coder/thor-pdf/blob/main/PRIVACY.md |
| Sitio web | https://github.com/franciscojfuentesa-coder/thor-pdf |
| Soporte (URL) | https://github.com/franciscojfuentesa-coder/thor-pdf/issues |
| Requisitos | Windows 11 x64; 4 GB de RAM (8 GB recomendado); no requiere internet |
| Capacidad declarada | `runFullTrust` — justificación: «La aplicación crea un proceso aislado (AppContainer sin capacidades) para procesar los documentos de forma segura; necesita confianza total para crearlo.» |
| Clasificación por edades (IARC) | Sin violencia, sin contenido sexual, sin compras, sin interacción entre usuarios, sin datos de ubicación, no comparte datos personales → previsiblemente «Para todos (3+)» |
| Logo de la Store (300 × 300) | `docs/store/logo-300.png` |
| Capturas (mínimo 1, recomendado 4; 1920 × 1080) | Pendientes: visor con un PDF de ejemplo, Limpiar datos ocultos, Ocultar información, Traducir. **Usar PDF sin datos personales.** |

## Descripción breve (hasta 100 caracteres)

Lector y editor de PDF seguro, privado y sin internet: comenta, firma, protege, limpia y traduce.

## Descripción

THOR PDF es un lector y editor de PDF de código abierto que trabaja solo en su equipo. Los documentos se procesan en
un motor aislado de Windows, sin acceso a internet ni a sus archivos, y la aplicación no tiene telemetría, publicidad
ni cuentas.

• Leer, buscar, organizar, girar, unir y comprimir páginas
• Resaltar, comentar, dibujar, agregar texto y firmar con su firma manuscrita
• Rellenar formularios
• Proteger con contraseña (AES-256) y controlar permisos
• Limpiar datos ocultos antes de compartir: metadatos, adjuntos, scripts, formularios y capas ocultas, con informe
• Ocultar información de forma permanente, con verificación de que el texto no quede en otra parte
• Reconocer texto de documentos escaneados (OCR en español e inglés, sin internet)
• Traducir inglés ↔ español sin internet
• Guardar como Word, Excel, PowerPoint, texto o imágenes, sin necesidad de Microsoft Office

Código fuente, licencias de terceros y lista de componentes (SBOM): github.com/franciscojfuentesa-coder/thor-pdf

## Novedades de la versión (1.0)

Primera versión estable en la Microsoft Store.

## Palabras clave (hasta 7)

PDF, editor PDF, privacidad, OCR, traductor, firmar PDF, proteger PDF

## Notas para la certificación (campo «Notes for certification»)

The app is a full-trust desktop app (WPF, .NET 10). It launches its own document engine (ThorPdf.Worker.exe) inside an
AppContainer with no capabilities and a Job Object, which is why runFullTrust is required. The app makes no network
connections. No account or test credentials are needed. Sample PDFs: any PDF file.
