# Paridad de Android con Windows

Referencia: **Windows 1.3.6**. Actualizado el 2026-12-25 con la versión `0.1.0-experimental.2`.

**Avance: 20 de 52 funciones verificadas (38 %).** Con la primera versión eran 13 (25 %), con el mismo criterio. Otras 5 están implementadas sin una prueba propia, y no se cuentan.

Regla: cuentan las filas en «Verificado automáticamente» o «Validado manualmente», sobre todas menos las «No aplicable». Todas valen lo mismo: el número dice cuántas funciones hay, no cuánto
trabajo falta. Una prueba comprueba que la cifra coincida con la tabla.

Estados: Pendiente · En investigación · En desarrollo · Implementado · Compilado · Verificado automáticamente · Validado manualmente · Limitación técnica · No aplicable.
**Nada está validado manualmente todavía.**

| Área | Función | Estado | Evidencia o qué falta |
|---|---|---|---|
| Lectura | Abrir un PDF del equipo | Verificado automáticamente | Selector del sistema (sin probar en emulador) y apertura por descriptor (probada) |
| Lectura | Vista continua vertical | Verificado automáticamente | Emulador |
| Lectura | Acercar y alejar | Verificado automáticamente | Dos dedos y doble toque, en emulador |
| Lectura | Una página, dos páginas y libro | Pendiente |  |
| Lectura | Modos sepia, oscuro y gris | Verificado automáticamente | El oscuro, en emulador; el motor es el mismo de Windows |
| Lectura | Contraseña para abrir | Verificado automáticamente | Emulador: rechaza la incorrecta y abre con la correcta |
| Lectura | Rotar la vista y la pantalla | Verificado automáticamente | Al girar el teléfono sigue en la misma página |
| Lectura | Archivos grandes y miles de páginas | Verificado automáticamente | 2.000 páginas en emulador. Sin medir cientos de MB |
| Lectura | Pantalla completa | Implementado | Un toque oculta las barras; las del sistema siguen |
| Lectura | Imprimir | Implementado | Con el servicio de impresión de Android. Sin probar; los protegidos, todavía no |
| Navegación | Ir a una página | Verificado automáticamente | Emulador |
| Navegación | Buscar texto | Verificado automáticamente | Emulador: sin tildes, lista de resultados, anterior y siguiente, 500 páginas |
| Navegación | Índice | Verificado automáticamente | Emulador: con niveles; tocar lleva a la página |
| Navegación | Miniaturas | Verificado automáticamente | Emulador: se dibujan y se liberan al cerrar el panel |
| Navegación | Enlaces internos y externos | Verificado automáticamente | Emulador: los internos se siguen y se vuelve con atrás; los externos muestran la dirección y preguntan |
| Navegación | Teclado y mouse | Implementado | Flechas, páginas, rueda; pensado para DeX |
| Navegación | Varias pestañas | Verificado automáticamente | Hasta 8 documentos en una lista, cada uno en su lugar y con un solo motor en marcha |
| Navegación | Recientes | Verificado automáticamente | Lugar, zoom y modo; se borran o se apagan. Volver a abrir desde la lista necesita el selector de Android: sin probar en emulador |
| Comentarios | Ver los comentarios del PDF | Implementado | Los dibuja el motor |
| Comentarios | Resaltar, subrayar y tachar | Pendiente |  |
| Comentarios | Notas, dibujo, formas y sellos | Pendiente | El dibujo aprovechará el S Pen |
| Comentarios | Respuestas y estados | Pendiente | CommentTree ya es común |
| Comentarios | Panel con búsqueda y filtros | Pendiente |  |
| Edición | Editar párrafos y agregar texto | Pendiente |  |
| Edición | Mover y agregar imágenes | Pendiente | Falta reemplazar los códecs de Windows |
| Edición | Deshacer | Pendiente |  |
| Guardar | Guardar agregando al final y comprobar | Pendiente | El selector de Android no permite el reemplazo atómico de Windows: hay que diseñarlo |
| Guardar | Recuperar si el motor cae | Verificado automáticamente | La lectura, en emulador. Los cambios, cuando se puedan hacer |
| Firmas | Firma manuscrita | Pendiente |  |
| Firmas | Conservar firmas digitales existentes | Pendiente |  |
| Formularios | Rellenar | Pendiente |  |
| Formularios | Crear campos | Pendiente |  |
| Organización | Ordenar, girar, extraer y eliminar | Pendiente |  |
| Organización | Dividir y combinar | Pendiente |  |
| Compresión | Reducir el tamaño | Pendiente |  |
| Creación | Imágenes a PDF | Pendiente | Con cámara más adelante, si se autoriza |
| Conversión | A Word, Excel, PowerPoint y texto, sin Office | Pendiente | El conversor ya está en Core |
| Conversión | A imágenes | Pendiente |  |
| Conversión | Con Microsoft Office instalado | No aplicable | Office para Android no lo permite |
| OCR | Reconocer texto en español e inglés | Pendiente | Compilar Tesseract para ARM64 |
| Traducción | Inglés y español, sin internet | Pendiente | Compilar Bergamot para ARM64 y medir memoria |
| Seguridad | Motor aislado | Verificado automáticamente | Autoprueba en el emulador: archivos, almacenamiento, escritura y red bloqueados |
| Seguridad | Poner y quitar contraseña | Pendiente | Compilar qpdf para ARM64 |
| Seguridad | Sin permisos ni internet | Verificado automáticamente | El CI lo comprueba en el APK |
| Privacidad | Limpiar datos ocultos | Pendiente | Necesita qpdf |
| Redacción | Ocultación permanente | Pendiente | Necesita qpdf |
| Productividad | Procesar varios archivos | Pendiente |  |
| Interfaz | Claro y oscuro | Verificado automáticamente | Emulador |
| Interfaz | Español e inglés | Verificado automáticamente | Todos los textos, por prueba unitaria |
| Interfaz | Colores de acento | Pendiente |  |
| Interfaz | Preferencias | Pendiente |  |
| Interfaz | Tabletas | Verificado automáticamente | Emulador con tamaño de tableta: el panel va al lado de la lectura. Sin probar en una de verdad |
| Interfaz | Lector de pantalla (TalkBack) | Implementado | Botones y página con nombre. Sin probar |

