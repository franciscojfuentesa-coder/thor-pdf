# 1.3.6-beta.3: avisos, limpieza, compatibilidad y accesibilidad

Fecha: 2026-12-24. Pruebas en GitHub Actions (Windows Server, máquinas virtuales de 4 núcleos y 16 GB) y revisión de archivos en Linux. Solo documentos ficticios.
**Falta la validación de Francisco**; nada de esto se probó aún en su equipo ni en Windows Sandbox.

## Seguimiento

| ID | Mejora | Estado inicial | Cambio realizado | Evidencia | Resultado | Pendientes |
|---|---|---|---|---|---|---|
| T44 | Avisar lo que se perdería | Avisos generales; callaba adjuntos, capas ocultas, enlaces internos y marcadores de los archivos agregados | El motor revisa el documento y el aviso nombra solo lo que ese documento tiene | `LossesTests`, `DocumentNoticesTests` | Implementado y verificado automáticamente | Prueba manual |
| T46 | Exportar a Word, Excel y PowerPoint sin Office | Funcionaba; el README decía lo contrario | README corregido; prueba nueva en un Windows sin Office | «Exportar sin Office» | Implementado y verificado automáticamente | Abrirlos en Microsoft Office |
| T82 | Limpieza residual e informe | Dejaba adjuntos `/AF` y metadatos de imágenes sin decirlo | Recorre todos los objetos; informe por partes | «Limpieza» | Defecto corregido | Prueba manual |
| T83 | Compatibilidad con otros lectores | qpdf, MuPDF, pypdf, Poppler y pyHanko, en parte | **Ninguno** en el guardado | «Otros lectores» | Verificado con siete programas | Adobe, Edge, Foxit, PDF-XChange y SumatraPDF |
| T84 | Distribución y accesibilidad | Controles sin nombre y ventanas más altas que una pantalla pequeña | Nombres para el Narrador; ventanas a la medida de la pantalla; textos sin cortar | `AccessibilityTests`, `ReadingAreaTests`, capturas | Defectos corregidos | Narrador, instalación y lo de la lista manual |
| Obs. 1 | «Primera página visible» en pestañas de fondo | Contaba el tiempo en que nadie miraba la pestaña | Se cuenta desde que se mira; lo anterior va aparte | Medición: 30 ms, con 2,6 s aparte | Resuelto | Ninguno |
| Obs. 2 | Apertura de 3.553 ms en 4 páginas | Sin causa conocida | El tiempo de escribir la contraseña va aparte; desde 1 s de análisis, el informe agrega el procesador que usó el motor | Medición: 152 ms, con 2,6 s aparte | **Causa probable**, no demostrada en su equipo | Repetir la medición con ese PDF |

Sobre la observación 2: Francisco confirmó que el PDF tiene contraseña, y el reloj corría mientras se escribía. El motor abre uno protegido parecido en unos 9 ms.

## Limpieza (T82)

**Defecto encontrado.** «Limpiar datos ocultos» no quitaba los adjuntos enlazados solo por `/AF` (así van los de una factura electrónica) ni los metadatos guardados dentro de las imágenes, y el informe decía que no quedaban. Está también en la
beta.2 y en la **1.3.5 publicada** (comprobado; ver «Corrección beta.3.1»). Conviene volver a limpiar las copias que se hayan compartido y pudieran llevar esos datos.

El informe se divide en «Revise esto antes de compartir», «Se quitó», «Se conservó», «Se comprobó en la copia» y «No se revisó».

**Costo** (motor en Linux, beta.2 → beta.3): 2.000 páginas y 58 MB, 734 → 904 ms; 400 MB, 9,4 → 10,6 s; 300.000 objetos, 6,5 → 13,5 s. Es el precio de mirar cada objeto en una operación que se hace una vez.
La revisión de los avisos (T44) toma 1 a 2 ms en documentos comunes, 68 a 120 ms con 2.000 páginas y unos 0,4 s con 300.000 objetos.

## Corrección beta.3.1: qué afirma el informe

Francisco observó que el informe podía afirmar que la copia estaba libre de datos aunque la inspección hubiera quedado incompleta. **Era así:** con más de 1.000.000 de objetos se mostraban a la vez «no se revisaron todos» y «sin metadatos, adjuntos ni scripts».

| Verificación | Cuándo | Qué dice |
|---|---|---|
| Completa | Se miraron todos los objetos y no quedó nada | «No se encontró…», nunca «está libre de» |
| Parcial | Demasiados objetos, partes dañadas o anidadas; al ocultar, además, adjuntos, capas o páginas donde no se pudo buscar | «Puede conservar…»; nada en «Se comprobó» |
| Fallida | Quedaron restos o no se pudo abrir la copia | Qué quedó y que no se comparta sin revisarla |

