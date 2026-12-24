# 1.3.6-beta.2: navegación, memoria, arranque y tamaño

Fecha: 2026-12-24. Pruebas en GitHub Actions (Windows Server, máquinas virtuales de 4 núcleos y 16 GB). Francisco la probó después en Windows Sandbox (al final);
**falta un equipo físico.** Documentos ficticios. Las cifras del equipo de Francisco están al final y no se mezclan con estas.

## Seguimiento

| ID | Mejora | Estado inicial | Cambio realizado | Evidencia | Resultado | Pendientes |
|---|---|---|---|---|---|---|
| T09 | Navegar 100, 500, 1.000 y 2.000 páginas | Sin medir con la ventana | El de T70 | Tablas de «Navegación» | Mejora en todos los tamaños | Equipo físico |
| T68 | Reposo y caché con 1, 3, 5 y 10 documentos | Ya existía, sin ensayo completo | **Ninguno:** ya estaba bien | Tabla de «Pestañas» | Completado con evidencia | Equipo físico |
| T70 | Prioridad y cancelación del dibujo | Se dibujaba por orden de llegada | Primero lo que se ve; después las vecinas; al final, enlaces y miniaturas | «Navegación» y pruebas `RenderTurnsTests`, `DrawingOrder_…` | Mejora | Ninguno |
| T71 | Memoria, 20 ciclos y fugas | Mediciones sueltas | **Ninguno:** no se encontró fuga | Tabla de «Ciclos» | Completado con evidencia | Equipo físico |
| T72 | Arranque y apertura | Sin medir en frío y en caliente | El archivo se abre fuera del hilo de la ventana; el informe separa disco y ventana | Tabla de «Arranque» | Sin cambio de tiempo; la ventana ya no se congela si el disco demora | Capturar un caso lento en el equipo de Francisco |
| T73 | Tamaño | 257 MB sin desglose reciente | **Ninguno** | «Tamaño» | Completado: no hay nada que quitar sin perder algo | Decisión opcional |
| A | Demora al guardar miles de páginas | +0,30 s respecto de la 1.3.5 | Ninguno: tres intentos sin beneficio, retirados | «Guardar» | **No se redujo** | Decidir la alternativa |
| B | Imágenes repetidas al guardar | Reproducido | Se quita de lo agregado lo que es idéntico al original | «Observación B» | Resuelto | Con contraseña no se aplica |
| C | Dos avisos al guardar con el nombre original | Reproducido | Un solo aviso | Prueba en `SafeSaveTests` | Resuelto | Ninguno |
| D | Qué motor es de cada documento | El informe no lo decía | Una línea por documento | Prueba y capturas | Resuelto | Ninguno |

## Cómo se midió

Nueve rondas por versión, alternadas, un proceso nuevo por ronda y las tres versiones en la misma máquina. Cada tabla usó **su propia máquina**: comparar dentro de una fila, no entre
tablas. Se muestra la mediana. Con nueve rondas no hay muestras para un percentil 95 o 99 entre rondas; los p95 y p99 que aparecen se calculan dentro de cada ronda, con cientos
de muestras. Los 20 ciclos son una serie por versión. Las herramientas quedaron en `tools/desarrollo/comparar-versiones/`.

## Navegación (T09 y T70)

| beta.1 → beta.2 | 100 páginas, texto (1) | 500 escaneadas | 1.000 mixtas | 2.000 de texto |
|---|---|---|---|---|
| Saltar a una página, mediana, ms | 79 → 36 | 190 → 96 | 86 → 43 | 60 → 32 |
| …percentil 95, ms | 127 → 76 | 361 → 118 | 143 → 75 | 113 → 61 |
| Cuadros en blanco al desplazarse rápido, % | 50 → 3 | 93 → 46 | 60 → 4 | 45 → 1 |
| Blanco más largo, ms | 743 → 48 | 2.458 → 1.786 | 2.253 → 54 | 1.368 → 19 |
| Nítido al cambiar el zoom, mediana, ms | 93 → 31 | 159 → 111 | 50 → 32 | 32 → 31 |
| Página lista al soltar la barra, ms | 59 → 30 | 400 → 138 | 85 → 20 | 51 → 4 |
| CPU de la ventana durante el recorrido, s | 7,6 → 9,2 | 9,6 → 10,3 | 10,7 → 12,3 | 7,8 → 9,0 |
| Pausa de la ventana, p95, ms | 28 → 28 | 47 → 49 | 57 → 63 | 35 → 38 |
| Pausa de la ventana, máxima, ms | 59 → 78 | 70 → 85 | 92 → 96 | 77 → 82 |
| Memoria máxima total, MB | 196 → 201 | 258 → 220 | 248 → 213 | 300 → 234 |
| Memoria del motor al terminar, MB | 35 → 30 | 50 → 39 | 33 → 63 | 42 → 65 |

