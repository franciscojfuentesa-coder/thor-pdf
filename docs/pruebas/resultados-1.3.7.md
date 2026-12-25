# 1.3.7: resultados de las betas

Fecha: 2026-12-25. Versión `1.3.7-beta.3`, que reúne las tres betas. **Sin fusionar ni publicar: falta la revisión de Francisco.**

## Compilación

@@COMPILACION@@

## Los 17 puntos

«Verificado» quiere decir que una prueba automática lo comprueba en Windows, con la ventana y el motor de verdad. **Ninguno está validado a mano todavía.**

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

@@RENDIMIENTO@@

## Limitaciones y riesgos

- El lugar de lectura depende de los recientes: con «No recordar», no se guarda.
- Si otro programa cambia un archivo sin cambiar su tamaño ni su fecha, THOR vuelve al lugar anotado, que podría no ser el mismo contenido.
- El color se cambia solo en notas que dibujó THOR o sin dibujo propio.
- En Word sin Office, las páginas con texto siguen sin imágenes, colores ni fuentes.
- Una página de solo imagen queda como imagen en Word: para editar su texto hay que aplicar OCR antes.

## Pruebas manuales de Francisco

@@MANUAL@@
