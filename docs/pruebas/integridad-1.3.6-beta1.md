# 1.3.6-beta.1: integridad, guardado, recuperación y archivos grandes

Fecha: 2026-12-24. Pruebas en GitHub Actions (Windows Server, máquinas virtuales). **Nada de esto se ha probado todavía en un equipo físico.** Documentos
ficticios; el disco lleno, la unidad desconectada y la memoria USB son discos virtuales de 96 y 128 MB creados para la prueba.

## Qué cambió

| ID | Antes, en la 1.3.5 | Ahora |
|---|---|---|
| T75 | Al guardar sobre el original no se miraba si otro programa lo había sustituido: se perdía lo ajeno sin aviso | Se compara identidad, tamaño y fecha justo antes de reemplazar. Si cambió, no se reemplaza y se ofrece otro nombre. Una copia idéntica (carpeta sincronizada) no molesta |
| T76 | Ya había temporal y reemplazo atómico, pero el error era técnico y había que empezar de nuevo. Un archivo de solo lectura se reemplazaba igual | El espacio se reserva antes de escribir; se explica el motivo; se puede reintentar o guardar en otro lugar. El solo lectura se respeta |
| T77 | Solo se miraba que empezara con `%PDF-` | El motor relee el temporal del disco y lo compara con lo que generó. Si no pasa, el original no se toca |
| T78 | Ya recuperaba los cambios. Una caída entre generar y comprobar el archivo no existía como caso | Caso nuevo cubierto; los demás documentos siguen |
| T74 | Al guardar había una copia completa en la ventana y hasta tres en el motor | La ventana escribe por partes, sin copia completa; el motor no agranda su búfer copiándolo |

**Lo que comprueba T77:** que abra, tabla de referencias, número y tamaño de páginas, protección y permisos, formulario, firmas, adjuntos, índice y, en las
páginas modificadas (hasta 200), comentarios, valores de campos, texto e imágenes. En el guardado incremental, además, que el original esté intacto byte por byte.
Y siempre, la huella SHA-256 del archivo entero: la que tenía al generarse debe ser la que se lee del disco.

**Cómo se comprobó antes de activarlo** que no rechaza archivos buenos: se hizo pasar por la comprobación cada guardado de las pruebas del motor que ya existían.
No apareció ningún rechazo.

## Defectos encontrados y corregidos

1. Una sustitución externa se sobrescribía en silencio (1.3.5).
2. Un archivo de solo lectura podía reemplazarse (1.3.5).
3. Un documento con contraseña reabierto tras una caída solo comparaba el tamaño del original (1.3.5).
4. Al pasar de 512 MB, el mensaje hablaba de «memoria para la copia de deshacer» (1.3.5). Ahora dice que el resultado supera el máximo.
5. Un cambio hecho mientras se guardaba quedaba marcado como guardado (1.3.5). Ahora sigue pendiente.
6. Si el motor caía justo antes de la comprobación, aparecía un error sin controlar (solo durante el desarrollo de esta beta).

7. Mientras THOR insistía con un archivo ocupado (hasta 0,7 s), otro programa podía sustituirlo y se sobrescribía (toda la beta y la 1.3.5). Lo mismo si el archivo
   aparecía o cambiaba durante la escritura en un nombre que THOR no conocía. Ahora se comprueba en cada intento, sin leer el contenido: 0,04 ms con 400 MB.
8. Con un PDF con contraseña y el motor detenido, nadie mantenía abierto el archivo: se podía cambiar su contenido conservando tamaño y fecha. Ahora
   la ventana lo mantiene abierto, como ya hacía con los demás.
9. Si el original se eliminaba, se movía o cambiaba de nombre, THOR lo volvía a crear sin decirlo (1.3.5). Ahora pregunta.
10. Una copia que no pasó la comprobación quedaba como guardada, sin cambios pendientes (solo durante esta beta). Ahora no cuenta como guardar.

## Pruebas

