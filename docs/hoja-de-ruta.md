# Hoja de ruta

Lo publicado y lo que sigue. El detalle de lo hecho está en [CHANGELOG.md](../CHANGELOG.md); el estado de hoy, en [estado-actual.md](estado-actual.md).

## Publicado

| Versión | Fecha | Hito |
|---|---|---|
| 0.4.0 | 2026-12-17 | Visor, organizar, comentar, formularios, cifrado, limpieza, redacción, OCR, conversiones y traductor |
| 1.0.0 y 1.0.1 | 2026-12-17 y 18 | Primera versión estable y Microsoft Store |
| 1.1.0 | 2026-12-19 | Interfaz nueva con pestañas y temas claro y oscuro |
| 1.2.0 y 1.2.1 | 2026-12-20 y 21 | Identificar formularios, editar texto e imágenes, recientes, una sola ventana |
| 1.3.0 | 2026-12-22 | Preferencias, inglés, modos de lectura, menos memoria |
| 1.3.5 | 2026-12-24 | Comentarios con respuestas y estados, recuperación de cambios, lectura con el teclado, guardado sin pérdidas |

## Aprobado

Francisco aprobó este orden. **Aprobado el rumbo, no el inicio:** cada etapa empieza solo cuando él lo indica, y su alcance se acuerda antes de programar.

| Versión | Tema | Alcance conocido |
|---|---|---|
| **1.4.0** | **Comparar dos PDF.** Número reservado para esto | Ver abajo |
| 1.4.1 | Productividad | Por definir |
| 1.4.2 | Recuperación | Por redefinir: la 1.3.5 ya recupera los cambios si el motor se detiene y avisa al apagar Windows |
| 1.5 | Edición profesional | Por definir |
| 1.6 | Libros y cómics | Ver abajo |
| 1.7 | Traducción completa | PDF traducido que conserve el diseño. Por definir |
| 1.8 | Firma digital | Firmar y validar con certificado. Por definir |
| 1.9 | ARM64 y accesibilidad | Por definir |
| 2.0 | Android | Por definir. La interfaz (WPF) no sirve allí; de lo actual se podría aprovechar `ThorPdf.Core` |

### 1.4.0 — Comparar dos PDF

Pedido el 2026-12-19: dos documentos lado a lado con desplazamiento sincronizado; diferencias de texto marcadas (agregado, eliminado, cambiado) y lista de
cambios; opcionalmente, diferencias visuales por página. **No hay nada programado ni analizado.** No crear ramas ni compilar para esto sin su indicación.

### 1.6 — Libros y cómics

Pedido el 2026-12-19: solo lectura y sin DRM.

- Cómics CBZ, y CBR o CB7 si hay una biblioteca con licencia compatible. Imágenes decodificadas en el motor aislado, página doble y lectura de derecha a
  izquierda.
- EPUB y MOBI/AZW3 con WebView2, que ya viene en Windows 11, con JavaScript y red bloqueados.
- Sin MuPDF, por su licencia.

## Propuesto, sin aprobar

Ideas del análisis inicial, de la auditoría de la 0.4 o de las limitaciones conocidas. **No hacerlas sin preguntar.** La columna sugiere dónde encajarían.

| Idea | Dónde |
|---|---|
| Encabezados, numeración, marcas de agua y formas como contenido de la página | 1.5 |
| Editar el texto de un cuadro de texto ya puesto | 1.5 |
| Redacción que conserve como texto lo que no se oculta | 1.5 |
| Firma PAdES con certificados de Windows, y validación que avise de cambios posteriores | 1.8 |
| Asistente «Secure Share»: ocultar, limpiar y cifrar en un solo recorrido, con informe | Sin asignar |
| Generador de contraseñas | Sin asignar |
| Impresión avanzada: escala y doble cara | Sin asignar |
| Medir la calidad de OCR y traducción con un corpus propio | Sin asignar |
| Fuzzing del protocolo; probar LPAC; NativeAOT para activar ACG | Sin asignar |
| Evaluar ReadyToRun: medir arranque, memoria, tamaño y bloqueos sin firma. Desactivado mientras tanto ([ADR-0005](adr/0005-firma-y-readytorun.md)) | Sin asignar |
| Compilación reproducible verificada; compilar PDFium desde la fuente | Sin asignar |
| Instalador `.exe` y firma del ZIP | Cuando SignPath acepte la postulación |

Se conversó además sobre comercializar THOR y pasar el repositorio a privado. **No hay ninguna decisión**: sigue gratuito, público y Apache-2.0.

## Descartado

| Idea | Motivo |
|---|---|
| MuPDF | Licencia AGPL |
| Modelos de traducción «tiny» | Traducen peor; el ahorro no lo compensa |
| Firma comercial | Tiene costo |
| Desactivar el Control inteligente de aplicaciones para instalar | Debilita la seguridad del usuario |
