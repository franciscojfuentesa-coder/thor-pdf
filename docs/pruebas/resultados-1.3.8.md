# 1.3.8: resultados de las betas

Fecha: 2026-12-25. Rama `claude/windows-1.3.8`, creada desde la última compilación satisfactoria de la 1.3.7. **Sin fusionar ni publicar: falta la revisión de Francisco.** Criterios:
[criterios-1.3.6-a-1.4.0.md](../criterios-1.3.6-a-1.4.0.md).

## Compilación

[Compilación](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51770611764) del 2026-12-25, commit `918509e`: **813 pruebas aprobadas de 813** (285 de lógica, 242 del motor y 286 de la ventana). La 1.3.7 tiene 667.

| Archivo de la compilación | Tamaño | Disponible hasta |
|---|---|---|
| `thor-pdf-portable` | 137,5 MB: 0,1 MB más que la 1.3.7 | 2027-03-25 |
| `thor-pdf-msix` | 414 MB | 2027-03-25 |

SHA-256 de `THOR-PDF-1.3.8-beta.3-win-x64-portable.zip`: `885ce28d3249013719f8e25ea140163c23c1b7a0aa1c39f51873cfb14172e57a`. Sin firma, como toda versión de prueba.

## Resultados manuales de Francisco

Las 53 pruebas manuales de la 1.3.7 y la 1.3.8 se hicieron juntas sobre la compilación acumulativa **1.3.8-beta.3**: 45 aprobadas, 7 con observaciones y 1 fallida. Las observaciones y dónde se resolvió cada una:
[resultados-1.3.9-beta6.md](resultados-1.3.9-beta6.md#incidencias). El campo de recorte tapaba lo escrito, aunque el recorte se aplicaba bien. Imprimir con y sin comentarios se comprobó con PDF-XChange Lite. Los comentarios se vieron
bien en Adobe Acrobat Reader, Foxit, PDF-XChange Editor y SumatraPDF; en Edge, con observaciones.

## Los 20 puntos

«Verificado» quiere decir que una prueba automática lo comprueba en Windows, con la ventana y el motor de verdad. La validación manual está más arriba.

| ID | Mejora | Beta | Estado | Cómo quedó |
|---|---|---|---|---|
| T36 | Páginas en blanco y duplicadas | 1 | Verificado | Antes, después o al final; del tamaño de la elegida o de un formato. Los campos y comentarios de una copia no quedan unidos a los del original |
| T37 | Copiar páginas entre pestañas | 1 | Verificado | Desde un botón o con Ctrl+C y Ctrl+V. Entran con sus cambios sin guardar y como se ven, también giradas. Un PDF que no lo permite se rechaza |
| T38 | Varias páginas a la vez, y deshacer | 1 | Verificado | Ctrl, Mayús o «Elegir». Cada paso se deshace y se rehace, con lo que estaba elegido |
| T39 | Recortar y cambiar el tamaño | 1 | Verificado | Son opciones separadas. Oficio mide 216 × 330 mm exactos. El aviso dice que recortar no elimina datos |
| T40 | Pares e impares | 1 | Verificado | En la ventana de miniaturas y dentro de un intervalo |
| T41 | Dividir por tamaño | 1 | Verificado | Se mide cada archivo ya generado. Avisa qué página supera sola el máximo |
| T42 | Dividir según el índice | 1 | Verificado | Con nivel. Los destinos repetidos no crean archivos vacíos; la portada sin título queda en «Comienzo» |
| T43 | Intercalar | 1 | Verificado | Con el segundo al revés si hace falta. Las páginas que sobran se conservan |
| T17 | Proporciones al cambiar el tamaño | 2 | Verificado | Se conservan por defecto; libres con Mayús o sin el candado. También en páginas giradas |
| T18 | Recortar una imagen | 2 | Verificado | Lo demás no se mueve. Dice que solo cambia lo visible. Una imagen inclinada hay que enderezarla antes |
| T19 | Giro y transparencia | 2 | Verificado | Se guardan, se releen y se deshacen. La transparencia que ya traía el PDF también se lee |
| T20 | Teclado y medidas | 2 | Verificado | Flechas de 0,5 y 5 mm, ancho y alto en milímetros. Mantener la tecla es un solo paso de deshacer |
| T21 | Alineación y guías | 2 | Verificado | Bordes y centros, con otras imágenes, párrafos y la página. Tira igual con cualquier ampliación y se puede apagar |
| T22 | Copiar imágenes entre PDF | 2 | Verificado | La copia no depende del origen, que no cambia. Un JPEG común va sin perder calidad. Los permisos se respetan |
| T32 | Imprimir con o sin comentarios | 2 | Verificado en parte | Aparte de lo que se oculta en pantalla. La vista previa la dibuja lo mismo que imprime. **Con impresora, a mano** |
| T23 | Optimizar al guardar | 3 | Verificado | «Guardar una copia más liviana». Un guardado normal deja las fotos byte por byte como estaban |
| T64 | Tres perfiles | 3 | Verificado | Cada uno pesa menos que el anterior. El texto sigue siendo texto, y los dibujos, dibujos |
| T65 | Tamaño máximo | 3 | Verificado | Una prueba baja un documento de más de 15 MB a menos de 5 MB. A lo más tres intentos. Si no cabe, dice los bytes exactos |
| T66 | Valores a mano | 3 | Verificado | Con límites y estimación. En las pruebas, la estimación quedó a menos de 15 % del resultado |
| T67 | Comparar antes y después | 3 | Verificado | A la misma escala, moviéndose juntas. Avisa que se pierde detalle, y descartar no escribe nada |

## Otros lectores

Con el motor en Linux y documentos ficticios de tres páginas se generaron cuatro archivos: comprimido, con imágenes giradas 15°, transparentes y recortadas, con una imagen pegada desde otra página, y organizado con una página
girada y otra repetida. qpdf no encontró errores, pypdf leyó sus páginas y su texto, y MuPDF y Poppler los dibujan como PDFium. **Edge, Adobe, Foxit y SumatraPDF, a mano.**

## Defectos encontrados

| Qué pasaba | Desde | Estado |
|---|---|---|
| Comprimir podía dejar opaca, sin aviso, una imagen con transparencia suave | Antes de la 1.3.6 | Corregido aquí y en la 1.3.7. **La 1.3.6 publicada lo tiene** |
| Mover una imagen que sale en parte de la página la achicaba o la corría de más | Antes de la 1.3.6 | Corregido aquí. **La 1.3.6 y la 1.3.7 todavía lo tienen** |
| Dividir por tamaño se detenía con un error | beta.1 | Corregido en la beta.3 |

## Rendimiento frente a la 1.3.7

Las dos versiones, alternadas en la misma máquina de GitHub, nueve rondas cada una: mediana y, entre paréntesis, la peor ronda.

| Medida | 1.3.7 | 1.3.8 |
|---|---|---|
| Abrir y ver un PDF de texto de 2.000 páginas | 372 (408) ms | 356 (412) ms |
| Abrir y ver uno mixto de 1.000 páginas | 399 (421) ms | 400 (464) ms |
| Primera página de uno de imágenes de 100 MB | 517 (526) ms | 550 (572) ms |
| Saltar a una página, 2.000 de texto: mediana y percentil 95 | 27 y 50 ms | 27 y 50 ms |
| Saltar a una página, 1.000 mixtas: mediana y percentil 95 | 32 y 56 ms | 35 y 68 ms |
| Memoria máxima al recorrer 1.000 páginas mixtas | 231 (266) MB | 225 (269) MB |
| Memoria con 10 pestañas abiertas, y en reposo | 408 y 230 MB | 410 y 228 MB |
| Volver a una pestaña dormida, entre 10 | 158 (184) ms | 155 (162) ms |
| Guardar una nota en 100 MB: tiempo y memoria extra | 507 ms, 117 MB | 518 ms, 114 MB |
| Ventana vacía | 53 MB | 53 MB |
| Tras cerrar el documento de 100 MB | 73 (75) MB | 74 (78) MB |

**En resumen:** igual en casi todo. Abrir el documento de 100 MB de imágenes tomó unos 45 ms más, y su primera página unos 30: se repitió en la mayoría de las rondas y no se encontró la causa. En los de texto y mixtos la
apertura no cambió. No se comparó directamente con la 1.3.6; sí la 1.3.7 con ella, en [resultados-1.3.7.md](resultados-1.3.7.md).

Esta tabla se midió antes de las dos últimas correcciones de lectura, que vienen de la 1.3.7. Lo único que ellas tocan, desplazarse, se midió aparte y tarda lo mismo.

**Dos sospechas revisadas.** En las compilaciones, una prueba anotaba más memoria (209 a 262 MB, contra 133 a 135) y otra guardaba más lento que en la 1.3.7. Corridas solas, seis veces cada una y alternadas, la memoria es igual (24,4 y 24,6 MB)
y «Guardar como PDF» toma 1,9 y 2,0 segundos de mediana, con vueltas de 1,3 a 3,2. La diferencia viene del proceso de pruebas, que corre muchas más. «Guardar una copia» dio 2,2 y 2,6 segundos, con vueltas de 1,4 a 4,3: no alcanza para
afirmar que cambió. Una prueba nueva abre y cierra cuatro veces las ventanas de organizar, comprimir, comparar e imprimir: no queda ninguna en memoria.

En un documento de 2.000 páginas, elegir las impares tomó entre 0,2 y 0,3 segundos; duplicar 1.000, entre 0,9 y 1,4, y deshacerlo, entre 0,4 y 0,5.

## Límites

- Las fotos repetidas o con transparencia no se comprimían. Resuelto en la 1.3.9-beta.6.
- Recortar una imagen solo cambia lo que se ve. Para borrar información está Proteger › Marcar zonas.
- De un PDF con contraseña no se copian imágenes, porque Editar › Imágenes no se abre en él.

## Pruebas manuales

Hechas. Se conserva la lista como referencia.

Con documentos ficticios. Conviene hacerlas después de las de la 1.3.7.

| # | Dónde | Qué hacer | Qué debería ver |
|---|---|---|---|
| 1 | Windows 11 | Organizar › Organizar con miniaturas. Elija dos páginas con Ctrl+clic y pulse Ctrl+D; después Ctrl+Z y Ctrl+Y | Aparecen dos copias, se van y vuelven, con lo mismo elegido |
| 2 | Windows 11 | Recorte 20 mm a la izquierda de una página, cambie otra a oficio y guarde como PDF nuevo | La miniatura muestra el recorte. El archivo nuevo se ve igual, y el original no cambió |
| 3 | Edge | Abra en Edge el PDF del punto 2 | Mismos tamaños y recorte |
| 4 | Windows 11 | Con dos documentos abiertos, copie páginas de uno (Ctrl+C) y péguelas en el otro (Ctrl+V) | Entran donde se eligió. El primer documento no cambia |
| 5 | Windows 11 | Divida un PDF grande por tamaño, y pulse Esc a mitad de camino en un segundo intento | Archivos bajo el máximo. Al cancelar dice cuántos quedaron |
| 6 | Windows 11 | Intercale un escaneo de anversos con uno de reversos | Las páginas quedan alternadas |
| 7 | Windows 11 | Editar › Imágenes: elija una, escriba otro ancho, gírela 15°, póngale 40 % de transparencia y muévala con las flechas | Cada cambio se ve en la página. Ctrl+Z los deshace uno por uno |
| 8 | Windows 11 | Recorte una imagen, guarde una copia y ábrala en Edge | Se ve solo la parte elegida, en su lugar, y lo demás no se movió |
| 9 | Windows 11 | Arrastre una imagen cerca del borde de otra, con y sin «Alinear al mover» | Aparece una línea y la imagen se acomoda. Apagado, no |
| 10 | Windows 11 | Copie una imagen de un documento a otro | Queda del mismo tamaño y en el mismo lugar |
| 11 | Con impresora | Imprima un documento con comentarios, una vez con ellos y otra sin ellos («Microsoft Print to PDF» sirve) | Lo impreso es igual a la vista previa |
| 12 | Windows 11 | Comprima un PDF suyo de unos 18 MB con «Que pese menos de…» 5 MB. Compare al 200 % y guárdelo | El archivo pesa menos de 5 MB y el texto se puede seleccionar. Si no cabe, dice cuánto pesa |
| 13 | Edge y Adobe | Abra ese archivo | Se ve igual que en THOR |
| 14 | Windows 11 | Comprima otra vez y pulse Descartar | No aparece ningún archivo nuevo |
