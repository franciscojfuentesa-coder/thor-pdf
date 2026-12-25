# 1.3.9: resultados de las betas

Fecha: 2026-12-25. Rama `claude/windows-1.3.9`, creada desde la última compilación satisfactoria de la 1.3.8. **Sin fusionar ni publicar: falta la revisión de Francisco.** Criterios:
[criterios-1.3.6-a-1.4.0.md](../criterios-1.3.6-a-1.4.0.md). Conversiones, con sus mediciones: [conversiones-1.3.9.md](conversiones-1.3.9.md).

## Compilación

[La de la beta.5](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51814473412), commit `9d9876d`: **1.068 de 1.068 pruebas** (lógica 436, motor 307 y ventana 325), sin vulnerabilidades conocidas en los paquetes, con su SBOM, el portable y los MSIX de prueba.

Antes hubo dos con una falla cada una, y las dos llevaron a corregir el programa: los guiones de la fuente de reemplazo, y un mensaje que quedó en español con la interfaz en inglés. De esta última la causa probable es un límite de tiempo con el equipo muy cargado; no se pudo repetir.

## Los 14 puntos

«Verificado» quiere decir que una prueba automática lo comprueba en Windows, con la ventana y el motor de verdad. **Ninguno está validado a mano todavía.**

| ID | Mejora | Beta | Estado | Cómo quedó |
|---|---|---|---|---|
| T10 | Editar un cuadro de texto ya puesto | 1 | Verificado | Doble clic, también después de guardar y reabrir. Conserva lugar, autor, tamaño y color. Ctrl+Z vuelve al texto anterior. El dibujo viejo no queda dentro del archivo |
| T11 | Fuentes y sustituciones | 1 | Verificado | Avisa antes, dice qué letras faltan y muestra el reemplazo. Se puede cambiar solo esas letras o todo el párrafo |
| T16 | Rehacer con Ctrl+Y | 1 | Verificado | Textos, imágenes y comentarios, en orden. Una edición nueva anula lo que había por rehacer |
| T47 | Word | 2 | Verificado en parte | Tres modalidades, con párrafos, tablas, columnas, imágenes y vínculos. Informe al terminar. **En Word de verdad, a mano** |
| T48 | Excel | 3 | Verificado en parte | Cuatro modalidades. Montos, porcentajes, fechas y horas como tales; códigos y RUT, como texto. Nada queda como fórmula. **En Excel de verdad, a mano** |
| T50 | Texto en orden lógico | 3 | Verificado | Columnas, tablas, encabezados y pies |
| T51 | PDF a imágenes | 3 | Verificado | Calidad del JPEG, resolución a elección con límite y tamaño antes de exportar |
| T52 | Imágenes a PDF | 3 | Verificado | Vista previa, giro, orientación, oficio y margen en milímetros |
| T53 | Office a PDF | 3 | Verificado en parte | Se cancela, no deja procesos y, si Office falla, ofrece LibreOffice si está instalado. Probado con programas simulados: **Office real, a mano** |
| T54 | OCR: qué páginas se omiten | 4 | Verificado | Un escaneo con número de página digital ya no se omite. Uno ya reconocido no se repite. Cuándo omitir deja texto sin leer: en el manual |
| T55 | OCR: avance y cancelar | 4 | Verificado | Página en curso y cuánto falta. Cancela de inmediato y el documento queda igual |
| T56 | OCR por páginas | 4 | Verificado | `1,3,8-10`. Un número que no existe se rechaza antes de empezar |
| T62 | Tamaño tras el OCR | 4 | Verificado | Tamaño antes y después, palabras, páginas omitidas y dudosas, y se decide si agregarlo |
| T63 | Calidad de la traducción | 4 | Verificado | Se traduce por párrafos y no por renglones. Avisa si una cifra, un correo o una dirección no quedó igual |

Fuera de los 14: PowerPoint sin Office lleva el texto en las notas, y las notas ya no incluyen texto oculto. La consolidación (beta.5) no agrega funciones.

## Defectos encontrados

| Qué pasaba | Desde | Estado |
|---|---|---|
| Convertir a Word, Excel, PowerPoint o texto entregaba el texto **tapado o invisible** | Antes de la 1.3.6 | Corregido aquí. **La 1.3.6 publicada, la 1.3.7 y la 1.3.8 lo tienen.** No afecta a la ocultación permanente, que elimina el texto |
| Convertir con PowerPoint abierto podía cerrar la presentación en uso | Antes de la 1.3.6 | Corregido aquí |
| Repetir el OCR dejaba el texto dos veces | Antes de la 1.3.6 | Corregido aquí |
| La traducción cortaba sin avisar los textos de más de 30.000 letras | Antes de la 1.3.6 | Corregido aquí |
| Cada edición de un párrafo lo corría una fracción de punto | Antes de la 1.3.6 | Corregido aquí |
| Al editar o agregar texto con la fuente de reemplazo, los espacios y **guiones** quedaban con otro código: se veían bien, pero un RUT o un correo con guion no se encontraba al buscarlo | Antes de la 1.3.6 | Lo encontró una prueba. Corregido en la beta.5. En un documento ya guardado así, basta con volver a editar ese párrafo |
| Cancelar una conversión detenía el motor del documento abierto | beta.2 | Lo encontró una prueba. Corregido en la beta.4 |