La 1.3.5 da lo mismo que la beta.1 en todos (diferencias dentro de la variación de cada máquina).
(1) Medido antes del último ajuste del orden, el que mejoró el arrastre de la barra; no se repitió.

**Qué cambió.** Antes se dibujaba en el orden de los pedidos; ahora, cada vez que el motor queda libre, pasa lo que se está viendo. La primera versión de este cambio usaba la «página actual», que
al arrastrar la barra se actualiza tarde: en el escaneo, la página tardaba 720 ms en vez de 410 al soltarla. Se corrigió mirando la posición real en pantalla.

**Costo.** Entre 7 y 21 % más de CPU de la ventana mientras se recorre rápido, porque se dibujan páginas que antes quedaban en blanco, y hasta 20 ms más en la pausa más larga.
En dos documentos el motor termina con unos 25 a 30 MB más, aunque el máximo total baja.

## Pestañas (T68)

Uno, tres, cinco y diez documentos, dos de ellos con cambios sin guardar.

| 1.3.5 → beta.1 → beta.2 | 3 documentos | 5 documentos | 10 documentos |
|---|---|---|---|
| Recién abiertos, MB en total | 197 → 196 → 196 | 269 → 270 → 272 | 409 → 411 → 413 |
| Tras el reposo, MB en total | 233 → 230 → 232 | 245 → 251 → 252 | 232 → 228 → 233 |
| Motores en reposo | 0 | 2 | 7 |
| Volver a una pestaña despierta, máximo, ms | 108 → 107 → 92 | 92 → 96 → 76 | 111 → 78 → 93 |
| Volver a una en reposo, mediana, ms | – | 206 → 218 → 206 | 219 → 210 → 202 |
| Posiciones perdidas | 0 | 0 | 0 |
| Cambios sin guardar perdidos | 0 | 0 | 0 |
| Todas cerradas, MB de la ventana | 106 → 107 → 110 | 116 → 115 → 118 | 120 → 115 → 121 |

Con un documento: 138 → 136 → 135 MB abierto. Los motores con cambios sin guardar no se ponen en reposo. Diez documentos en reposo ocupan menos que cinco porque descansan siete motores. No se cambió nada.

## Ciclos repetidos (T71)

Abrir un PDF de 300 MB, recorrerlo, anotarlo, guardarlo y cerrarlo, veinte veces en la misma ventana. Memoria privada de la ventana después de cerrar.

| | Al empezar | Ciclo 1 | Ciclo 5 | Ciclo 10 | Ciclo 15 | Ciclo 20 | En reposo |
|---|---|---|---|---|---|---|---|
| 1.3.5, MB | 55 | 69 | 73 | 74 | 73 | 74 | 72 |
| beta.1, MB | 56 | 79 | 73 | 76 | 67 | 67 | 70 |
| beta.2, MB | 55 | 80 | 80 | 82 | 76 | 76 | 75 |
| beta.2, identificadores de Windows | 598 | 687 | 702 | 697 | 702 | 696 | |

- **No crece:** después del primer ciclo queda estable, y lo mismo los identificadores, los hilos, los objetos GDI (18) y USER. Cero motores y cero temporales al terminar.
- La diferencia entre versiones (75 frente a 70 MB) es menor que la variación entre ciclos: la beta.1 llegó a 84 MB en otra serie.
- Queda en memoria un solo documento cerrado, siempre el último, en las tres versiones; no se acumulan.
- La memoria se mide después de una recolección de la prueba. El programa no fuerza liberaciones nuevas.

## Arranque y apertura (T72)

Versión publicada, ejecutable real. «Caliente»: ya se había abierto antes. «Frío»: con la caché de archivos de Windows vaciada; depende casi por completo del disco de la máquina virtual y varía mucho.

| Mediana, ms | 1.3.5 | beta.1 | beta.2 |
|---|---|---|---|
| Caliente, sin documento: ventana lista | 758 | 751 | 759 |
| Caliente, con un PDF de 300 MB: ventana | 807 | 818 | 815 |
| …primera página | 1.248 | 1.258 | 1.275 |
| Segundo documento, con THOR ya abierto | 468 | 468 | 463 |
| Frío, sin documento: ventana (máximo) | 7.784 (25.170) | 6.049 (17.585) | 5.993 (11.565) |
| Frío, con un PDF: primera página (máximo) | 7.408 (8.787) | 8.268 (15.884) | 7.701 (13.628) |

De la primera página en caliente, el motor aislado demora 134 ms y el análisis 39. No hay cambio de tiempo entre versiones. En frío, la variación es mayor que cualquier diferencia: no permite
concluir. No es un arranque tras encender el equipo.

## Guardar (T72 y observación A)

