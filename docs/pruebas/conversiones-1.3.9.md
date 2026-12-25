# Conversiones de la 1.3.9: cómo se midieron y qué resultado dan

Fecha: 2026-12-25. Conversor propio de THOR, sin Office. «Antes» es la 1.3.8, con el mismo corpus y las mismas herramientas.

**Que un archivo abra no es evidencia de que esté bien.** Por eso se miden tres cosas por separado:

| Qué | Cómo |
|---|---|
| **Validez** | Validador de Microsoft (Open XML SDK, regla «Microsoft 365») sobre cada archivo |
| **Fidelidad visual** | El archivo se abre en LibreOffice, se pasa a imagen y se compara página por página con el PDF |
| **Capacidad de edición** | Se lee el archivo y se compara con lo que se sabe del original: párrafos enteros, títulos y listas de verdad, tablas con sus celdas, vínculos |

Falta lo que no se puede medir aquí: **Word, Excel y PowerPoint de verdad**. LibreOffice no dibuja igual que Word. Esa revisión es de Francisco, con Office 2021.

## Documentos

Veintiún PDF ficticios, 86 páginas, hechos con `tools/desarrollo/conversiones/`. Cada uno trae un archivo con lo que dice de verdad: textos, orden, tablas, montos, imágenes y lo que está oculto.

| Grupo | Documentos |
|---|---|
| Textos | Contrato, dos columnas, estilos, manual con imágenes, estudio de 46 páginas con 98 imágenes |
| Tablas | Factura, estado de cuenta, tablas con celdas unidas, tabla que sigue en otra página, montos de Chile y de Estados Unidos, textos que parecen fórmulas |
| Escaneados | Sin texto, y con texto de OCR |
| Mixtos | Páginas de distintos tamaños, unas solo con imagen; un documento con texto tapado, invisible, en una capa apagada y fuera de la hoja |
| De otros programas | Generados con un procesador de textos, una planilla y un navegador |

El estudio de 46 páginas imita la forma del documento que Francisco usó como referencia: mismas páginas y mismas seis hojas que son solo una imagen. El suyo no se subió ni se usó en las pruebas.

## A Word

Promedio de once documentos con texto.

| Medida | 1.3.8 | Editable | Equilibrada | Conservar diseño |
|---|---|---|---|---|
| Texto presente | 100 % | 100 % | 100 % | 100 % (1) |
| En su orden | 95,7 % | 100 % | 100 % | 100 % (1) |
| Párrafos enteros | 77,5 % | 100 % | 100 % | 100 % (1) |
| Celdas de tabla en su lugar | 81,6 % | 100 % | 100 % | 100 % |
| Títulos y listas de verdad | 0 % | 100 % | 100 % | No los hace |
| Vínculos | 0 % | 100 % | 100 % | 100 % |
| Textos ocultos que se entregaron | 4 de 4 | 0 | 0 | 0 |
| Parecido con el PDF | 26,2 % | 49,1 % | 86,9 % | 93,0 % |

(1) En los documentos con texto propio. Las páginas escaneadas quedan como imagen, aunque tengan OCR: es lo que esa modalidad promete.

«Editable» se parece menos a propósito: usa los estilos de Word y deja que el texto corra. Con los tres documentos hechos por otros programas, «equilibrada» da 100 % en párrafos, títulos, listas y vínculos, y 87,1 % de
parecido.

| Estudio de 46 páginas y 98 imágenes | 1.3.8 | Equilibrada |
|---|---|---|
| Imágenes | 6 | 98 |
| Tamaño | 7,2 MB | 1,4 MB |
| Tiempo del conversor | — | 1,6 s |
| Parecido | 25,1 % | 95,0 % |

## A Excel