## Consolidación de la 1.3.6 a la 1.3.9

La misma compilación prueba junto todo lo de la 1.3.6, la 1.3.7, la 1.3.8 y la 1.3.9. No se quitó ni se relajó ninguna prueba anterior; tres se pusieron al día porque la ventana de OCR y sus textos cambiaron.

| Qué | Dónde se comprueba |
|---|---|
| Abrir, contraseñas y archivos dañados | Motor y ventana |
| Editar, deshacer y rehacer | Motor y ventana |
| Guardar, disco lleno, cambios externos y original eliminado | Motor y ventana |
| Recuperar tras una caída del motor | Ventana, también con OCR y con un párrafo a medio escribir |
| Formularios, firma manuscrita, comentarios e imágenes | Motor y ventana |
| Organizar, comprimir, limpiar y ocultar | Motor y ventana, con comprobación posterior |
| OCR y traducción | Con Tesseract y Bergamot de verdad |
| Conversiones | Motor y ventana, y 21 documentos ficticios con validadores independientes |
| Accesibilidad | Nombres, teclado y contraste. Narrador, a mano |
| Sin internet | El programa no usa la red y el motor aislado no puede: autoprueba de aislamiento |

## Rendimiento frente a la 1.3.6 y la 1.3.8

Medianas de 9 rondas alternadas en la misma máquina de GitHub, con documentos ficticios. Los tiempos solo se comparan dentro de cada fila: otra máquina da otros.

| Medida | 1.3.6 | 1.3.8 | 1.3.9 |
|---|---|---|---|
| Arranque sin PDF, en caliente | 842 ms | 884 ms | 882 ms |
| Arranque con PDF, en caliente | 1.222 ms | 1.277 ms | 1.267 ms |
| Arranque en frío (varía mucho) | 4.436 ms | 5.994 ms | 4.559 ms |
| Abrir y ver 2.000 páginas de texto | 541 ms | 552 ms | 591 ms |
| Abrir y ver 1.000 páginas con imágenes | 536 ms | 571 ms | 549 ms |
| 100 imágenes grandes: primera página | 373 ms | 382 ms | 447 ms |
| 100 imágenes grandes: guardar | 676 ms | 677 ms | 678 ms |
| Tamaño instalado | 257,2 MB | 257,5 MB | 258,1 MB |
| Ventana vacía | 52 MB | 53 MB | 52 MB |
| Memoria máxima, 1.000 páginas con imágenes | 213 MB | 203 MB | 194 MB |
| 10 pestañas abiertas y luego en reposo | 407 y 227 MB | 410 y 228 MB | 406 y 225 MB |
| Volver a una pestaña en reposo | 177 ms | 186 ms | 186 ms |
| Después de 12 ciclos de abrir y cerrar | 72 MB | 83 MB | 84 MB |
| Lugares o cambios perdidos | 0 | 0 | 0 |

**Abrir es algo más lento que en la 1.3.6:** entre 10 y 75 ms según el documento. En la medición por cambios ya aparece en la 1.3.7 y no viene de uno solo. No se corrigió.

### Pausas al desplazarse

Las más largas habían crecido. Se midió cada etapa por separado hasta dar con la causa: la corrección de la 1.3.7 que mantiene exacto el número de página escribía el casillero a mitad de la distribución de la ventana, y obligaba
a repetirla. Ahora el número se sabe en el acto y se escribe una vez, después de dibujar.

| Pausa, 9 rondas | 1.3.6 | Antes del arreglo | 1.3.9 |
|---|---|---|---|
| 2.000 páginas de texto: la más larga con rueda y barra | 65 ms | 121 ms | 76 ms |
| 2.000 páginas de texto: 95 % al arrastrar la barra | 58 ms | 96 ms | 63 ms |
| 1.000 páginas con imágenes: la más larga con rueda y barra | 49 ms | 96 ms | 51 ms |
| 1.000 páginas con imágenes: 95 % al arrastrar la barra | 39 ms | 70 ms | 39 ms |

El trabajo diferido está incluido en esas pausas: la medición espera a que la ventana termine todo. A cambio, el procesador de la ventana trabaja entre 5 y 12 % más que en la 1.3.6 en el mismo recorrido, porque ahora sí sigue el
número de página mientras se arrastra.

### Conversiones y otros

| Medida (cuatro compilaciones de la beta.5) | Resultado |
|---|---|
| 60 páginas con fotos (50 MB) a Word | 4,4 a 7,9 s; 0,8 MB; entre 264 y 572 MB más en la ventana en el peor momento y 84 en el motor; al terminar quedan 38 MB como máximo |
| Lo mismo a PowerPoint | 10,5 a 18,6 s; 20,7 MB; 339 a 390 MB más en la ventana y 95 en el motor; al terminar quedan 23 MB como máximo |
| Guardar una copia de 133 MB | 1,6 a 2,1 s |
| Buscar en 2.000 páginas | 18 a 26 s, y la ventana nunca espera más de 4 ms |