| Mediana, ms | 300 MB, imágenes | 100 MB, miles de páginas de texto |
|---|---|---|
| Guardar: 1.3.5 → beta.1 → beta.2 | 2.226 → 2.241 → 2.237 | 1.482 → 1.662 → 1.744 |
| La misma medida en otra máquina | 2.081 → 2.105 → 2.128 | 1.438 → 1.734 → 1.739 |
| De ese tiempo, comprobar: beta.1 → beta.2 | 335 → 345 | 346 → 333 |
| Memoria máxima total, MB | 1.252 → 836 → 838 | 628 → 514 → 507 |

**Observación A: no se logró reducir.** Se probaron tres cosas y ninguna dio un beneficio repetible, así que se retiraron y la comprobación queda **idéntica a la de la beta.1**:

1. Leer por bloques: de 18.612 lecturas a unas 650, pero solo 13 a 16 ms menos, dentro de la variación.
2. Calcular la huella a la vez que se compara con el original: sin diferencia.
3. Lo anterior sin la lectura por bloques: 381 ms, sin beneficio.

Es trabajo real: leer del disco dos veces 115 MB, calcular la huella y recorrer miles de páginas. Queda una alternativa, **no programada:** revisar la estructura mientras el archivo se
está escribiendo, y no después. Podría ahorrar cerca de 0,2 s (estimado, no medido), pero cambia el orden de la protección recién validada. Se recomienda no hacerlo.

Las cifras de beta.2 de estas tablas incluyen los intentos retirados.

## Observación B: imágenes repetidas

PDFium vuelve a escribir todo objeto que haya **leído**, no solo lo cambiado. Ahora se quita de lo agregado cada objeto que sea idéntico al del original; si hay cualquier duda, queda.
El original no se toca, y la comprobación posterior es la misma.

| Agregar una nota a un PDF de 100 MB con fotos | beta.1 | beta.2 |
|---|---|---|
| Sin haber recorrido el documento | 719 KB más | 2 KB más |
| Tras ver 20 páginas | 14.467 KB más | 18 KB más |

Medido con el motor solo, en Linux. No se aplica con contraseña, porque el cifrado cambia en cada escritura y no se puede comparar.

**Leído con otros programas:** once documentos guardados así (LibreOffice, MuPDF, pypdf, estructura de Acrobat, linealizado, cifrados, firmado, certificado y dos de 100 MB) se abrieron con MuPDF y
pypdf; los nueve pequeños, además, con qpdf y Poppler, sin avisos. La firma del firmado sigue íntegra y válida (pyHanko). En los dos grandes, las páginas comparadas se ven idénticas píxel por píxel, sin contar las notas.
El documento certificado que no permite comentarios se rechazó, como corresponde.

## Observación C: un solo aviso

Al elegir el nombre de un original que ya no estaba, THOR preguntaba si reemplazarlo y después avisaba que ya no existía. Ahora sale solo el segundo. Si el archivo
vuelve a aparecer mientras tanto, se detecta y no se pisa.

## Observación D: «Medir rendimiento»

Una línea por documento: nombre, PID del motor, estado (activo, en reposo, detenido, recuperándose), memoria en uso, memoria privada y CPU. Solo aparece el nombre del archivo, nunca la ruta. La
apertura se separa en archivo, espera de la ventana, motor y análisis, para distinguir si una demora es del disco o de THOR. Un motor que se cayó sin que nadie lo hubiera usado todavía
figura como detenido.

## Tamaño (T73)

257 MB instalado y 137 MB comprimido, igual que antes: traductor 76,4 MB, OCR 19,2 MB, y programa, .NET, PDFium y qpdf 161,5 MB.

- **Duplicados exactos:** 2,1 MB (un componente de diagnóstico de .NET con dos nombres y un vocabulario del traductor). No se tocan: .NET busca el suyo por nombre, y cada par de idiomas necesita su vocabulario.
- **Textos de .NET en 12 idiomas que THOR no usa:** unos 8 MB. No se quitaron, porque el encargo pide no eliminar idiomas. Es la única reducción sin riesgo conocido, si Francisco la autoriza.
- Modelos, licencias y motores: todos en uso.

## Descartado

| Idea | Motivo |
|---|---|
| Iniciar el motor junto con la ventana | La primera página aparecía 0,21 s antes (1.392 → 1.179 ms), pero la ventana 0,16 s después (979 → 1.143). Empeora algo para mejorar otra cosa |
| Leer por bloques y huella en paralelo al comprobar | Sin beneficio repetible |
| Leer por bloques al abrir | Sin beneficio: las páginas están repartidas por el archivo |
| Cancelar un dibujo ya empezado | La espera máxima es una sola página, y obliga a cambiar el protocolo con el motor. Las que pasaron de largo ya no se dibujan |
| Comparar todos los objetos pequeños al guardar | Demoraba más el guardado en documentos con miles de objetos, para ahorrar pocos KB |
| ReadyToRun | Fuera de alcance: sigue desactivado por decisión de Francisco |

