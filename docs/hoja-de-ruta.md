# Hoja de ruta y versiones

THOR PDF avanza por fases. Cada fase entrega versiones que se pueden probar y termina con pruebas en Windows 11.
La **1.0** se publica cuando están completas las fases 0 a 4 (riesgo R1 del análisis: asegurar una versión útil
aunque las fases más difíciles tarden).

## Versiones

| Versión | Hito |
|---|---|
| 0.1.0-alpha.N | Fase 0 (base y seguridad), fase 1 (visor) y fase 2 en curso |
| 0.2.0 | Fase 2 completa: organizar páginas, comprimir, lotes — **publicada el 2026-12-09** |
| 0.3.0 | Fase 3: comentarios, formularios, cifrado y permisos, limpieza de metadatos, redacción permanente — **publicada el 2026-12-16** |
| 0.4.0 | Fase 4: OCR español/inglés, conversiones, traductor de texto (panel) — **beta.1 el 2026-12-16** |
| 1.0.0 | Fases 0–4 estables, firmado, instalador y Microsoft Store (MSIX) |
| 1.1.0 | Actualización visual: barra de título con pestañas, 6 pestañas de herramientas, temas claro/oscuro, girar solo la página actual, OCR en el mismo documento |
| 1.2.0 | Identificar formularios, editar texto e imágenes, deshacer por pasos, archivos recientes, una sola ventana, menos memoria — **publicada el 2026-12-20** |
| 1.3.0 | Preferencias (idioma, tema, color, modos de lectura), interfaz en inglés y menos memoria |
| 1.3.5 | Comentarios con respuestas y estados, recuperación de cambios, lectura con el teclado y guardado sin pérdidas (se probó como 1.3.1) — **2026-12-24** |
| 1.4.0 | Comparar dos PDF |
| 1.5.0 | Leer EPUB, MOBI y cómics |
| Después | Fase 6 (firma digital), fase 7 (ARM64) |

Ciclo de cada versión: `alpha` (funciones nuevas en prueba) → `beta` (fase completa, solo correcciones) → final.
Se usa versionado semántico.

## Estado por fase

### Fase 0 — Base y seguridad
- [x] Motor PDFium aislado (AppContainer, Job Object, sin red ni archivos), IPC con validación estricta
- [x] CI en Windows con pruebas y publicación automática en GitHub Releases
- [x] PDFium fijado por versión y hash SHA-256
- [x] Política de firma (SignPath rechazado el 2026-12-09; firma vía Microsoft Store, ADR-0006)
- [ ] SBOM (CycloneDX) y análisis de vulnerabilidades en cada compilación
- [ ] Compilación reproducible verificada
- [ ] Archivos de bloqueo de NuGet y acciones de GitHub fijadas por SHA

### Fase 1 — Visor
- [x] Abrir, pestañas, zoom, ajustes, navegación, modos de vista, miniaturas, índice
- [x] Búsqueda, selección y copia de texto, enlaces y adjuntos seguros, contraseñas, propiedades, impresión
- [x] Interfaz en inglés y selector de idioma (1.3)
- [x] Tema claro/oscuro manual y color de acento (1.3)
- [ ] Revisión de accesibilidad (Accessibility Insights) y atajos para todas las acciones
- [ ] Impresión avanzada (escala, dúplex)
- [ ] Rendimiento con documentos de 2.000 páginas

### Fase 2 — Organizar páginas
- [x] Extraer, reordenar, eliminar, girar, dividir, combinar, guardar copia (guardado atómico, original intacto)
- [x] Organizar con miniaturas: arrastrar y soltar, selección múltiple, insertar otro PDF, deshacer
- [x] Conservar índice (marcadores) y metadatos en los archivos nuevos
- [x] Comprimir y optimizar (imágenes; pendiente medir SSIM sobre corpus)
- [x] Procesar varios archivos (lotes)

