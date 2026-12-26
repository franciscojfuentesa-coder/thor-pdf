# 1.3.7: resultados de las betas

Fecha: 2026-12-25. Versión `1.3.7-beta.3`, que reúne las tres betas. **Sin fusionar ni publicar: falta la revisión de Francisco.**

## Compilación

[Compilación de cierre](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51768588852) del 2026-12-25, commit `bca13b3`: **667 pruebas aprobadas de 667** (218 de
lógica, 196 del motor y 253 de la ventana). La 1.3.6 tenía 543.

| Archivo de la compilación | Tamaño | Disponible hasta |
|---|---|---|
| `thor-pdf-portable` | 137,4 MB, igual que la 1.3.6 | 2027-03-25 |
| `thor-pdf-msix` | 414 MB | 2027-03-25 |

SHA-256 de `THOR-PDF-1.3.7-beta.3-win-x64-portable.zip`: `6d86e77b8716f57ab3d0a02e82b3c75bb7fa9309be3ff34ad6b9089676cb6aa8`. Sin firma, como toda versión de prueba.

## Resultados manuales de Francisco

Las 53 pruebas manuales de la 1.3.7 y la 1.3.8 se hicieron juntas sobre la compilación acumulativa **1.3.8-beta.3**: 45 aprobadas, 7 con observaciones y 1 fallida. Las observaciones y dónde se resolvió cada una:
[resultados-1.3.9-beta6.md](resultados-1.3.9-beta6.md#incidencias). La 1.3.7 no se probó por separado.

## Los 17 puntos

«Verificado» quiere decir que una prueba automática lo comprueba en Windows, con la ventana y el motor de verdad. La validación manual está más arriba.

| ID | Mejora | Beta | Estado | Cómo quedó |
|---|---|---|---|---|
| T01 | Recordar el lugar de lectura | 1 | Verificado | Página, altura, zoom y modo de vista, por documento. Se guarda con los recientes y se borra con ellos. Si el archivo cambió de tamaño o de fecha, se abre desde el principio |
| T02 | Buscar sin tildes | 1 | Verificado | «pagina» encuentra «página». La ñ es siempre distinta de la n. «Distinguir tildes» y mayúsculas, opcionales |
| T03 | Lista de resultados | 1 | Verificado | Fragmento, página y cantidad. Se detiene, y una búsqueda nueva anula la anterior. La lista muestra un máximo y avisa; F3 llega a las demás |
| T04 | Atrás y adelante | 1 | Verificado | Alt+flechas, botones laterales y barra de página. Por pestaña. Desplazarse un poco no se anota |
| T05 | Desplazamiento suave | 1 | Verificado | Apagado si no se pide. Respeta las animaciones de Windows. En reposo no trabaja |
| T06 | Mover pestañas | 2 | Verificado | Arrastrando, con una marca del destino; Esc cancela. También con teclado y menú. No recarga el documento |
| T08 | Recuperar pestañas cerradas | 2 | Verificado | Ctrl+Mayús+T, en el mismo lugar. Solo en memoria. No devuelve cambios descartados. Avisa si el archivo ya no está |
| T24 | Color de las notas | 2 | Verificado | Conserva autor, respuestas y estados. Deshacer y rehacer. Queda al guardar y reabrir |
| T25 | Tamaño de los comentarios | 2 | Verificado | Normal, grande y muy grande, solo en pantalla |
| T26 | Posición y accesibilidad de las tarjetas | 2 | Verificado en parte | Cuatro esquinas y tamaños equivalentes de 100 a 200 %, con los botones a la vista. **Narrador y escalas reales, a mano** |
| T34 | Fechas según la región | 2 | Verificado | es-CL y en-US, zonas horarias y cambio de día y de año. La fecha del PDF no se toca |
| T27 | Ordenar y filtrar | 3 | Verificado | Por página, fecha o autor. Las respuestas siguen a su comentario; los que no tienen autor, al final |
| T28 | Pendientes por página | 3 | Verificado | En las miniaturas. Cuenta conversaciones, no respuestas |
| T30 | Resolver varios juntos | 3 | Verificado | Todos o ninguno. Dice cuántos cambió y cuántos están bloqueados. Un solo Ctrl+Z |
| T31 | Ocultar comentarios en pantalla | 3 | Verificado | Formularios y ocultaciones definitivas siguen igual. El aviso aclara que siguen en el PDF |
| T33 | Acciones en el panel | 3 | Verificado | Responder, resolver y reabrir sin mover la lectura. El borrador sobrevive al cambio de filtro |
| T35 | Otros lectores e ícono en páginas giradas | 3 | Verificado en parte | Ver abajo. **Edge, Adobe, Foxit, PDF-XChange y SumatraPDF, a mano** |

## Integridad: cuatro defectos que venían de antes

Aparecieron al preparar la 1.3.8 y están también en la 1.3.6 publicada. Los cuatro quedaron corregidos aquí, con prueba.

| Qué pasaba | Cuándo |
|---|---|
| Al organizar, el PDF nuevo podía llevar páginas de otro archivo | Después de intentar insertar uno restringido |
| Deshacer el movimiento de una imagen no la devolvía: así se guardaba | Editar › Imágenes, mover y Ctrl+Z |
| Al comprimir, una imagen con transparencia suave podía quedar opaca | Si traía su propia máscara |
| Una imagen transparente quedaba opaca | Al eliminar otra con la misma transparencia y mover la primera |

## Lectura: dos defectos más, también de antes

Aparecieron por dos pruebas que fallaron en las compilaciones de cierre. Las dos causas se midieron en Windows, con el código anterior y el corregido.

| Qué pasaba | Cuándo | Antes | Ahora |
|---|---|---|---|
| El número de «página actual» quedaba en una anterior a la que se veía. Lo usan girar, imprimir y exportar esa página | Al saltar a otra página en un equipo lento | 8 de 529 saltos, con demoras simuladas | 0 de 623 |
| La vista volvía al comienzo, y el número seguía igual | Al cambiar entre claro y oscuro, desde THOR o desde Windows | Siempre | Se queda en su lugar |

Buscar la página actual sigue costando centésimas de milisegundo por paso, y desplazarse tarda lo mismo. Se descartó una primera idea, corregir más veces la posición después de un salto: la falla seguía.

En la 1.3.6 publicada el código es el mismo en lo esencial, pero no se midió ahí.

## Conversión

| Punto | Resultado |
|---|---|
| 6.1 Aviso sin Word | Hecho. Con Word 2013 o posterior no aparece. Se puede silenciar y volver a activar en Preferencias. Si Word falla, THOR ofrece su conversor. **En las máquinas de GitHub no hay Office: con Word real, a mano** |
| 6.2 «O bj e t i vo s» | Corregido en documentos ficticios que repiten el problema. La causa: el PDF declara un tamaño de letra y lo escala aparte, y THOR medía los espacios con el tamaño sin escalar. **El documento de 46 páginas de Francisco no está aquí: falta probarlo** |
| 6.3 Páginas sin texto | Pasan a Word como imagen a 150 puntos por pulgada. Las que están en blanco, no. Tope de 200 MB de imágenes. En las páginas **con** texto, las imágenes todavía no pasan: 1.3.9 |
| 6.4 Calidad sin Office | En la [hoja de ruta](../hoja-de-ruta.md#conversiones-objetivo-de-la-139), para la 1.3.9 |

## Otros lectores

Se tomaron once PDF de distintos orígenes. En cada uno se pusieron dos notas, se cambió el color de una, se respondió y se resolvieron las dos juntas, y se guardó con el motor (en Linux).

| Origen | qpdf | MuPDF, pypdf y Poppler | Respuestas enlazadas |
|---|---|---|---|
| Estructura de Acrobat, comprimido, para la web, LibreOffice, PyMuPDF, pypdf, tabla dañada | Bien | Bien | Todas |
| Con contraseña: AES-256 y RC4 | Bien | Bien | Todas |
| Firmado, y certificado que admite comentarios | Bien | Bien | Todas. La firma sigue íntegra y válida |
| Certificado que no admite comentarios | El motor lo rechaza | — | — |

**Ícono en páginas giradas.** MuPDF, el motor de SumatraPDF, no lo dibujaba en páginas a 90, 180 o 270 grados. Ahora MuPDF y Poppler lo dibujan en los cuatro giros. Vale para las notas nuevas y para las
que cambien de color: las que ya estaban en un archivo no se corrigen solas.

**No se probó** en Edge, Adobe Acrobat Reader, Foxit, PDF-XChange ni SumatraPDF: no se pueden instalar aquí.

## Rendimiento frente a la 1.3.6

Las dos versiones, alternadas en la misma máquina de GitHub, nueve rondas cada una: mediana y, entre paréntesis, la peor ronda. Las dos últimas filas son un ciclo repetido 12 veces, en dos rondas.

| Medida | 1.3.6 | 1.3.7 |
|---|---|---|
| Abrir y ver un PDF de texto de 2.000 páginas | 562 (620) ms | 580 (621) ms |
| Abrir y ver uno mixto de 1.000 páginas | 501 (522) ms | 500 (849) ms |
| Abrir y ver uno de imágenes de 100 MB | 477 (493) ms | 499 (517) ms |
| Saltar a una página, 2.000 de texto: mediana y percentil 95 | 49 y 83 ms | 44 y 76 ms |
| Pausa más larga de la ventana al recorrerlo | 100 (131) ms | 98 (138) ms |
| Memoria máxima al recorrer 1.000 páginas mixtas | 206 (252) MB | 222 (252) MB |
| Memoria con 10 pestañas abiertas, y en reposo | 399 y 228 MB | 394 y 227 MB |
| Volver a una pestaña dormida, entre 10 | 219 (244) ms | 222 (265) ms |
| Volver a una pestaña dormida, entre 5 | 206 (223) ms | 239 (255) ms |
| Guardar una nota en 100 MB: tiempo y memoria extra | 866 ms, 117 MB | 861 ms, 115 MB |
| Ventana vacía | 55 MB | 57 MB |
| Tras cerrar el documento de 100 MB | 74 (78) MB | 75 (79) MB |
| En reposo tras abrir, editar, guardar y cerrar 12 veces | 75 MB | 74 MB |
| Documentos retenidos y archivos temporales al final | 1 y 0 | 1 y 0 |

**En resumen:** la 1.3.7 no es más rápida ni más liviana: queda igual, con unos 2 MB más de ventana y hasta 30 ms más en volver a algunas pestañas dormidas, porque ahora repone el lugar exacto. La memoria al
recorrer páginas mixtas salió entre 8 y 16 % más alta en dos mediciones; la peor ronda es parecida en ambas versiones. No hay fuga.

**Lo que la medición corrigió.** Las diferencias con la 1.3.6 mostraron dos defectos de la beta 3:

- Al cambiar de pestaña antes de que terminara un salto de página, se volvía a un lugar equivocado: unas tres de diez pestañas. Ahora se anota el destino del salto. Una prueba falla con el código anterior y pasa con
  el nuevo, y la medición repetida da cero en las nueve rondas.
- Contar los pendientes de las miniaturas le quitaba turno a las páginas. Ahora va al final.

**Búsqueda sin tildes.** El motor tarda 0,7 ms por página, frente a 0,6 ms de la búsqueda anterior (en Linux): unos 1,5 segundos en 2.000 páginas. La prueba en la ventana anota más de 20 segundos porque duerme entre una página y
otra para comprobar que la ventana responde.

**Sin conexión.** El motor aislado sigue sin acceso a la red, y ninguna función nueva la necesita. Lo comprueba la autoprueba de aislamiento.

## Limitaciones y riesgos

- El lugar de lectura depende de los recientes: con «No recordar», no se guarda.
- Si otro programa cambia un archivo sin cambiar su tamaño ni su fecha, THOR vuelve al lugar anotado, que podría no ser el mismo contenido.
- El color se cambia solo en notas que dibujó THOR o sin dibujo propio.
- En Word sin Office, las páginas con texto siguen sin imágenes, colores ni fuentes.
- Una página de solo imagen queda como imagen en Word: para editar su texto hay que aplicar OCR antes.
- Una imagen que sale en parte de la página puede achicarse o correrse de más al moverla. Se ve en el momento y Ctrl+Z lo deshace. Viene de antes; está corregido en la 1.3.8.

## Pruebas manuales de Francisco

Hechas. Se conserva la lista como referencia.

De la más a la menos importante. Con documentos de prueba o copias.

### Windows Sandbox

| # | Qué hacer | Qué debería ver |
|---|---|---|
| 1 | Abrir un PDF largo, bajar a la mitad de una página, cambiar el zoom, cerrar THOR y abrirlo otra vez | La misma línea y el mismo zoom |
| 2 | Escribir una nota, cerrar la pestaña eligiendo **no** guardar y pulsar Ctrl+Mayús+T | El documento vuelve en el mismo lugar, **sin** la nota |
| 3 | Convertir a Word un PDF con una página escaneada | El aviso «No se ha detectado Microsoft Word». Al continuar, esa página aparece como imagen |
| 4 | Marcar «No volver a mostrar este mensaje», convertir otra vez y activarlo en Preferencias | No aparece; después de activarlo, sí |
| 5 | Borrar la lista de recientes y abrir un PDF ya leído | Se abre desde el principio |

### Windows 11, equipo físico

| # | Qué hacer | Qué debería ver |
|---|---|---|
| 6 | Con el panel táctil y con la rueda, activar «Desplazamiento suave» y recorrer un PDF | Movimiento continuo, sin saltos ni parpadeos. Al soltar, se detiene |
| 7 | Seguir un enlace del índice y usar el botón lateral del mouse | Vuelve al punto exacto de antes |
| 7b | A mitad de un PDF largo, cambiar entre claro y oscuro en Preferencias y después en Windows | La misma línea y el mismo número de página |
| 8 | Arrastrar una pestaña con cambios sin guardar; en otro intento, pulsar Esc a mitad de camino | Una línea marca dónde caerá. Conserva el punto de cambios pendientes. Con Esc no se mueve |
| 9 | Escala de Windows en 125, 150 y 200 %: abrir notas en las cuatro esquinas | La tarjeta entera, con Responder, Aplicar y Cancelar a la vista |
| 10 | Con el Narrador, recorrer el panel de comentarios y la lista de resultados | Dice el nombre de cada botón, el estado y la cantidad |
| 11 | Elegir tres comentarios, resolverlos juntos y pulsar Ctrl+Z una vez | Los tres vuelven a pendientes |
| 12 | «Ocultar comentarios», imprimir a PDF y volver a mostrarlos | En pantalla no se ven; en lo impreso, sí |

### Con Office 2021

| # | Qué hacer | Qué debería ver |
|---|---|---|
| 13 | Convertir a Word y a Excel **el PDF de 46 páginas** que dio palabras partidas. Para usar el conversor propio, hacerlo en Windows Sandbox y abrir el resultado aquí | «Objetivos», no «O bj e t i vo s». Las páginas 1, 5, 12, 17, 26 y 45, como imagen |
| 14 | Convertir a Word en el equipo con Office | Sin el aviso de que falta Word |

### Otros lectores

Con un PDF guardado por THOR que tenga una nota azul con respuesta, una resuelta y una página girada con nota:

| # | Dónde | Qué debería ver |
|---|---|---|
| 15 | Edge | Las notas con su color y el texto. Las respuestas pueden verse como notas aparte |
| 16 | Adobe Acrobat Reader | Color, respuestas agrupadas, estado «Completado» |
| 17 | Foxit y PDF-XChange Editor | Lo mismo que en Adobe |
| 18 | SumatraPDF | El ícono de la nota, también en la página girada |