## Lo nuevo de la 1.3.7

No cuenta para el avance: primero, la paridad con la 1.3.6.

| Función de Windows | ¿Corresponde? | Qué se puede compartir |
|---|---|---|
| Recordar el lugar de lectura | Hecho | `RecentPdfs`, en la carpeta privada y sin respaldo en la nube |
| Buscar sin tildes y lista de resultados | Hecho | La búsqueda está en el motor y `Core` |
| Atrás y adelante | Hecho, en el menú. El gesto de atrás vuelve solo de un enlace | El historial está en `Core` |
| Desplazamiento suave | No aplicable | Android ya lo hace |
| Mover y recuperar pestañas | Cuando haya pestañas | — |
| Color, orden, lote y pendientes de comentarios | Sí | El motor y `CommentTree` |
| Fechas según la región | Sí | `Core` |
| Páginas sin texto como imagen en Word | Sí | `Core` |
| Botones laterales del mouse | Con DeX | — |

## Lo nuevo de la 1.3.8

Tampoco cuenta. Su código ya está en esta rama; falta la interfaz para teléfono.

| Función de Windows | ¿Corresponde? | Qué se puede compartir |
|---|---|---|
| Páginas en blanco, duplicar, recortar, tamaño, pares e impares | Sí | Todo el armado: `Core/Pages` y el motor, sin nada de Windows |
| Dividir por tamaño o índice, intercalar | Sí, cuando se pueda guardar | El plan está en `Core/Pages/SplitPlan` |
| Copiar páginas entre documentos | Cuando haya varios documentos abiertos | El motor |
| Girar, recortar, hacer transparente y copiar imágenes | Sí | El motor, sin los códecs de Windows |
| Alinear con guías y medir en milímetros | Sí, con los dedos | El cálculo, en `Core` |
| Imprimir sin comentarios | Cuando se imprima | El motor |
| Compresión con tamaño objetivo | Sí | El motor |

## Lo nuevo de la 1.3.9

Tampoco cuenta.

| Función de Windows | ¿Corresponde? | Qué se puede compartir |
|---|---|---|
| Editar un cuadro de texto ya puesto, avisar de fuentes, rehacer | Cuando se pueda editar | El motor |
| A Word, Excel, PowerPoint y texto | Sí | Todo: `Core/Conversion` no usa nada de Windows. Faltan la interfaz y comprimir los JPEG |
| PDF a imágenes e imágenes a PDF | Sí | Los cálculos, en `Core`. Faltan los códecs de Android |
| Office a PDF | No aplicable | — |
| OCR por páginas y resultado previo | Cuando Tesseract compile para ARM64 | Qué páginas lo necesitan: `PdfEngine.OcrNeed` |
| Traducción por párrafos | Cuando Bergamot compile para ARM64 | `Core/Translation` |

Fuera de la matriz, Android ya permite **elegir texto con el dedo, copiarlo, buscarlo y compartirlo**.
