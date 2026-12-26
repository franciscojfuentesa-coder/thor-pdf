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
| 1.3.6 | 2026-12-25 | Limpieza e informes más seguros, guardado comprobado, navegación más rápida y avisos precisos |

## Detalle de la 1.3.6: estabilidad, integridad y privacidad

Francisco aprobó la beta.3.1 el 2026-12-24 y autorizó preparar la definitiva sin versión candidata. El 2026-12-25 autorizó fusionar y publicar. Los 16 puntos: [resultados](pruebas/resultados-1.3.6.md).

| Beta | Puntos | Estado |
|---|---|---|
| 1 | T75, T76, T77, T78, T74: guardado, recuperación y archivos grandes | Aprobada por Francisco en Windows Sandbox |
| 2 | T09, T68, T70, T71, T72, T73: navegación, memoria, arranque y tamaño | Aprobada por Francisco en Windows Sandbox |
| 3 | T44, T46, T82, T83, T84: avisos, exportación, limpieza, compatibilidad y accesibilidad | Aprobada por Francisco, con la corrección beta.3.1 |

De la beta 2, Francisco decidió dos cosas: la comprobación al guardar queda como está, aunque agregue 0,3 s con miles de páginas, y no se quitan los textos de .NET en otros idiomas.

## En curso: 1.3.7, lectura, pestañas y comentarios

Autorizada por Francisco el 2026-12-25: tres betas con 17 puntos y arreglos de conversión. **Sin fusionar ni publicar hasta que él lo indique.** Estado de cada punto:
[resultados-1.3.7.md](pruebas/resultados-1.3.7.md). En paralelo, un inicio experimental de Android: [arquitectura y avance](android/hoja-de-ruta.md).

## En curso: 1.3.8, organización, imágenes, compresión e impresión

Autorizada por Francisco el 2026-12-25, con sus [criterios de aceptación](criterios-1.3.6-a-1.4.0.md) aprobados. Rama propia, a partir de la última compilación correcta de la 1.3.7.
No espera las pruebas manuales de la 1.3.7, que sigue disponible para él. Las tres betas están programadas. **Sin fusionar ni publicar hasta que él lo indique.** Resultados: [resultados-1.3.8.md](pruebas/resultados-1.3.8.md).

| Beta | Puntos |
|---|---|
| 1, páginas | T36, T37, T38, T39, T40, T41, T42, T43 |
| 2, imágenes e impresión | T17, T18, T19, T20, T21, T22, T32 |
| 3, compresión | T23, T64, T65, T66, T67 |

## En curso: 1.3.9, texto, conversiones, OCR y consolidación

Autorizada por Francisco el 2026-12-25, con cinco betas, y ampliada con cuatro más. Las nueve están programadas. **Sin fusionar ni publicar hasta que él lo indique.** Resultados: [resultados-1.3.9.md](pruebas/resultados-1.3.9.md).

| Beta | Puntos |
|---|---|
| 1, texto | T10, T11, T16 |
| 2, Word | T47 |
| 3, las demás conversiones | T48, T50, T51, T52, T53 y PowerPoint |
| 4, OCR y traducción | T54, T55, T56, T62, T63 |
| 5, consolidación | Repaso de la 1.3.6 a la 1.3.9, sin funciones nuevas |
| 6, observaciones | Lo que salió de las 53 pruebas manuales de la 1.3.8, avance de los trabajos e impresión por páginas: [resultados](pruebas/resultados-1.3.9-beta6.md) |
| 7, correcciones | Tres fallas vistas en la beta.6, y el paquete para el canal privado: [resultados](pruebas/resultados-1.3.9-beta7.md) |
| 8, correcciones | Las dos que siguieron fallando en la beta.7: la ventana de Word y deshacer un cuadro guardado: [resultados](pruebas/resultados-1.3.9-beta8.md) |
| 9, correcciones | Rectángulos que quedaban en la página al mover un cuadro, y compilación por fases: [resultados](pruebas/resultados-1.3.9-beta9.md) |

### Conversiones: objetivo de la 1.3.9

Pedido el 2026-12-24 y ampliado el 2026-12-25. **Objetivo: que convertir en un equipo sin Office dé un resultado lo más parecido posible al de uno con Office.** Programado y medido con documentos ficticios:
[qué se logró y qué falta](pruebas/conversiones-1.3.9.md). La comparación con Office de verdad la hace Francisco.

- Párrafos reconstruidos, títulos, varias columnas, encabezados y pies.
- Imágenes, fuentes y colores; tablas con su forma.
- Fechas y números según la región; documentos escaneados con OCR.
- Tres modalidades: editable, equilibrada y conservación visual.
- Hecho en `ThorPdf.Core` y el motor, para que sirva también en Android.

| Punto | Qué faltaba en la 1.3.8 | Qué se buscaba |
|---|---|---|
| T47, PDF a Word | Sin imágenes ni colores; todas las páginas toman el tamaño de la primera. Párrafos, saltos, fuentes, tablas y orden de columnas, sin medir | Medirlos con documentos de referencia, mejorar lo que falle e informar lo que no se pudo reconstruir |
| T48, PDF a Excel | Los números salen como números y lo que parece fórmula queda como texto. Moneda chilena, coma decimal, fechas, códigos y ceros iniciales, sin medir | Reconstruir columnas y encabezados, y distinguir esos tipos de datos |
| T46, comprobación | Los archivos se revisaron con el validador de Microsoft y LibreOffice | Francisco los abrió en Office 2021 con la beta.3.1: funciona, con las limitaciones de T47 y T48 |

## Aprobado

Francisco aprobó este orden. **Aprobado el rumbo, no el inicio:** cada etapa empieza solo cuando él lo indica, y su alcance se acuerda antes de programar.

| Versión | Tema | Alcance conocido |
|---|---|---|
| **1.4.0** | **Comparar dos PDF.** Número reservado para esto | Ver abajo |
| 1.4.1 | Productividad | Por definir |
| 1.4.2 | Sesiones y recuperación persistente | Por redefinir: la 1.3.5 ya recupera los cambios si el motor se detiene y avisa al apagar Windows |
| 1.5 | Edición profesional | Por definir |
| 1.6 | Libros y cómics | Ver abajo |
| 1.7 | Traducción completa y OCR avanzado | PDF traducido que conserve el diseño. Por definir |
| 1.8 | Firma digital | Firmar y validar con certificado. Por definir |
| 1.9 | ARM64 y accesibilidad avanzada | Por definir |
| 2.0 | Android | Primera versión pública. Se prepara desde la 1.3.7, en paralelo: [hoja de ruta](android/hoja-de-ruta.md) y [paridad](android/paridad-funcional.md) |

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