- El motor, el protocolo y la ventana impiden por separado que una verificación parcial o fallida lleve una nota favorable.
- **La captura contradictoria** de la beta.3 la armó una prueba: juntaba el informe real de una limpieza con un aviso de la ocultación. El motor no los daba juntos, pero la ventana los aceptaba. Ahora no.
- «Ocultar información» tenía el mismo problema: decía que el texto no aparecía «en ninguna otra parte» aunque no pudiera leer alguna página o el índice fuera demasiado largo. Corregido.

**La 1.3.5, con PDF ficticios:**

| Dónde está el dato | ¿Lo quita la 1.3.5? | ¿Lo quita la beta.3.1? |
|---|---|---|
| Adjunto o metadatos en el lugar habitual | Sí | Sí |
| Adjunto en `/AF`, del documento o de una página (factura electrónica) | **No** | Sí |
| Metadatos de una página o de una imagen | **No** | Sí |
| Archivo de un clip, si se conservan los comentarios | **No** | Sí |

En los casos «No», el informe de la 1.3.5 afirma que no quedan. Es el mismo resultado que en la beta.2, salvo el clip, que allí no se probó.

Un PDF ficticio de 1.000.055 objetos, con un dato oculto pasado el tope: el dato queda y el informe dice «parcial». Con 300.000 objetos: completa, sin restos. En 42 PDF ficticios, ninguna verificación parcial por error.

## Exportar sin Office (T46)

En el Windows de Actions, sin Word, Excel, PowerPoint ni LibreOffice, tres páginas: Word 197 ms, Excel 138 ms, PowerPoint 490 ms.

Quince archivos (cinco PDF por tres formatos): ningún error en el validador de Microsoft (Open XML SDK 3.3.0); se abrieron con python-docx, openpyxl y python-pptx, y LibreOffice convirtió seis con las páginas correctas.
**No se abrieron en Microsoft Office.** El Word exportado no lleva imágenes ni colores, y usa el tamaño de la primera página para todas.

## Otros lectores (T83)

Dieciséis PDF generados por el motor de THOR: comentarios con respuestas y estados, dibujos, sello, texto editado, imagen, formulario, contraseña, firmado y certificado con nota, reorganizado, girado, combinado, comprimido, limpiado, ocultado y guardado tres veces.

| Programa | Resultado |
|---|---|
| qpdf | Estructura correcta en todos |
| MuPDF y pypdf | Los mismos comentarios, con sus respuestas enlazadas |
| Poppler | Abre todos |
| Ghostscript 10.02.1 | Procesa todas las páginas |
| pdf.js 6.5.438 (el motor de Firefox) | Abre todos sin avisos |
| pyHanko | Firmas válidas e intactas; señala que hubo cambios posteriores |

**Limitación:** en páginas **giradas**, MuPDF no dibuja el icono de la nota. Es probable que SumatraPDF, que lo usa, tampoco. La nota está en el archivo; PDFium, Poppler y Ghostscript sí la muestran. Se debe a cómo PDFium escribe el dibujo, y corregirlo
tocaría el guardado: queda como candidato para la 1.3.7.

## Comparación con la 1.3.5 y la beta.2

Nueve rondas alternadas por versión; las tres en la misma máquina dentro de cada tabla. Mediana.

| Documento de 100 páginas con imágenes, 99 MB | 1.3.5 | beta.2 | beta.3 |
|---|---|---|---|
| Abrir, ms | 344 | 372 | 378 |
| Primera página, ms | 412 | 437 | 437 |
| Saltar a una página, ms | 204 | 111 | 111 |
| Guardar, ms | 752 | 796 | 781 |
| Memoria máxima al navegar, MB | 274 | 267 | 266 |
| Memoria máxima al guardar, MB | 518 | 375 | 373 |
| Ventana tras cerrar, MB | 80 | 86 | 85 |

| Pestañas, memoria total en MB | 1.3.5 | beta.2 | beta.3 |
|---|---|---|---|
| 3 abiertas / tras el reposo | 194 / 233 | 196 / 231 | 193 / 232 |
| 5 abiertas / tras el reposo | 272 / 245 | 273 / 251 | 270 / 252 |
| 10 abiertas / tras el reposo | 409 / 228 | 413 / 237 | 412 / 230 |
| Volver a una pestaña dormida (10), ms | 218 | 191 | 190 |
| Tras cerrar 10 | 113 | 121 | 119 |

La beta.3 rinde como la beta.2. **Respecto de la 1.3.5, abrir ese documento tarda unos 34 ms más y la primera página 25 ms más**, diferencia que ya venía de la beta.2. No se perdió ningún cambio ni posición.

| Arranque, mediana (máximo), ms | 1.3.5 | beta.2 | beta.3 |
|---|---|---|---|
| Caliente, sin documento: ventana | 724 (801) | 733 (793) | 724 (777) |
| Caliente, con un PDF: primera página | 1.166 (1.193) | 1.179 (1.211) | 1.191 (1.238) |
| Segundo documento, con THOR ya abierto | 368 (386) | 370 (429) | 392 (402) |
| Frío, sin documento: ventana | 4.771 (15.903) | 6.148 (17.571) | 8.361 (17.684) |
| Frío, con un PDF: primera página | 8.010 (18.112) | 10.723 (16.531) | 8.576 (16.744) |