## OCR y traducción

- **OCR.** En la compilación se reconocieron las páginas escaneadas de un documento mixto de cinco, se omitieron las otras tres y el PDF creció 3,5 %. Un PDF de 82 MB con OCR sigue pesando 82 MB, y en memoria se conservan 70 KB.
- **Traducción**, con 16 textos ficticios y su traducción de referencia. «Parecido» compara letra por letra: 100 es idéntica a la referencia, y una traducción correcta con otras palabras baja.

| | Por renglones (hasta la 1.3.8) | Por párrafos (1.3.9) | Nombres, símbolos y cifras conservados |
|---|---|---|---|
| Inglés a español | 79,8 | 83,8 | 13 de 15 |
| Español a inglés | 80,9 | 85,8 | 14 de 15 |

El modelo **altera las direcciones de correo**: escribió «ayuda@ ayuda.cl» por «ayuda@ejemplo.cl». THOR lo detecta y avisa, en los dos sentidos. También cambió un nombre («Matilde» por «Matelde»), y eso no se detecta. Traducir los 16 textos de las dos formas tomó 0,4 s. El
motor del traductor usa unos 380 MB y se cierra solo.

## Seguridad

- Ninguna conversión recupera lo corregido, eliminado, ocultado o limpiado: una prueba lo busca en los cuatro formatos.
- El motor sigue en su proceso aislado. No hay permisos, dependencias, conexiones ni registros nuevos en el programa.
- Los archivos de Excel no llevan fórmulas ni vínculos sacados del PDF, y los de Word solo vínculos a direcciones web o de correo.
- Convertir respeta «no copiar» de un PDF protegido, por decisión de Francisco: Word, Excel, PowerPoint, texto e imágenes, también desde «Guardar como». Se puede con la contraseña de permisos. Seleccionar y copiar texto a mano sigue
  igual que en las versiones anteriores.
- El análisis de vulnerabilidades no encontró ninguna conocida en los paquetes NuGet, que solo usan las pruebas. Los motores nativos los revisa `vigilancia.yml` cada lunes.

## Límites

Los de conversión están en [conversiones-1.3.9.md](conversiones-1.3.9.md#límites-frente-a-office). Además:

- El OCR lee solo español e inglés, y con dudas en escaneos torcidos, borrosos o escritos a mano. El resultado dice cuántas páginas quedaron dudosas.
- Omitir las páginas con texto puede dejar sin leer una foto con letras dentro de una página normal. Para eso, quitar la marca de «omitir».
- La traducción es de un modelo pequeño y local: sirve para entender un texto, no para publicarlo.

## Pruebas manuales pendientes

En orden de importancia. Con documentos ficticios o suyos, sin subirlos.

| # | Dónde | Qué hacer | Qué debería ver |
|---|---|---|---|
| 1 | Sandbox, sin Office | Convertir a Word, modalidad equilibrada, el PDF de 46 páginas que usó como referencia | Las imágenes están, también las seis páginas que son solo imagen. El informe dice qué revisar |
| 2 | Windows 11 con Office 2021 | Abrir ese archivo en Word y corregir una frase | Word no avisa de errores. El párrafo se acomoda solo |
| 3 | Windows 11 con Office 2021 | Convertir a Excel una planilla o un estado de cuenta, «solo las tablas», y sumar una columna | Los montos suman. Los códigos con ceros a la izquierda siguen completos |
| 4 | Windows 11 | Doble clic en un cuadro de texto ya guardado, cambiarlo, Ctrl+Z y Ctrl+Y | Cambia, vuelve y se repite, sin moverse de lugar |
| 5 | Windows 11 | OCR de las páginas `1,3` de un escaneo, y Cancelar en un segundo intento | Muestra palabras y tamaños antes de agregar. Al cancelar no cambia nada |
| 6 | Windows 11 con Office 2021 | Con PowerPoint abierto, convertir otra presentación a PDF | La que tenía abierta sigue abierta |
| 7 | Windows 11 con Office 2021 | Convertir a PDF un Word con contraseña | Avisa enseguida, no queda esperando |
| 8 | Windows 11 | Traducir una página con dos columnas y montos | Las frases no se cortan por renglón y los montos son los mismos |
| 9 | Edge | Abrir un PDF hecho con imágenes: una girada, hoja oficio y margen de 20 mm | Igual que en la vista previa |
| 10 | Windows 11 | Exportar tres páginas a JPEG con calidad 60 y con 95 | El archivo de 60 pesa menos; los dos miden lo mismo |

Después de estas, las de la [1.3.8](resultados-1.3.8.md#pruebas-manuales-pendientes) y la [1.3.7](resultados-1.3.7.md#pruebas-manuales-de-francisco) que falten.