**483 de 483 aprobadas** en Windows: Core 172, motor 124, ventana 187 (en la 1.3.5 eran 432). Ninguna se debilitó. Sin paquetes NuGet con
vulnerabilidades conocidas; el análisis de dependencias (Grype) aprobó.

Las nuevas: disco lleno al empezar y por otro programa, unidad desconectada durante el guardado, FAT32, archivo bloqueado, de solo lectura, carpeta
prohibida, sustitución con el mismo tamaño y fecha, cambio justo antes de reemplazar, copia idéntica, archivo eliminado, cambio durante el guardado, resultado
dañado, caída del motor en dos momentos, restos temporales, los avisos en los dos idiomas y el canal con el motor. Once
prueban el reemplazo solo: siete de ellas fallan con el código anterior.

Al cerrar la beta: un bit cambiado en 60 lugares, con y sin contraseña, siempre se detecta (sin la huella y con contraseña no se notaba ninguno); un cambio en la página 250 de 260
modificadas; original eliminado, renombrado o desaparecido durante el guardado; copia para revisión; cifras del disco; y los avisos. La prueba del aviso antiguo, con los botones de
Windows, se cambió por las de la ventana nueva. La que aceptaba crear de nuevo un original eliminado ahora exige que se pregunte, y la de la copia sin comprobar, que los
cambios sigan pendientes.

## Comparación con la 1.3.5

Nueve rondas por versión, alternadas, un proceso nuevo por ronda, las dos versiones en la misma máquina. Cada documento usó **su propia máquina**: comparar
las versiones dentro de una fila, no una fila con otra. Mediana, con el máximo entre paréntesis; con nueve rondas no hay muestras para un percentil 99.

| 1.3.5 → beta.1 | 100 MB | 200 MB | 300 MB | 400 MB |
|---|---|---|---|---|
| Abrir, ms | 308 (362) → 312 (497) | 287 (293) → 289 (309) | 414 (441) → 409 (437) | 268 (291) → 278 (355) |
| Primera página, ms | 381 (432) → 384 (586) | 323 (350) → 350 (374) | 482 (518) → 471 (494) | 306 (324) → 309 (398) |
| Saltar a una página, ms | 165 (174) → 164 (186) | 142 (175) → 155 (168) | 196 (243) → 195 (215) | 156 (179) → 147 (167) |
| Navegar: memoria máxima, MB | 265 (270) → 264 (271) | 366 (373) → 369 (373) | 467 (473) → 469 (473) | 571 (574) → 571 (580) |
| Guardar, ms | 670 (727) → 624 (687) | 1114 (1275) → 1056 (1140) | 1332 (1569) → 1106 (1172) | 2125 (2188) → 2008 (2051) |
| …de ese tiempo, comprobar, ms | 0 → 16 (32) | 0 → 16 (79) | 0 → 48 (63) | 0 → 29 (143) |
| Guardar: máximo de la ventana, MB | 232 (239) → 118 (124) | 335 (361) → 123 (129) | 434 (438) → 120 (124) | 540 (541) → 121 (126) |
| Guardar: máximo del motor, MB | 392 (392) → 255 (255) | 757 (758) → 482 (482) | 1123 (1124) → 709 (710) | 1443 (1443) → 935 (935) |
| **Guardar: máximo total, MB** | 509 (514) → 371 (378) | 873 (877) → 604 (609) | 1240 (1242) → 824 (828) | 1562 (1564) → 1054 (1058) |
| Ventana tras cerrar, MB | 80 (84) → 82 (87) | 81 (85) → 80 (87) | 77 (86) → 75 (83) | 77 (83) → 79 (81) |