En caliente, la ventana aparece igual; la primera página, 25 ms más tarde que en la 1.3.5, y el segundo documento, 24 ms. En frío los tiempos dependen del disco de la máquina virtual y van de unos segundos a 18 en las tres versiones: la mediana de la
beta.3 sin documento salió peor y con documento no, así que **no permite concluir**. Conviene mirarlo en el equipo de Francisco.

## Aperturas lentas revisadas

Un PDF normal de 60 o de 400 MB se abre en el motor casi sin demora; con la tabla de referencias dañada, 11 a 166 ms; con 300.000 objetos, unos 100 ms (0,6 a 0,8 s si además está dañado). Un formulario de 2.000 campos agrega 20 a 25 ms; uno de
20.000, entre 3,4 y 5,5 s, que son de PDFium al preparar el formulario. Es un caso extremo y no se cambió.

## Pruebas

**Beta.3.1: 543 de 543 aprobadas** (173 de lógica, 164 del motor, 206 de la ventana), en la [compilación final](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51690644133), commit e82b8b3. Lo posterior es documentación y el retiro de un paso temporal que mostraba capturas en el registro.

Beta.3: 534 de 534 aprobadas (173 de lógica, 155 del motor, 206 de la ventana), en la [compilación de la beta.3](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51686283520), commit 5cac4a2. Lo posterior es solo documentación. La beta.2 tenía 510; ninguna se quitó. La primera compilación de esta beta tuvo 12 fallos en las pruebas de la ventana: unos eran de las pruebas y otros, defectos reales de accesibilidad, ya corregidos.

## Seguridad

- Aislamiento, límites y comprobación del guardado, sin cambios. Los dos mensajes nuevos entre ventana y motor validan longitudes y tienen prueba de ida y vuelta.
- Ninguna dependencia nueva. Sin vulnerabilidades conocidas en los paquetes NuGet.
- El instalable solo pide `runFullTrust`; no pide red.

## Tamaño

Paquete portátil: 137,3 MB, igual que la beta.2 y la 1.3.5 (137,4 MB). Ninguna función, idioma ni componente retirado.

## Los 16 puntos de la 1.3.6

| Puntos | Estado |
|---|---|
| T74, T75, T76, T77, T78 | Implementados en la beta.1, aprobada por Francisco. Falta un apagado real de Windows (T78) |
| T09, T70 | Implementados en la beta.2, aprobada |
| T68, T71, T72, T73 | Medidos en la beta.2: ya estaban bien. Falta un equipo físico |
| T44, T46, T82, T84 | Implementados en esta beta y verificados automáticamente. Falta la prueba manual |
| T83 | Verificado con siete programas. Faltan los lectores de Windows |

Ninguno bloqueado ni aplazado.

## Lista para probar a mano

Nada de esto se ha probado. Con copias de sus documentos.

**En Windows Sandbox o en su equipo**

1. Abrir la versión portable y mirar que «Acerca de» diga 1.3.6-beta.3.1.
2. Organizar o dividir un PDF con adjuntos: el aviso nombra lo que se perdería y «Cancelar» no cambia nada.
3. Limpiar datos ocultos en una copia: el informe empieza con «Verificación completa», o avisa que fue parcial o fallida.
4. Exportar a Word, Excel y PowerPoint, y abrir los tres archivos en Office.
5. Abrir el PDF de cuatro páginas con contraseña, demorarse al escribirla y mirar «Medir rendimiento»: ese tiempo aparece aparte.
6. Abrir varios PDF a la vez, esperar y mirar uno de fondo: la primera página no suma la espera.
7. Sin internet: abrir, editar, guardar, OCR y traducir.

**Solo en su equipo**

8. Notas, respuestas y sello en Adobe, Edge, Foxit, PDF-XChange y SumatraPDF, los que tenga.
9. Narrador (Ctrl + Windows + Entrar): recorrer con Tab el inicio, Proteger y Procesar varios archivos.
10. Escalado de 150 o 200 % y, si tiene, dos monitores con escalas distintas.
11. Usuario estándar, y conservación de preferencias, recientes y firma guardada al pasar de una versión a otra.

Instalación limpia, actualización y asociación de los PDF con el paquete de la Store se comprueban con la versión que Microsoft firme: el de esta beta no está firmado.

## Limitaciones

- No se revisaron en otros lectores el resultado del OCR ni la impresión.
- Las capturas de «Medir rendimiento» salen del programa de pruebas: su arranque y su tamaño (53 MB, traductor 0) no son los de THOR.
- La limpieza no revisa el contenido visible y se detiene en 1.000.000 de objetos; si el archivo tiene más, el informe lo dice.