### Fase 3 — Comentar, formularios y seguridad del documento
- [x] Resaltar, subrayar, tachar y quitar marcado; notas; dibujo; formas; sellos; cuadro de texto; panel Comentarios
- [x] Mover y cambiar de tamaño comentarios; deshacer; guardar con comentarios
- [x] Firma manuscrita guardada (DPAPI), ajustable y movible
- [x] Rellenar formularios (panel y clic sobre la página); comentarios por encima de los campos
- [x] Proteger: contraseña para abrir y restricciones por separado (AES-256, qpdf); quitar protección
- [x] Limpiar datos ocultos (metadatos, adjuntos, scripts, comentarios) sin dejar restos en el archivo
- [x] Ocultación permanente (redacción) por rasterizado de las páginas afectadas
- [x] Auditoría de contraseñas (docs/contrasenas.md)
- [ ] Redacción vectorial (conservar el texto no ocultado como texto): después de 1.0
- [ ] Editar el texto de un cuadro de texto existente
- [ ] Crear campos de formulario en un PDF que no los tiene (p. ej. tablas de un Word convertido), incluida la detección automática

### Fase 4 — Convertir, OCR y traducir
- [x] Exportar páginas como imágenes (PNG/JPEG) y el texto (.txt)
- [x] Crear PDF desde imágenes (JPEG sin recomprimir con orientación EXIF; PNG/TIFF/WebP… en el motor aislado)
- [x] OCR español/inglés con Tesseract y capa de texto invisible (motor aislado)
- [x] Office → PDF y PDF → Word con el Microsoft Office instalado (macros desactivadas, solo lectura)
- [x] Traductor local inglés ↔ español (bergamot, modelos base verificados por SHA-256, carga bajo demanda) — ADR-0007
- [ ] Medir la calidad de traducción (COMET/chrF) y de OCR sobre un corpus propio
- [ ] Crear campos de formulario en PDF que no los tienen

## Versión 1.2 (publicada el 2026-12-20; pedida el 2026-12-19)

**A. Identificar formularios (formularios a partir de cuadros).** En un PDF sin formulario (escaneado, desde imágenes o desde Word), THOR
detecta en la página los recuadros, casillas y círculos y propone convertirlos en campos rellenables:
- Detección local en el motor aislado sobre la página renderizada (líneas horizontales y verticales que cierran
  rectángulos; cuadrados pequeños → casilla; círculos pequeños → opción), sin dependencias nuevas.
- Nombre de cada campo sugerido a partir del texto a su izquierda (texto real o capa del OCR).
- Revisión antes de crear: ver los campos propuestos, quitar, mover, cambiar tamaño, cambiar tipo, añadir a mano.
- Se crean campos AcroForm reales (que también se rellenan en otros lectores); queda pendiente hasta Guardar.

**B. Editar texto existente.** Hacer clic en un párrafo de texto real y escribir libremente: el texto se acomoda solo dentro del ancho del bloque, como en Word (pedido del autor el 2026-12-19). No empuja el resto de la página ni pasa a la página siguiente; para reescribir un documento entero está Convertir → Word:
- Se edita la línea (objeto de texto) en su lugar con la misma fuente cuando esta tiene los caracteres necesarios;
  si no (fuentes incrustadas parcialmente), se usa una fuente estándar parecida y se avisa.
- Un PDF no guarda párrafos: el texto no se redistribuye solo entre líneas (limitación que se explica en la interfaz).
- En páginas escaneadas el texto es imagen: solo se puede tapar y escribir encima (no elimina el original; se avisa,
  igual que con el resaltado negro).
- Documentos firmados: aviso de que la firma deja de ser válida.

**C. Mover imágenes.** En el mismo modo de edición, reconocer las imágenes de la página (objetos de imagen reales)
para seleccionarlas, moverlas y cambiar su tamaño. En páginas escaneadas toda la página es una sola imagen: no se
pueden separar sus partes.