| 1.3.5 → beta.1 | 450 MB | 500 MB | 100 MB (miles de páginas de texto) |
|---|---|---|---|
| Abrir, ms | 272 (282) → 275 (285) | 449 (474) → 451 (482) | 2409 (2471) → 2407 (2474) |
| Primera página, ms | 307 (328) → 314 (333) | 515 (523) → 510 (530) | 2410 (2471) → 2407 (2474) |
| Saltar a una página, ms | 155 (174) → 143 (160) | 208 (279) → 208 (246) | 111 (127) → 111 (122) |
| Navegar: memoria máxima, MB | 623 (628) → 622 (628) | 671 (678) → 673 (677) | 343 (350) → 344 (355) |
| Guardar, ms | 2435 (2533) → 2355 (2396) | 2345 (3451) → 2010 (2284) | 1376 (1547) → 1725 (2227) |
| …de ese tiempo, comprobar, ms | 0 → 43 (44) | 0 → 63 (100) | 0 → 397 (441) |
| Guardar: máximo de la ventana, MB | 593 (597) → 122 (129) | 640 (646) → 122 (128) | 265 (274) → 147 (156) |
| Guardar: máximo del motor, MB | 1494 (1496) → 999 (999) | 1055 (1055) → 1055 (1055) | 428 (428) → 371 (371) |
| **Guardar: máximo total, MB** | 1616 (1620) → 1118 (1124) | 1679 (1681) → 1175 (1180) | 630 (636) → 517 (523) |
| Ventana tras cerrar, MB | 78 (80) → 81 (84) | 80 (84) → 82 (85) | 89 (90) → 90 (91) |

**Lectura.** Al guardar, la memoria máxima total baja entre 27 y 34 % con imágenes y 18 % con texto. La ventana deja de crecer con el documento: unos 120 MB
siempre. Abrir, navegar y cerrar quedan igual; las diferencias pequeñas (como el salto en el de 200 MB) no se repitieron en la medición anterior de la misma beta.

**Costo.** El documento de texto tarda 0,35 s más en guardar (+25 %), porque la comprobación recorre todas sus páginas. Es el precio de la comprobación, y se mantiene por
la regla de que la integridad va primero. Con imágenes, guardar no tarda más en ninguno.

**Copias.** Lo que se elimina es una copia entera en la ventana y otra en el motor. Queda una en el motor: hay que tener el archivo nuevo completo antes de escribirlo.

**Límite de 512 MB.** Se mantiene. Un documento de 511 MB al que se agrega una imagen de 4 MB no se guarda: avisa, el motor sigue vivo y el cambio queda pendiente.
La lectura del documento ya era por partes en la 1.3.5: un motor con 500 MB abiertos usa unos 34 MB.

## Huella del archivo completo: qué cuesta

La misma beta con y sin huella, nueve rondas alternadas en la misma máquina. Mediana, con el máximo entre paréntesis.

| Sin huella → con huella | 100 MB | 300 MB | 500 MB | 100 MB (texto) |
|---|---|---|---|---|
| Guardar, ms | 654 (699) → 732 (747) | 1686 (1769) → 1905 (1954) | 2656 (2869) → 2999 (3062) | 1933 (1966) → 1934 (3043) |
| …de ese tiempo, comprobar, ms | 28 (44) → 106 (122) | 19 (44) → 238 (265) | 44 (60) → 384 (408) | 347 (363) → 328 (349) |
| Guardar: máximo total, MB | 382 (384) → 381 (386) | 827 (832) → 827 (832) | 1175 (1178) → 1174 (1177) | 552 (553) → 550 (574) |

Con imágenes agrega entre 12 y 13 % al guardar: unos 0,07 s por cada 100 MB. Con texto no se nota en la mediana. No usa más memoria. **Se conserva:** es la única comprobación que cubre
todos los bytes, sin límite de páginas y también con contraseña, y 0,34 s con 500 MB se consideró aceptable. Son otras máquinas que las de la tabla anterior: no se suman las cifras.

## Avisos de guardado

Capturas reales en claro, oscuro y con el alto contraste de Windows activado, en los dos idiomas. Comprobado con la ventana de verdad:

- Botones y textos de los cuatro avisos; Entrar, Esc y las letras subrayadas; el foco empieza en el botón destacado y el lector de pantalla recibe el motivo con él.
- El botón destacado se dibuja con cada uno de los siete acentos, en claro y en oscuro; con alto contraste, con el color de Windows.
- Rutas de 600 y de unas 30.000 letras y un nombre de 240 sin espacios: la ventana mantiene su ancho y crece dos líneas como máximo. Se ve el nombre del archivo, y la ruta
  completa se puede recorrer, seleccionar y copiar.

## Limitaciones

- Entre la última mirada de cada intento y el reemplazo queda un instante mínimo en que otro programa podría cambiar el archivo.
- Si nadie tiene abierto un archivo, cambiarlo por dentro conservando identidad, tamaño y fecha no se distingue sin leerlo entero. THOR lo evita manteniéndolo abierto.
- Lo que genera un documento nuevo (combinar, comprimir, redactar, limpiar, poner contraseña) se comprueba en apertura, estructura, número de páginas y protección, no
  página por página: el resultado es distinto del original a propósito.
- Si hay más de 200 páginas modificadas, solo se comparan una por una las primeras 200. Las demás las cubre la huella, que detecta un daño al escribir, no un error al
  generar el documento.
- En unidades de red la protección depende de que el servidor respete los bloqueos. No se probó.
- Con contraseña para abrir, lo mismo: la huella cubre todos los bytes, pero no se mira página por página, porque la contraseña no se conserva.
- En FAT32, el archivo anterior puede verse con el nombre `.….thor-old` hasta que se cierra la pestaña.
- En FAT32, un archivo eliminado conserva su nombre mientras esté abierto: en vez del aviso de original eliminado sale el de que Windows no permite escribir.
- El espacio necesario es el de ese intento. PDFium vuelve a agregar algunas imágenes de las páginas vistas y el tamaño puede variar de un intento a otro: en la prueba, 8,4 MB el
  primero y 6,7 el segundo. Ya ocurría en la 1.3.5 y tiene tope; conviene revisarlo en la beta.2.
- Si la unidad no informa su espacio libre, o informa que alcanza, el aviso sale sin cifras.
- El aviso de original eliminado sale al guardar sobre ese mismo archivo, no antes.
- Tras un corte de luz puede quedar un temporal; THOR lo borra al guardar otra vez ese archivo, pasado un día.

## Evaluaciones de los puntos adicionales

Motor solo, en Linux (Xeon a 2,3 GHz); en Windows y con otro equipo las cifras cambian. Documento de 5.000 páginas de texto denso, 41 MB.

| Páginas modificadas | Comparadas | Guardar y comprobar | Texto retenido |
|---|---|---|---|
| 200 | 200 | 1,1 s | 2 MB |
| 1.000 | 200 (hoy) | 1,2 s | 2 MB |
| 1.000 | todas | 4,3 s | 12 MB |
| 5.000 | 200 (hoy) | 2,0 s | 2 MB |
| 5.000 | todas | 24,0 s | 59 MB |

El costo es leer el texto dos veces, unos 2 ms por página cada vez: procesar por bloques bajaría la memoria, no el tiempo.

**Huella del archivo completo.** Programada; medición más arriba. No reemplaza la comparación por página: esa detecta un error al generar el documento, y la huella,
uno al escribirlo.

**Comprobación completa con contraseña.** Es viable: conservando la contraseña dentro del motor aislado, 50 páginas se compararon en 0,1 s. Pero exige tenerla en memoria
mientras la pestaña esté abierta, y aun así 44 de los 60 daños de un bit pasaron, porque cayeron en datos que no se comparan.

## Pruebas de Francisco en Windows Sandbox (2026-12-24)

Windows Sandbox con 8 GB de memoria y un PDF real de 426 MB y 200 páginas. Resultado satisfactorio en todo lo que se probó:

- Apertura del documento.
- Detección del cambio de nombre hecho desde fuera, aviso de que el original ya no está y conservación del archivo renombrado.
- Con el motor finalizado a la fuerza: THOR sigue abierto, detecta la falla al ir a la página 100 y se recupera con «Reabrir documento» en un motor nuevo.
- Después de recuperar se ven la nota y el resaltado, y la pestaña sigue indicando cambios pendientes. La segunda pestaña no se vio afectada.
- Al cerrar, todos los motores terminan.

| Momento | En uso (MB) | Privada (MB) | Motores |
|---|---|---|---|
| Un documento recién abierto | 372 (interfaz 265, motor 107) | 215 | 1 |
| Tres documentos | 1.279 | 1.083 | 3 |
| Antes de finalizar el motor | 743 | 586 | PID 4444 |
| Después de recuperarlo | 754 | 596 | PID 1860 |
| Todo cerrado | 197 | 61 | 0 |
| 31 s después | 198 | 61 | 0 |

La memoria se libera al cerrar. El comportamiento en ciclos repetidos se midió en la [beta.2](rendimiento-1.3.6-beta2.md).

**Sigue pendiente de confirmar en Windows:** que los cambios queden en el archivo al guardarlo y volver a abrirlo *después* de recuperar el motor. Las pruebas automáticas lo cubren.

## Sin probar

- Un equipo físico, un disco lleno real y una memoria USB real.
- Apagar o reiniciar Windows con cambios: solo está probado con el mensaje que envía Windows.
- OneDrive, unidades de red y antivirus que bloqueen el archivo.

## Los 16 puntos de la 1.3.6

Estado encontrado al empezar, revisando el código de la 1.3.5.

| ID | Clasificación inicial | Qué hay y qué falta |
|---|---|---|
| T75 | Requiere desarrollo | Hecho en esta beta |
| T76 | Implementado parcialmente | Hecho en esta beta |
| T77 | Requiere desarrollo | Hecho en esta beta |
| T78 | Implementado y verificado | Ampliado en esta beta. Falta un apagado real |
| T74 | Requiere medición | Medido y mejorado en esta beta. Falta un PDF real grande |
| T09 | Requiere medición | Hay medición del motor con 2.000 páginas y saltos en esta beta. Faltan zoom, desplazamiento rápido, pestañas, CPU y escaneos |
| T68 | Requiere medición | Reposo y caché ya existen, con pruebas. Falta el ensayo con 10 PDF y dos modificados |
| T70 | Requiere medición | Al llegar su turno, una página que ya no se ve no se dibuja. No se cancela la que ya empezó. Falta medir el trabajo perdido |
| T71 | Requiere medición | Hay mediciones sueltas. Faltan ciclos repetidos, identificadores de Windows y pausas p50, p95 y p99 |
| T72 | Requiere medición | Sin medición separada de arranque en frío y en caliente |
| T73 | Requiere medición | 257 MB instalado: programa, .NET, PDFium y qpdf 161,5; traductor 76,4; OCR 19,2. Falta el detalle y buscar duplicados |
| T44 | Implementado parcialmente | Ya avisa de firma, contraseña, formulario y adjuntos en varias operaciones. Falta uniformar y revisar marcadores y comentarios |
| T46 | Requiere corrección | El README dice que PDF a Word necesita Office; el programa y la ficha de la Store dicen que no. Falta probar en un Windows limpio |
| T82 | Implementado parcialmente | Ya informa lo encontrado, lo quitado y lo no revisado, en una sola lista. Falta separarlo |
| T83 | Implementado parcialmente | Verificado con qpdf, MuPDF, pypdf, Poppler y pyHanko, y por Francisco en Adobe. Faltan Edge, Foxit, PDF-XChange y SumatraPDF |
| T84 | Implementado parcialmente | Hay pruebas de teclado, temas y contraste. Faltan Narrador, 4K, dos monitores, usuario estándar y actualización real |

## Tamaño

Instalado: 257 MB, igual que la 1.3.5. ZIP portable: unos 137 MB, igual. Ninguna dependencia nueva.