## Pruebas

**510 de 510 aprobadas** en Windows: Core 172, motor 145, ventana 193. En la beta.1 eran 483 y siguen todas; ninguna se quitó, debilitó ni desactivó. Sin paquetes NuGet con vulnerabilidades
conocidas, y el análisis de dependencias (Grype) aprobó.

Las 27 nuevas cubren: lo que se quita y lo que se conserva al guardar, con archivos dañados al azar; el orden y la cancelación de los turnos de dibujo; que tras arrastrar la barra vaya primero lo que se
ve; el informe por documento, en los dos idiomas; el orden de varios archivos abiertos a la vez; el aviso único; y que lo guardado después de recuperar el motor esté en el archivo.

Durante el desarrollo falló una, nueva: un motor caído figuraba como activo hasta que alguien lo usara. Se corrigió el informe.

## Seguridad

- Sin dependencias nuevas, sin red, sin registros. Los límites de aislamiento y el de 512 MB no cambiaron. ReadyToRun sigue desactivado.
- El código nuevo que lee datos del PDF (`IncrementalTrim`) corre dentro del motor aislado, valida longitudes y posiciones, y se probó con miles de archivos dañados al azar: ante algo
  raro no cambia nada. Lo que produce pasa por la misma comprobación y la misma huella SHA-256 que en la beta.1.
- El archivo se sigue abriendo solo para lectura y compartido igual que antes; solo cambió el hilo que lo hace.
- «Medir rendimiento» no muestra rutas.

## Equipo físico de Francisco: referencia, sin repetir

Windows 11, 32 GB, versión 1.3.5, mediana de siete: inicio 741 ms, apertura 102, primera página 129, dibujo 61 ms por página, 281 MB en total. Hubo dos aperturas de
1.592 y 1.745 ms, casi todo en la lectura inicial (1.425 y 1.643 ms). **No se reprodujo:** en las máquinas de prueba esa lectura demora entre 1 y 61 ms. No se atribuye una causa: puede
ser el antivirus, el disco o que la ventana estuviera ocupada. Lo que sí se corrigió es la consecuencia, porque la ventana quedaba congelada mientras tanto, y ahora el informe
dice si la demora fue del archivo o de la ventana.

## Validación de Francisco en Windows Sandbox

2026-12-24, 8 GB de memoria, con un PDF real de 426 MB y 200 páginas. Las 11 comprobaciones manuales fueron satisfactorias y aprobó la beta.2.

| Medida | Resultado |
|---|---|
| Apertura y primera página | 368 ms y 143 ms |
| Dibujo medio | 59 ms por página, en 108 dibujos |
| Ocho documentos abiertos, ocho motores activos | 753 MB en uso, 465 privados |
| Después del reposo, tres motores activos | 490 MB en uso, 305 privados |
| Todos cerrados | 212 MB en uso, 66 privados, ningún motor |
| Nota y resaltado agregados | El archivo pasó de 447.530.202 a 447.531.497 bytes: 1.295 más |

También comprobó que, tras cerrar a la fuerza el motor, la nota y el resaltado se recuperan, se guardan y siguen ahí al reabrir (quedaba pendiente desde la beta.1), y que un cambio de nombre externo
muestra un solo aviso. Dejó dos observaciones: la «primera página» de pestañas de fondo y una apertura de 3.553 ms. Se resolvieron en la [beta.3](avisos-1.3.6-beta3.md).

## Limitaciones y riesgos

- **Guardar miles de páginas de texto** sigue tardando unos 0,3 s más que en la 1.3.5: es el precio de la comprobación.
- **Escaneos:** en un desplazamiento muy rápido todavía se ve en blanco cerca de la mitad de los cuadros. Dibujar cada página escaneada demora más que un cuadro de pantalla.
- **Más CPU al recorrer rápido**, hasta 21 % en la ventana. Con batería puede importar; no se midió.
- **Tras cerrar un documento**, la ventana conserva entre 6 y 8 MB más que la beta.1 en las pruebas de un solo documento. No crece con los ciclos. No se aisló la causa.
- **Objetos repetidos:** si hay más de 1.500 candidatos solo se revisan los pesados, y solo si suman 1 MB o más. Con contraseña no se aplica.
- Las máquinas virtuales no dicen cómo será en un equipo físico: solo sirve la comparación dentro de cada fila.

## Sin probar

- Equipo físico, unidades de red, disco dormido y antivirus que demore la apertura: esto último solo se simuló en el código.
- Escaneos reales, y pantallas de más de 60 Hz.
- La persistencia después de recuperar el motor la confirmó Francisco el mismo día.