**D. Archivos recientes en la pantalla de inicio.** Lista de los últimos PDF abiertos (nombre, carpeta, fecha), con
abrir con un clic, quitar uno, borrar la lista y desactivarla. Se guarda solo en el equipo del usuario (ruta, nombre
y fecha; sin miniaturas ni contenido). Los archivos que ya no existen se muestran como no disponibles. Se muestran los 10 más recientes y se recuerdan hasta 20: al quitar
uno, sube el siguiente más antiguo. «Quitar» lo borra del registro (no lo oculta); «Borrar lista» borra los 20.
**E. Una sola ventana.** Al abrir un PDF con doble clic (o desde «Abrir con»), si THOR ya está abierto el documento
se agrega como pestaña en la ventana existente, que pasa al frente. Aviso entre instancias por una tubería local
restringida al usuario actual (sin red), validando las rutas recibidas. Una ventana nueva solo a petición.

**F. Memoria con PDF grandes.** Con un PDF de 420 MB (200 páginas ilustradas) el motor usaba ~1,36 GB: el archivo
quedaba tres veces en memoria (trama recibida, copia decodificada y búfer nativo de PDFium) porque las copias
temporales no se liberaban. Objetivo: una sola copia (≈ tamaño del archivo + páginas visibles).

Propuesta visual aprobada el 2026-12-19 (pestaña «Editar», revisión de campos, edición de párrafo e imagen).

**G. THOR más liviano (medido en la 1.1.0: 289 MB instalado).**
- La `libstdc++-6.dll` del OCR trae símbolos de depuración (25 MB; sin ellos ≈ 2,5 MB, como la de qpdf).
- Tesseract viene compilado con libcurl y libarchive, que arrastran 13 DLL de red y compresión (libcurl, libssh2,
  libidn2, libpsl, brotli, libarchive, zstd, lz4…) que el OCR no usa. Compilar Tesseract sin ellas quita ~9 MB y
  saca código de red del motor (también mejora la seguridad). Meta del OCR: de 51 MB a ~20 MB.
- Revisar ensamblados de .NET que THOR no usa (Ribbon, VisualBasic, System.Data, depuración) con pruebas completas.
- Los modelos del traductor (60 MB) se mantienen: los más pequeños traducen peor.

## Versiones siguientes (pedidas el 2026-12-19)

**1.3 — Preferencias e inglés.** Ventana de Preferencias: idioma (Español / English), tema (Sistema / Claro / Oscuro),
color de acento (varios tonos, con contraste comprobado), archivos recientes (activar, cantidad, borrar).
Interfaz completa en inglés, manual incluido.

**1.4 — Comparar dos PDF.** Dos documentos lado a lado con desplazamiento sincronizado; diferencias de texto
marcadas (agregado, eliminado, cambiado) y, opcionalmente, diferencias visuales por página; lista de cambios.

**1.5 — Leer EPUB, MOBI y cómics.** Solo lectura, sin DRM (los libros protegidos de tiendas no se pueden abrir).
- Cómics CBZ (ZIP de imágenes) y CBR/CB7 si la biblioteca necesaria tiene licencia compatible; imágenes
  decodificadas en el motor aislado; modo de página doble y lectura de derecha a izquierda (manga).
- EPUB y MOBI/AZW3: el texto se muestra con el componente web de Windows 11 (WebView2, ya incluido en el
  sistema: no aumenta el tamaño), con JavaScript y red bloqueados; MOBI se convierte localmente a HTML.
- Sin MuPDF: su licencia AGPL obligaría a cambiar la licencia de THOR o a pagar una comercial.

### Fase 5 a 7
Ver el análisis inicial (backlog E5-1 a E7-2).

## Épica nueva: traductor local (E4-5)

Traducción sin conexión, con un modelo local ejecutado en un trabajador aislado sin red.
- **E4-5a (fase 4):** traducir el texto seleccionado o una página en un panel lateral (inglés ↔ español primero).
  Antes de elegir el modelo se registrará un ADR con licencia, tamaño, calidad medida y rendimiento en CPU.
- **E5-3 (después de 1.0):** generar un PDF traducido que conserve el diseño. Depende de la edición de texto (fase 5).