| Medida, en la modalidad de tablas | 1.3.8 | 1.3.9 |
|---|---|---|
| Celdas en su fila y su columna: factura, estado de cuenta y tablas | 11,2 % (2) | 100 % |
| Tablas de otros programas | — | Navegador y procesador, 100 %; planilla, 87,1 % por separado y completa con las tablas unidas |
| Tipo y valor: montos, porcentajes, fechas, horas, códigos y ceros iniciales | — | 100 % |
| Celdas unidas | Ninguna | 7 de 7 |
| Fórmulas o vínculos ejecutables | 0 | 0 |

(2) La 1.3.8 ponía la página entera en una hoja, con títulos y párrafos mezclados: los datos estaban, pero no donde correspondía.

La planilla sigue en una segunda página. «Solo las tablas» entrega dos hojas, una por página; «tablas unidas» las junta en una.

## A PowerPoint, texto e imágenes

| Conversión | Resultado |
|---|---|
| PowerPoint | Una lámina por página en los 21 documentos; parecido de 93,8 a 99,5 %. El texto va en las notas: se puede buscar y copiar, **no editar sobre la lámina** |
| Texto | 100 % de las palabras (99,8 % en la planilla) y en su orden. `pdftotext`, el programa libre de referencia, desordena la factura (92,6 %), el navegador (88,3 %) y el manual (98,9 %) |
| Imágenes | Tamaño, resolución y calidad exactos, comprobados al releer el archivo |

## Validez y seguridad

- **129 archivos, 0 errores:** 43 de Word, 65 de Excel y 21 de PowerPoint.
- **Palabras escritas letra debajo de letra** (beta.6): en Word van en un cuadro aparte y ya no se mezclan con los párrafos.
- **Lo eliminado no vuelve.** Desde la beta.6 se prueba con once maneras de quitar o tapar. Una prueba quita un dato de cinco maneras (corrigiéndolo, eliminando la página, ocultándolo, limpiando el documento, y dejándolo solo en autor, notas y adjuntos) y lo busca en los archivos de
  Word, Excel, PowerPoint y texto. No aparece, aunque el PDF corregido todavía lo tenga más atrás, en su versión anterior.
- Lo tapado, invisible, del color del papel, en una capa apagada o fuera de la hoja tampoco pasa.
- Ni macros, ni fórmulas, ni autor, ni ruta del equipo.

## Límites frente a Office

- **No es una copia perfecta.** Office tiene su propio lector de PDF y puede acertar donde THOR no, o al revés.
- Las fuentes del PDF no se incorporan: si no están en el equipo, se usa una parecida y el informe dice cuál.
- Un gráfico o dibujo pasa como imagen, no como objeto que se pueda editar.
- Una tabla muy irregular, sin líneas y con textos de varias líneas, puede quedar como párrafos.
- Las páginas sin texto quedan como imagen. Con OCR antes, su texto se puede convertir.
- El parecido se midió con LibreOffice.

## Office a PDF sin Office ni LibreOffice

Hoy hace falta uno de los dos. Se miró si THOR podría hacerlo solo. Es un análisis, no una prueba:

| Camino | Qué implica |
|---|---|
| Incluir LibreOffice en THOR | La licencia lo permite, pero suma cientos de MB a un programa de 257 MB, y otro lector complejo que mantener aislado y al día. No conviene |
| Un lector propio de Word | Posible para documentos sencillos: `Core` ya escribe ese formato y el motor ya dibuja texto. Repartir líneas y páginas igual que Word es lo difícil, y no quedaría idéntico |
| Un lector propio de Excel y PowerPoint | Mucho más trabajo y peor resultado, por las fórmulas, los gráficos y los temas |

Si alguna vez interesa: empezar por Word sencillo, con una prueba pequeña y su medición antes de decidir. No está en la hoja de ruta.

## Repetirlo

`corpus.py`, `corpus_tablas.py` y `corpus_programas.py` hacen los documentos; `evaluar.py`, `evaluar_excel.py` y `evaluar_otros.py` los comparan con lo convertido. Están en `tools/desarrollo/conversiones/`.
