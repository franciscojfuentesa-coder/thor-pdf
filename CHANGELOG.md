# Registro de cambios

Formato basado en [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/); versionado semántico.

## [1.3.9-beta.9] — 2026-12-26

Versión de prueba, sin publicar. Corrige lo que Francisco encontró al probar la beta.8 y cambia el orden de las pruebas automáticas.

### Corregido

- **Rectángulos azules que quedaban en la página** después de mover un cuadro de texto, una nota, un dibujo o un sello. No estaban en el PDF. Ahora ninguno puede quedar: ni al soltar, ni al cancelar, ni al deshacer, acercar, girar, cambiar de herramienta, página o
  pestaña, o cerrar.
- **Esc cancela lo que se está arrastrando** y deja todo como estaba, también los párrafos. Antes el párrafo seguía pegado al ratón.
- Si Windows quita el ratón a mitad de un arrastre, el cambio no se aplica a medias.

### Cambiado

- **Compilación en cuatro fases:** primero las pruebas con más probabilidad de fallar, y después la suite completa, siempre entera. Los paquetes solo se pueden descargar si todo terminó bien. [Detalle](docs/integracion-continua.md).
- La autoprueba de aislamiento se hace también con el motor que va dentro del paquete.
- El paquete para la Store lleva el número interno `1.3.9.0`.

## [1.3.9-beta.8] — 2026-12-26

Versión de prueba, sin publicar. Corrige las dos fallas que Francisco encontró en la beta.7, instalada por el canal privado de la Store.

### Añadido

- **«Mostrar ventana de Word»** (o de Excel, o de PowerPoint), junto al avance, cuando ese programa espera una respuesta. La muestra aunque esté detrás, minimizada o fuera de la pantalla.

### Corregido

- **La ventana de Word detrás de THOR:** solo se buscaban los tipos de ventana conocidos de Office. Ahora cuenta cualquiera que quede esperando, y también si la muestra otro proceso del mismo programa.
- **Ctrl+Z y Ctrl+Y después de «Guardar cambios»:** en una página que tarda en dibujarse, pulsar Ctrl+Z otra vez antes de ver el resultado borraba lo que Ctrl+Y debía devolver. Ahora se atienden de a uno, en orden, y THOR
  avisa que los recibió. Vale para todo lo que se deshace.
- Una ventana principal cerrada deja de revisar la memoria y de atender avisos. No se notaba al usar THOR; frenaba sus pruebas automáticas.

### Cambiado

- El paquete para la Store lleva el número interno `1.3.8.0`.

## [1.3.9-beta.7] — 2026-12-26

Versión de prueba, sin publicar. Corrige lo que Francisco observó al probar la beta.6.

### Corregido

- **Office con contraseña a PDF:** en vez de un error técnico, un aviso dice que el archivo tiene contraseña, qué hacer y que el original no cambió. El detalle técnico solo se puede copiar. En los formatos actuales se sabe
  antes de abrir Office; antes, PowerPoint podía quedarse preguntando.
- **La pregunta de Word** podía volver a quedar debajo de THOR, y no pasaba adelante si Windows ya tenía un Word abierto de antes.
- **Ctrl+Z y Ctrl+Y con cuadros de texto guardados:** si el teclado había quedado en el número de página o en la búsqueda, los recibía esa casilla y no el documento. Y al editar el cuadro, un Ctrl+Z de más lo dejaba vacío.

### Cambiado

- El detalle técnico de un error dice la versión completa, con el número de beta.
- **Paquete para la Store:** lleva un número interno propio (`1.3.7.0` para esta beta), para probar por el canal privado sin gastar el de la versión definitiva. El programa es el mismo.

## [1.3.9-beta.6] — 2026-12-25

Versión de prueba, sin publicar. Corrige lo observado por Francisco en las 53 pruebas manuales de la 1.3.8-beta.3.

### Añadido

- **Avance de los trabajos**, abajo a la izquierda: qué se está haciendo, página, porcentaje, tiempo y cancelar. Es el mismo para conversiones, OCR, compresión, traducción, imágenes, dividir, combinar y guardar documentos
  pesados. Si el otro programa no informa cuánto lleva, la barra solo se mueve: nunca un porcentaje inventado.
- **Imprimir por páginas:** todas, la actual, las que se escriban (`1-5,8,11`), solo las que tienen comentarios, pares o impares, con vista previa. Y un resumen de los comentarios con su texto, al final.
- **Tamaño no alcanzado:** al comprimir hasta un tamaño, un aviso aparte compara lo pedido, lo original y lo logrado, y hay que elegir entre guardar, ajustar o cancelar.
- **Cancelar al último momento:** al comprimir, convertir o crear un PDF desde imágenes, se respeta aunque el resultado ya esté listo. Antes se ofrecía igual.

### Cambiado

- **Comprimir, rehecho.** Achica también las fotos repetidas y las que tienen transparencia. Más reducción nunca da un archivo más pesado, y el modo por tamaño busca entre muchas más calidades. Si una foto cambia demasiado, se
  devuelve esa foto y no la página entera.
- **Office:** si Word, Excel o PowerPoint preguntan algo, su ventana pasa adelante y THOR lo avisa. El tiempo máximo ya no corre mientras se espera una respuesta.
- Imprimir respeta «no imprimir» de un PDF protegido, y «solo en baja calidad».

### Corregido

- Los campos de número angostos tapaban lo escrito con la «×» de borrar: barra de página, recorte, imágenes, compresión y otros.
- Una palabra escrita hacia abajo, letra por letra, se metía entre los párrafos al convertir, o formaba una tabla falsa. Ahora va aparte, en su lugar.

## [1.3.9-beta.5] — 2026-12-25

Versión de prueba, sin publicar. Cierra la 1.3.9: sin funciones nuevas.

### Cambiado

- Si el autor de un PDF protegido no permite copiar su contenido, THOR ya no lo convierte a Word, Excel, PowerPoint, texto ni imágenes, y explica por qué.
  Con la contraseña de permisos se puede, abriéndolo con ella o quitando antes la protección.

### Comprobado

- Ninguna conversión recupera lo que se corrigió, eliminó, ocultó o limpió en el PDF.
- Convertir un documento largo con fotos devuelve la memoria al terminar.
- Conversiones medidas otra vez con 21 documentos ficticios; rendimiento comparado con la 1.3.6 y la 1.3.8.

### Corregido

- Al arrastrar la barra de desplazamiento en documentos largos, las pausas más largas casi se habían duplicado desde la 1.3.7. Vuelven a ser parecidas
  a las de la 1.3.6, sin perder la exactitud del número de página.
- En inglés, con el equipo muy ocupado, un mensaje del motor podía quedar en español: buscar su traducción toma ahora mucho menos trabajo.
- Al editar un párrafo o agregar texto con la fuente de reemplazo (Arial, Times o Courier), los espacios y guiones quedaban con otro código. Se veían
  bien, pero un RUT o un correo con guion no se encontraba al buscarlo, y al copiarlo salía distinto. Pasaba desde antes de la 1.3.6.
- En «Imágenes a PDF», la lista de tamaños cortaba su texto (beta.3).
- En el resultado del OCR, la diferencia en KB no coincidía con los tamaños mostrados (beta.4).

## [1.3.9-beta.4] — 2026-12-25

Versión de prueba, sin publicar.

### Añadido

- **OCR por páginas:** todo el documento, la actual o las que se escriban (`1,3,8-10`).
- **OCR con avance real:** página en curso, cuánto falta y cancelar de inmediato.
- **Resultado antes de agregar:** palabras, páginas omitidas, dudosas y con problemas, y tamaño del PDF antes y después. Se puede descartar.
- **Traducción:** avisa si una cifra, un correo o una dirección no quedó igual que en el original.

### Cambiado

- **OCR: qué páginas se omiten.** Un escaneo con encabezado o número de página digital ya no se da por hecho, y uno ya reconocido no se reconoce otra vez.
- **Traducción por párrafos.** Antes cada renglón se traducía suelto, con las frases cortadas. La página conserva párrafos, columnas y tablas.

### Corregido

- Repetir el OCR sobre una página ya reconocida dejaba su texto dos veces. Ahora lo reemplaza.
- El OCR repetía el texto digital que tuviera la página, y podía incluir el de los comentarios y los campos.
- Una página dañada detenía el OCR de todo el documento.
- La traducción cortaba sin avisar los textos de más de 30.000 letras.

## [1.3.9-beta.3] — 2026-12-25

Versión de prueba, sin publicar.

### Añadido

- **Convertir a Excel, rehecho.** Encuentra las tablas, también sin líneas, y conserva filas, columnas, celdas unidas, anchos, bordes y colores. Montos, porcentajes, fechas y horas quedan como
  tales; códigos, RUT y lo dudoso, como texto. Cuatro modalidades: una hoja por página, solo las tablas, tablas unidas entre páginas y conservar diseño.
- **Texto plano en orden de lectura,** con columnas, tablas, encabezados y pies.
- **Exportar imágenes:** calidad del JPEG, 600 ppp u otra resolución, tamaño en píxeles antes de exportar, avance y Cancelar.
- **Imágenes a PDF:** vista de cómo quedará, giro de cada imagen, orientación de la hoja, oficio y margen en milímetros.
- **Office a PDF:** se puede cancelar. Si Office falla y LibreOffice está instalado, se ofrece intentarlo con él.

### Seguridad

- El texto tapado o invisible ya no pasa a Excel, a las notas de PowerPoint ni al archivo de texto.

### Corregido

- Convertir una presentación con PowerPoint abierto podía cerrar la que estaba en uso.
- Si Office no respondía, su proceso podía quedar abierto sin que se viera.
- Un documento de Office con contraseña dejaba la conversión esperando hasta cuatro minutos.
- Exportar páginas muy largas a mucha resolución fallaba; una imagen reducida decía una resolución que no tenía.

## [1.3.9-beta.2] — 2026-12-25

Versión de prueba, sin publicar.

### Añadido

- **Convertir a Word, rehecho.** Reconstruye párrafos, títulos, listas, tablas con y sin líneas, columnas, encabezados y pies, numeración, vínculos, imágenes y el tamaño de cada página.
- **Tres modalidades:** editable, equilibrada y conservar diseño.
- **Informe al terminar:** qué se convirtió y qué conviene revisar.
- **Avance por página y Cancelar**, sin dejar archivos a medias.
- **Con qué convertir**, en Preferencias: automático, THOR PDF o Microsoft Word.

### Seguridad

- El texto tapado, recortado, en capas apagadas o del color del fondo ya no pasa al documento de Word. Antes sí pasaba. Las imágenes tampoco recuperan lo tapado o recortado.
- Solo se conservan vínculos a páginas web y correos.

### Corregido

- En el cuadro de texto, las listas de tamaño y color cortaban su contenido (beta.1).

## [1.3.9-beta.1] — 2026-12-25

Versión de prueba, sin publicar. Incluye todo lo de la 1.3.7 y la 1.3.8.

### Añadido

- **Editar un cuadro de texto ya puesto:** doble clic, también después de guardar, cerrar y volver a abrir. Conserva el lugar, el autor, el tamaño y el color. Con la herramienta Texto, un clic
  sobre un cuadro lo edita en vez de poner otro encima.
- **Símbolos en los cuadros de texto** (Ω, ≤, →…), dibujados con una fuente de Windows.
- **Aviso antes de cambiar una fuente:** si a la del párrafo le faltan letras, THOR dice cuáles y muestra el reemplazo. Se puede cambiar solo esas letras o todo el párrafo.
- **Rehacer (Ctrl+Y o Ctrl+Mayús+Z)** también para textos e imágenes. Antes, solo para comentarios.

### Corregido

- Al alternar textos y comentarios, el segundo Ctrl+Z podía deshacer algo que no era lo último.
- Cada edición de un párrafo lo corría una fracción de punto a la derecha y podía cambiar apenas el tamaño de la letra. Venía de versiones anteriores.
- Agrandar un cuadro de texto estiraba las letras. Ahora se acomoda el texto.
- El dibujo anterior de un cuadro cambiado ya no queda oculto dentro del archivo guardado.
- El panel perdía el color de los cuadros con mucho texto.

## [1.3.8-beta.3] — 2026-12-25

Versión de prueba, sin publicar. Resultados de las tres betas: [docs/pruebas/resultados-1.3.8.md](docs/pruebas/resultados-1.3.8.md).

### Añadido

- **Comprimir hasta un tamaño:** por ejemplo, que pese menos de 5 MB. Prueba hasta tres calidades y mide cada archivo. Si no cabe, dice cuánto pesa exactamente lo que logró.
- **Compresión personalizada:** resolución y calidad a mano, con una estimación del tamaño.
- **Comparar antes de guardar** una página comprimida con la original, a la misma escala.
- **Guardar una copia más liviana**, en la flecha de Guardar. Guardar nunca comprime por su cuenta.

### Corregido

- **Dividir por tamaño** se detenía con un error si el mejor intento no era el último (beta.1).

## [1.3.8-beta.2] — 2026-12-25

Versión de prueba, sin publicar.

### Añadido

- **Imágenes:** ancho y alto en milímetros con bloqueo de proporciones, ajuste fino con las flechas, giro, transparencia, recorte, y alineación con otras imágenes, los párrafos y el centro de
  la página.
- **Copiar imágenes** a otra página o a otro documento.
- **Imprimir con o sin comentarios**, con vista previa, si el documento tiene.

### Corregido

- Mover una imagen que sale en parte de la página la achicaba o la corría de más. Venía de versiones anteriores.
- Después de cada cambio la imagen sigue elegida.

## [1.3.8-beta.1] — 2026-12-25

Versión de prueba, sin publicar. Incluye todo lo de la 1.3.7. Resultados: [docs/pruebas/resultados-1.3.8.md](docs/pruebas/resultados-1.3.8.md).

### Añadido

- **Organizar con miniaturas:** páginas en blanco y duplicadas, recortar, cambiar el tamaño del papel, copiar páginas entre documentos, elegir pares o impares, y deshacer y rehacer cada paso.
- **Dividir por tamaño o según el índice.** Cada archivo se mide de verdad, y se avisa si una página sola ya supera el máximo.
- **Intercalar** dos documentos, con el segundo al revés si hace falta.
- **Pares e impares** dentro de un intervalo al extraer, eliminar y girar.

## [1.3.7-beta.3] — 2026-12-25

Versión de prueba, sin publicar. Resultados de las tres betas: [docs/pruebas/resultados-1.3.7.md](docs/pruebas/resultados-1.3.7.md).

### Añadido

- **Comentarios:** ordenar por página, fecha o autor; elegir varios para resolverlos o reabrirlos juntos, con un solo Ctrl+Z; pendientes por página en las miniaturas. El borrador de una
  respuesta se conserva al cambiar de filtro.
- **Ocultar comentarios** en pantalla, sin quitarlos del PDF.
- **Páginas sin texto en Word:** pasan como imagen en vez de quedar vacías.
- **Aviso al convertir sin Microsoft Word**, que se puede silenciar y volver a activar en Preferencias. Si Word está pero falla, THOR ofrece su propio conversor.

### Corregido

- **Páginas de otro archivo al organizar:** insertar un PDF, intentarlo con uno restringido y luego insertar un tercero podía guardar páginas del archivo equivocado. Venía de versiones
  anteriores.
- **Deshacer el movimiento de una imagen:** volvía su recuadro, pero la imagen seguía movida y así se guardaba. Venía de versiones anteriores.
- **Imágenes transparentes:** al eliminar una, otra con la misma transparencia podía quedar opaca al moverla. Venía de versiones anteriores.
- **Comprimir:** una imagen con transparencia suave podía quedar opaca sin aviso. Venía de versiones anteriores.
- **Word y Excel con palabras partidas** («O bj e t i vo s»): pasaba cuando el PDF declara un tamaño de letra y lo escala aparte.
- **Ícono de las notas en páginas giradas:** algunos lectores no lo dibujaban. Vale para las notas nuevas o a las que se les cambie el color.
- **Página actual:** en un equipo lento, al saltar a otra página el número podía quedar en una anterior a la que se veía, y ese número es el que usan girar, imprimir o exportar «la página actual».
  Venía de versiones anteriores.
- **Cambiar entre claro y oscuro** devolvía la vista al comienzo del documento, aunque el número de página seguía igual. Venía de versiones anteriores.
- La barra de página se salía del borde al aparecer «Atrás» y «Adelante», y el texto de algunos botones quedaba corrido.

## [1.3.7-beta.2] — 2026-12-25

Versión de prueba, sin publicar.

### Añadido

- **Pestañas:** se arrastran para cambiar su orden, y Ctrl+Mayús+T vuelve a abrir la última cerrada.
- **Color de las notas** desde su tarjeta, y **rehacer** comentarios (Ctrl+Y).
- **Tamaño de los comentarios** en pantalla: normal, grande o muy grande.

### Cambiado

- Las fechas de los comentarios siguen la configuración regional de Windows. Al dejar el mouse encima se ve también la del documento, si es de otra zona horaria.
- Las tarjetas no se salen de la ventana ni dejan sus botones fuera de la vista.

## [1.3.7-beta.1] — 2026-12-25

Versión de prueba, sin publicar.

### Añadido

- **THOR recuerda por dónde iba** en cada PDF: página, altura, zoom y modo de vista. Se guarda con los recientes y se borra con ellos.
- **Buscar sin tildes:** «pagina» encuentra «página», y la ñ sigue siendo distinta de la n. «Distinguir tildes» busca lo exacto.
- **Lista de resultados** con un fragmento de cada uno, su página y la cantidad. La búsqueda se puede detener.
- **Atrás y adelante** (Alt+← y Alt+→, o los botones laterales del mouse) después de un enlace, el índice, un resultado o un salto de página.
- **Desplazamiento suave**, opcional.

## [1.3.6] — 2026-12-25

Resumen de la versión. Es la beta.3.1 aprobada por Francisco, con qpdf actualizado; el detalle de cada beta está más abajo. Resultados:
[docs/pruebas/resultados-1.3.6.md](docs/pruebas/resultados-1.3.6.md).

- **Privacidad:** «Limpiar datos ocultos» no quitaba algunos adjuntos (como los de una factura electrónica) ni los metadatos de imágenes y páginas, e informaba que no quedaban. **La 1.3.5
  tiene este defecto:** conviene volver a limpiar las copias hechas con ella.
- **Informe de limpieza y de ocultación:** dice si la verificación fue completa, parcial o fallida, y separa lo quitado, lo conservado y lo que no se revisó.
- **Guardado seguro:** el archivo se comprueba entero antes de reemplazar al anterior. THOR avisa si otro programa lo cambió, si se eliminó o si falta espacio.
- **Seguridad:** qpdf 12.4.4, que corrige fallos que un PDF preparado podía provocar.
- **Navegación:** la página que se mira se dibuja primero; saltar en documentos con imágenes demora cerca de la mitad.
- **Menos memoria y archivos más livianos al guardar:** ya no se repiten las imágenes que solo se miraron.
- **Avisos precisos** de lo que se perdería al organizar, dividir, combinar o comprimir.
- **Accesibilidad:** nombres para el lector de pantalla y ventanas que caben en pantallas pequeñas.

## [1.3.6-beta.3.1] — 2026-12-24

Corrección de la beta.3, sin publicar. Detalle: [docs/pruebas/avisos-1.3.6-beta3.md](docs/pruebas/avisos-1.3.6-beta3.md).

### Corregido

- **El informe de limpieza y el de ocultación** distinguen verificación completa, parcial y fallida. Si algo quedó sin revisar o quedaron restos, ya no aparece ninguna nota
  favorable, el título pide revisar la copia y la barra de estado no la llama «limpia».
- **«Limpiar datos ocultos»** dejaba el archivo de un clip adjunto si se conservaban los comentarios, y scripts en el índice o detrás de un enlace.
- La revisión de la copia mira también dentro de cada objeto, y comprueba la información del documento y los datos privados de aplicaciones.

## [1.3.6-beta.3] — 2026-12-24

Versión de prueba, sin publicar. Detalle, mediciones y limitaciones: [docs/pruebas/avisos-1.3.6-beta3.md](docs/pruebas/avisos-1.3.6-beta3.md).

### Añadido

- **Al organizar, extraer, dividir, combinar o comprimir,** el aviso dice lo que esas páginas perderían de verdad: archivos adjuntos, capas ocultas (que quedarían a la
  vista), enlaces internos e índice de los archivos agregados. Si no se pierde nada, no pregunta.
- **Quitar la contraseña de un PDF firmado** avisa que la firma dejará de ser válida.
- **El informe de limpieza y de ocultación** viene por partes: lo que hay que revisar, lo que se quitó, lo que se conservó, lo comprobado y lo que no se revisó.
- **Ocultar información** avisa si la copia conserva adjuntos, capas ocultas o metadatos de imágenes, donde el dato podría repetirse.

### Cambiado

- «Medir rendimiento» no cuenta como demora el rato en que nadie miró una pestaña ni lo que toma escribir la contraseña: los muestra aparte. Si el análisis demora
  más de un segundo, dice cuánto calculó el motor y cuánto esperó.

### Corregido

- **«Limpiar datos ocultos» podía dejar adjuntos** guardados fuera del lugar habitual (como los de una factura electrónica) y metadatos dentro de las imágenes, y aun así
  informar que no quedaban.
- En pantallas donde la ventana no cabe (Full HD al 125 % o más), THOR podía abrirse con la barra de título fuera del borde.
- El lector de pantalla no decía el nombre de las tarjetas de inicio, «Formas», «Sello», los niveles de compresión, varios campos de «Procesar varios archivos» ni los informes.
- «Procesar varios archivos» no cabía en pantallas pequeñas, y se cortaba un texto en «Comprimir».
- El README decía que exportar a Word necesitaba Office.

## [1.3.6-beta.2] — 2026-12-24

Versión de prueba, sin publicar. Detalle y mediciones: [docs/pruebas/rendimiento-1.3.6-beta2.md](docs/pruebas/rendimiento-1.3.6-beta2.md).

### Cambiado

- Guardar ya no vuelve a agregar al archivo las imágenes y demás objetos que solo se leyeron: con veinte páginas de fotos vistas, una nota sumaba
  14,5 MB y ahora 18 KB. El original sigue intacto y se comprueba igual que antes.
- Al recorrer el documento o cambiar el zoom se dibuja primero la página que se está mirando.
- «Medir rendimiento» muestra el motor de cada documento, con su número de proceso, su estado, su memoria y su CPU, y separa lo que demora el disco de lo
  que demora la ventana.

### Corregido

- Al guardar con el nombre de un original que ya no está, salían dos avisos seguidos; ahora solo el que corresponde.
- Si el disco o el antivirus demoraban en entregar un archivo, la ventana quedaba congelada mientras tanto.

## [1.3.6-beta.1] — 2026-12-24

Versión de prueba, sin publicar. Detalle y mediciones: [docs/pruebas/integridad-1.3.6-beta1.md](docs/pruebas/integridad-1.3.6-beta1.md).

### Añadido

- **Cambios hechos por otro programa:** si el archivo cambió desde que se abrió, THOR no lo reemplaza y ofrece guardar con otro nombre.
- **Comprobación antes de reemplazar:** el archivo escrito se vuelve a leer del disco y se compara con lo esperado. Si algo falla, el original no se toca.
- **Huella del archivo completo (SHA-256):** la comprobación cubre todas las páginas y también los documentos con contraseña.
- **Si no se puede guardar** (disco lleno, unidad desconectada, archivo en uso o de solo lectura), el aviso dice por qué, cuánto espacio falta, y tiene
  botones que dicen lo que hacen: «Reintentar», «Guardar como…» y «Cancelar».
- **Si el original se eliminó, se movió o cambió de nombre,** THOR pregunta antes de volver a crearlo.
- **Guardar copia para revisión:** lo que no pasa la comprobación solo se guarda aparte, sin reemplazar nada y con los cambios pendientes.

### Cambiado

- Guardar documentos grandes con imágenes usa entre 27 y 34 % menos de memoria: la ventana ya no los tiene enteros, y el motor evita una copia.

### Corregido

- Un archivo sustituido por otro programa se sobrescribía sin aviso.
- Tampoco se sobrescribe si aparece o cambia mientras se guarda o mientras THOR espera a que se desocupe.
- Un archivo de solo lectura podía reemplazarse.
- Lo que se cambiaba mientras se guardaba quedaba marcado como guardado.
- El aviso al pasar de 512 MB hablaba de la copia de deshacer.

## [1.3.5] — 2026-12-24

Resumen de la versión. Se probó con el número 1.3.1; el detalle de cada beta está más abajo:

- **Comentarios:** abrir, cambiar, responder, resolver, aceptar, rechazar, cancelar y reabrir, con historial. Panel con búsqueda, filtros y
  contadores. Todo queda en el PDF en el formato estándar.
- **Recuperación:** si el motor se detiene, «Reabrir documento» repite los cambios sin guardar. THOR también avisa al apagar Windows.
- **Lectura:** manejo con el teclado, panel lateral que se contrae, barra de página que se oculta sola, mejor pantalla completa y pestañas.
- **Guardar una copia** conserva contraseña, permisos, firma y formulario. THOR avisa antes de cualquier operación que los pierda o que invalide
  una firma.
- **Archivos correctos:** los PDF modernos guardados con THOR ya no quedan con la tabla interna mal escrita, y los que tienen imágenes ya no
  duplican su tamaño.
- **Seguridad:** Tesseract 5.5.6.

## [1.3.1-beta.5] — 2026-12-24

### Añadido

- **Responder comentarios** desde la tarjeta o el panel. Las respuestas quedan agrupadas, con autor y fecha, y se pueden cambiar, eliminar y
  contraer.
- **Resolver y reabrir**, con el historial de quién y cuándo. El comentario conserva su color y lleva una marca verde, solo en pantalla.
- **Aceptar, rechazar o cancelar** un comentario, desde la flecha junto a Resolver o con clic derecho en el panel. Los dos últimos llevan una
  marca gris.
- **Panel Comentarios:** contadores de todos, pendientes y resueltos; ocultar los resueltos; saltar al pendiente anterior o siguiente. Lo
  elegido se marca a la vez en el panel y en la página. Un comentario reabierto o aceptado cuenta como pendiente.
- **Tarjeta:** se puede ampliar, deja siempre a la vista sus acciones y ya no tapa la barra de página.
- El nombre de Preferencias va también en respuestas, resaltados, dibujos, textos, sellos y firmas manuscritas. Los autores originales no
  cambian, tampoco al borrar parte de un resaltado.
- Antes de eliminar un comentario con respuestas, THOR dice cuántas son.

### Corregido

- **Procesar varios archivos** avisa qué se pierde al combinar documentos con contraseña, firma o formulario. Girar ya no pierde nada.
- Las respuestas de otros lectores ya no se dibujan encima de su comentario.
- Con el panel Comentarios cerrado, la lista ya no queda en memoria ni se relee en cada cambio.

## [1.3.1-beta.4] — 2026-12-23

### Añadido

- **Notas que se abren:** un clic muestra la nota completa en una tarjeta para leerla, cambiarla o eliminarla; arrastrar la mueve, y al
  pasar el cursor se ve una vista previa. También desde el panel Comentarios, incluidos los textos de resaltados y dibujos.
- Al cambiar una nota se conservan autor, color, lugar, fecha de creación y lo que haya puesto otro lector. Si tenía negritas o
  colores, THOR lo avisa antes.
- **Eliminar un comentario se deshace con Ctrl+Z** y lo devuelve idéntico, con sus respuestas.
- **Panel Comentarios:** búsqueda por texto y autor (sin distinguir mayúsculas ni tildes) y filtro por pendientes y resueltos. Muestra
  autor, fecha, estados y respuestas puestos con otros lectores.
- Nombre opcional para las notas nuevas, en Preferencias. Vacío al principio.
- Las notas aceptan hasta 100.000 caracteres (antes 10.000, y el panel cortaba a 160).

### Corregido

- **Guardar una copia** quitaba la contraseña, los permisos, la firma y el formulario rellenable. Ahora conserva todo; sin cambios
  pendientes, la copia es idéntica al original.
- **Firma digital:** si para guardar hay que reescribir lo firmado, o si el autor certificó el documento y no permite ese cambio, THOR
  pregunta antes. En la rc.1 podía romperse sin aviso.
- **PDF modernos (1.5 o posterior):** al guardar, la tabla interna quedaba mal escrita. Edge y Chrome los abrían, pero otros programas
  los daban por dañados. Los guardados con versiones anteriores se corrigen al guardarlos otra vez.
- Extraer, eliminar, ordenar, dividir o combinar páginas avisa qué no conservará el documento nuevo.
- Todas las formas de guardar, exportar y proteger terminan antes lo que se esté escribiendo: párrafo, nota o campo.
- El color de los comentarios se perdía en el panel después de mostrar la página, y las notas se veían siempre amarillas.
- Los comentarios que su autor bloqueó ya no se pueden mover ni eliminar.
- Un campo de firma vacío ya no cuenta como documento firmado.

## [1.3.1-rc.1] — 2026-12-23

### Seguridad

- **Tesseract 5.5.6** (antes 5.5.3): cierra los tres avisos pendientes y corrige fallos de memoria con imágenes preparadas.

### Añadido

- Aviso cuando un documento acumula más cambios sin guardar de los que THOR puede conservar para recuperarlos, con el botón Guardar.
- Límite de 256 MB para los cambios sin guardar de todos los documentos juntos, además de los 64 MB de cada uno.

### Corregido

- **El archivo guardado pesaba el doble** después de editar texto o aplicar OCR en un PDF con imágenes, y uno de
  288 MB no se podía guardar: el motor volvía a escribir todas las imágenes. Con firma digital se sigue conservando el original intacto.
- **OCR de documentos grandes:** quedaban sin protección al terminar. Ahora solo se conserva en memoria lo que cambió.
- Las ediciones de texto llenaban el límite antes de tiempo: la fuente que comparten se contaba en cada una.
- **Formularios:** se perdía el valor que se estaba escribiendo cuando el motor se detenía.
- Un campo con largo máximo que recortaba el texto no se contaba como cambio sin guardar.

## [1.3.1-beta.3] — 2026-12-23

### Añadido

- **Recuperación tras una caída del motor:** «Reabrir documento» sigue en la misma pestaña y repite los cambios sin guardar
  (comentarios, texto, imágenes, giros, formularios, OCR). El párrafo a medio escribir queda en su cuadro y también se puede copiar. Todo
  se conserva solo en memoria, hasta 64 MB por documento; si no se pudo recuperar algo, THOR lo dice.
- **Apagar o reiniciar Windows** con cambios sin guardar: THOR pide esperar y Windows muestra el motivo. Antes se cerraba igual.
- **Guardar** con una flecha para Guardar como y Guardar una copia.
- **Menú «Más»:** las herramientas ocupan siempre una fila y las que no caben pasan a ese menú.
- **Ayuda en las herramientas apagadas:** dice qué falta para usarlas. Todas tienen descripción y la herramienta en uso queda marcada.

### Cambiado

- En Inicio, sin un documento, solo quedan activas las herramientas que funcionan sin él.
- Proteger separa lo **definitivo** (aplicar ocultación y limpiar datos ocultos). Convertir separa exportar de crear un PDF. Algunos
  nombres son más cortos.
- Los nombres de pestañas que empiezan igual conservan la parte que los distingue.
- Los tiempos de apertura y de la primera página están en Herramientas › Medir rendimiento, no en la barra de estado.

### Corregido

- «1 páginas» ahora es «1 página».

## [1.3.1-beta.2.1] — 2026-12-23

### Corregido

- **Un párrafo a medio escribir ya no se pierde al salir de él.** Al cambiar de pestaña, volver a Inicio, abrir otro PDF, cerrar las
  otras pestañas o cerrar THOR (con la X o Alt+F4) se descartaba sin preguntar. Ahora THOR pregunta si aplicarlo: «Cancelar» deja el
  texto y el cursor como estaban, y si el motor no puede aplicarlo, el texto tampoco se pierde.
- Guardar y reconocer texto (OCR) también preguntan por ese párrafo, y «Terminar edición» permite cancelar.
- Ctrl+Z fuera del cuadro ya no descarta el párrafo que se está escribiendo.

## [1.3.1-beta.2] — 2026-12-23

### Añadido

- **Barra de página:** se centra sobre las páginas (sin contar el panel lateral), se oculta tras 3 segundos sin usarla y vuelve al
  acercar el mouse a la parte de abajo o al llegar a ella con el teclado. Se puede fijar: queda debajo del documento, sin taparlo, y
  se recuerda. Mostrarla u ocultarla no mueve el documento.
- **Panel lateral:** la miniatura de la página actual queda marcada con el color de acento y la lista la sigue al cambiar de página,
  sin quitarle el lugar a quien la recorre a mano. El ancho se cambia arrastrando el borde (o con ← → al llegar con Tab); doble
  clic lo restablece.
- **Pestañas:** se reparten el espacio y muestran el nombre completo cuando cabe; los cambios sin guardar se ven como un punto antes
  del nombre; se cierran con el botón central del mouse. Con el botón derecho: cerrar, cerrar las otras, cerrar todas, copiar la ruta
  y abrir la ubicación. Siempre se pregunta por los cambios sin guardar y «Cancelar» detiene el cierre.
- **Inicio:** las acciones rápidas van antes de los recientes; buscador de recientes por nombre y carpeta (no distingue tildes y lo que
  se escribe no se guarda); dos columnas en pantallas grandes.
- **Barra de estado:** página, total, zoom y modo de vista, siempre a la vista.
- **Ctrl+G** para ir a una página y ventana de **atajos de teclado** (Ctrl+F1 o Herramientas).
- Con el alto contraste de Windows, THOR usa los colores elegidos en Windows.

### Corregido

- El mensaje de Inicio seguía en la barra de estado al volver a un documento abierto, y el de un documento cerrado, en Inicio.
- Cerrar una pestaña con un párrafo a medio editar lo descartaba sin preguntar.
- Los avisos de cierre hablaban solo de «comentarios»: ahora dicen «cambios sin guardar».

## [1.3.1-beta.1] — 2026-12-23

### Añadido

- **Leer con el teclado**, sin tener que hacer clic antes en la página: ↑ ↓ desplazan; ← → cambian de página (si la página
  ampliada no cabe a lo ancho, primero la recorren); RePág, AvPág, Espacio y Mayús+Espacio avanzan o retroceden una pantalla;
  Inicio y Fin van a la primera y a la última página; Ctrl+Tab y Ctrl+Mayús+Tab cambian de pestaña. Al escribir y en listas y
  menús, esas teclas siguen haciendo lo de siempre.
- **Panel lateral:** botón para contraerlo en su esquina superior derecha. Contraído quedan sus íconos: al pulsar uno se
  despliega en esa sección. El estado vale para todas las pestañas y se recuerda al volver a abrir THOR.
- **Pantalla completa:** aviso breve al entrar, salida con Esc y botón para salir al acercar el mouse al borde superior, que se
  oculta solo.

### Corregido

- En pantalla completa, la franja superior seguía actuando como barra de título: un doble clic allí cambiaba el tamaño de la ventana.
- Después de pulsar un botón de la barra, elegir la vista o ir a un número de página, las flechas se quedaban en ese control.

## [1.3.0] — 2026-12-22

Resumen de la versión (el detalle de cada beta está más abajo):

- **Preferencias** (Ctrl+,): idioma, tema, color de acento, modo de lectura y archivos recientes, con restablecer.
- **Interfaz en inglés** completa, con cambio de idioma sin reiniciar; manual, política de privacidad y ficha de la Store en
  inglés. El paquete de la Store declara español e inglés.
- **Modos de lectura:** original, sepia, oscuro y gris suave. Solo cambian lo que se ve en pantalla.
- **Menos memoria** con varios PDF abiertos: caché común, pestañas en reposo y motores que se renuevan solos.
- **Correcciones** en Preferencias, en correr lo de abajo al editar y en la recuperación de pestañas en reposo.

## [1.3.0-beta.10] — 2026-12-22

### Corregido

- **Correr lo de abajo:** en páginas con un adorno o logotipo en el pie que sobresale unos puntos del límite del pie de página,
  THOR creía que nada cabía y no corría el texto, aunque hubiera espacio. Ahora el adorno se queda en su lugar y lo demás se
  corre. Vale para editar, mover y agregar texto, y para mover, agregar y cambiar el tamaño de imágenes.
- Cuando de verdad no cabe, el aviso aparece también arriba, en la barra de Editar texto, y no solo en la barra de estado.

## [1.3.0-beta.9] — 2026-12-22

### Corregido

- **Preferencias:** cambiar el idioma, el tema, el modo de lectura o cuántos recientes se muestran aplicaba el cambio y
  después daba el error «Specified element is already the logical child of another element». La ventana se rearmaba entera
  tras cada cambio y volvía a usar la vista previa del color, que todavía pertenecía al contenido anterior. Restablecer
  valores predeterminados tenía el mismo problema. Ahora la ventana se arma una sola vez y cada control se actualiza en su
  sitio, sin reconstrucciones pendientes ni pérdida del foco.
- **Color de acento:** las casillas, los campos con foco y las listas conservaban el color anterior hasta cambiar de tema o
  reiniciar. Ahora cambian junto con el resto.
- Elegir lo que ya estaba elegido no vuelve a aplicar ni a guardar nada, y pasar de «Según Windows» al mismo idioma no
  recorre la ventana principal.
- Si otro programa (antivirus, indexador) tiene tomado un instante el archivo de preferencias, se reintenta guardar.

### Pruebas

- La ventana real de Preferencias, abierta con Ctrl+, sobre un documento con un cambio sin guardar: todas las opciones, varias
  vueltas con la misma ventana, 150 cambios seguidos sin esperar y restablecer. Cualquier excepción pendiente hace fallar la
  prueba; contra el código de la beta 8 reproduce el error.

Las optimizaciones de memoria de la beta 8 no cambian.

## [1.3.0-beta.8] — 2026-12-22

### Añadido

- **Modos de lectura:** original, sepia, oscuro y gris suave, aparte del tema de la aplicación (Inicio › Lectura o
  Preferencias). Solo cambian lo que se ve: el PDF, la impresión, lo que se exporta y lo que se guarda no cambian. En
  oscuro, las fotografías quedan intactas, los escaneos sí se oscurecen y las páginas que ya son oscuras no se tocan. Los
  píxeles se cambian en el mismo búfer del dibujo (sin copias): entre 3 y 4 ms más por página.
- **Idioma sin reiniciar:** cambia con los documentos abiertos y conserva página, zoom, cambios pendientes y deshacer.
- **Restablecer valores predeterminados** y **vista previa del color de acento** (al pasar el mouse, en claro y en oscuro).
- Los mensajes de error internos del motor que faltaban también están en inglés.
- **Prueba de memoria:** agrega el tiempo en reactivar una pestaña, los motores reiniciados y las pausas de la ventana.

### Memoria (comparado con la beta 7 en la compilación; detalle en docs/pruebas/memoria-1.3-beta8.md)

- **Búfer de página reutilizado en el motor:** es el cambio que más baja la memoria. Con 5 PDF ilustrados, el pico de los
  motores pasa de 369 a 224 MB; con 10 PDF de texto de 2.000 páginas, de 273 a 121 MB.
- **Umbral de reinicio según la RAM** (150, 200, 250 o 300 MB). Con un PDF ilustrado de 500 páginas en un equipo de 8 GB, el
  pico pasa de 311 a 202 MB, con un reinicio más (unos 130 ms) y el mismo tiempo por página.
- **Presupuesto global para todos los motores** (1/16 de la RAM, entre 256 MB y 1,5 GB; menos si a Windows le falta memoria):
  descansan primero las pestañas usadas hace más tiempo. Con 4 GB baja el pico de 454 a 273 MB; con 8 GB o más no cambió
  nada en las pruebas y queda como tope.
- El documento que se mira se reinicia como mucho cada 2 minutos y nunca mientras se imprime, edita, convierte o hay un
  cuadro de diálogo abierto. En la beta 7 podía reiniciarse en cada revisión de 15 segundos.
- Al cerrar varias pestañas seguidas se hace una sola recolección, y ya no se hace una bloqueante al abrir un PDF grande.

### Corregido

- Si una pestaña en reposo no podía reactivarse (archivo cambiado, disco retirado, fallo de Windows), podía quedar inservible
  o causar un error sin controlar. Ahora lo intenta de nuevo, lo explica en la propia pestaña y ofrece «Reabrir documento».
- Cerrar una pestaña mientras se reactivaba podía dejar un motor suelto.

## [1.3.0-beta.7] — 2026-12-22

### Añadido

- **Preferencias** (engranaje de la barra de título, Herramientas › Preferencias o Ctrl+,). Se guardan solo en el equipo:
  - **Idioma:** según Windows, español o inglés; se aplica al volver a abrir THOR.
  - **Tema:** según Windows, claro u oscuro, sin reiniciar.
  - **Color de acento:** siete tonos con contraste de 4,5:1 o más en claro y en oscuro (comprobado en las pruebas). Los
    controles de todas las ventanas usan el mismo color.
  - **Archivos recientes:** recordarlos o no, mostrar 5, 10, 15 o 20, y borrar la lista.
- **Interfaz en inglés:** unos 1.400 textos, los mensajes del motor aislado, los sellos y el manual
  ([docs/user-manual.md](docs/user-manual.md)). El diccionario solo se carga en inglés; el motor sigue respondiendo en
  español y la ventana traduce sus mensajes, sin traducir nunca el texto del documento.
- Pruebas que fallan si se agrega un texto a la interfaz sin su traducción, y que arman las ventanas en ambos idiomas y temas.

### Cambiado

- **Prueba de memoria:** después del cierre final registra el consumo a los 3, 15 y 30 segundos, y ya no sugiere una fuga
  por un aumento a los 3 segundos. Las optimizaciones de la beta 6 no cambian. Medición externa de 20 minutos con la
  beta 6: 217 MB privados tras el tercer ciclo, después 171 MB, y estable cerca de 172 MB por más de 12 minutos.

### Corregido

- Mensajes que hablaban de menús que ya no existen (ocultar información está en Proteger) o de funciones «en una fase
  próxima» que ya están disponibles, y el manual con la ubicación actual de cada herramienta.

## [1.3.0-beta.6] — 2026-12-21

### Cambiado

- **La reserva de búferes de página se suelta cuando no se usa:** al cerrar el último documento y tras 2 minutos sin
  dibujar páginas (hasta 160 MB que antes quedaban guardados). Si se vuelven a necesitar, se piden de nuevo. En ese
  momento la recolección es la «agresiva», la única que devuelve a Windows las regiones vacías del montón: medido con
  156 MB guardados, la recolección normal no bajó la memoria privada (293 → 293 MB) y la agresiva sí (293 → 183 MB).
- **Prueba de memoria:** al final abre, recorre y cierra 10 pestañas 3 veces seguidas y anota lo que queda después de
  cada ciclo, para distinguir memoria que .NET reutiliza (se mantiene) de una fuga (crece en cada ciclo).

### Evaluado y descartado (sin mejora medible)

- **FPDF_RENDER_LIMITEDIMAGECACHE** (documento de 30 páginas con imágenes JPEG grandes, recorrido dos veces): dibujo
  41 ms sin la opción y 40 ms con ella; memoria final del motor 258 MB en ambos casos; las 30 páginas idénticas píxel a
  píxel. El motor ya cierra cada página después de dibujarla, así que la opción no tiene nada que liberar.
- **Menos recolecciones completas** (600 páginas de 1600×2260 con 12 vivas): sin informar la memoria de las imágenes,
  106 recolecciones y 418 MB de pico; como ahora, 126–199 y 363–425 MB; por presupuesto, 220–229 y 321–335 MB. La mayoría
  las provoca WPF, que informa su propia memoria de imágenes; las pausas suman 0,15–0,3 ms por página. Se conserva lo actual.

## [1.3.0-beta.5] — 2026-12-21

### Corregido (causa principal del consumo de la ventana, encontrada con el «Detalle» de la prueba)

- **Las páginas nunca soltaban su imagen al salir de pantalla.** Al virtualizar la lista, WPF le quita el dato a cada
  elemento antes de avisar que salió de pantalla, y THOR buscaba la página en ese dato: no la encontraba y la imagen
  (unos 10 MB por página en ALERA) quedaba retenida. Con 30 páginas recorridas quedaban 65 páginas «en pantalla» por
  pestaña (637 MB), y no se soltaban ni al cerrar. Ahora cada elemento recuerda su página. Igual con las miniaturas.
- **Las pestañas nunca se ponían en reposo** (detectado en una revisión independiente del código): la comprobación de
  que no hubiera un dibujo en curso se repetía después de tomar el propio turno de dibujo y siempre fallaba. Ahora las
  condiciones (cambios sin guardar, deshacer, contraseña, búsqueda, archivo conservado) se comprueban aparte del turno.
- La prueba de memoria mide también **después del tiempo real de reposo** (3 min con hasta 4 pestañas, 20 s con más,
  más un turno de revisión de 15 s) e informa cuántas pestañas se durmieron.

### Añadido

- Pruebas automáticas de la ventana con el motor real en su proceso aislado: al poner una pestaña en reposo, el
  proceso del motor termina; al volver, hay uno nuevo con el mismo archivo y se conservan la página y el zoom.

## [1.3.0-beta.4] — 2026-12-21

### Corregido

- **Imágenes de página que quedaban colgadas:** al saltar lejos en el documento, las páginas que pasaban por la
  pantalla mientras se dibujaban se quedaban con su imagen (decenas de MB cada una) aunque ya no se vieran, y nada la
  soltaba. Ahora esa imagen va a la caché limitada. Lo mismo con las miniaturas.
- La prueba de memoria cierra sus pestañas por el mismo camino que el usuario y agrega al informe un «Detalle» con lo
  que ocupa la ventana en cada paso (páginas con imagen, caché, búferes, montón de .NET).

## [1.3.0-beta.3] — 2026-12-21

### Corregido (medido con la prueba de memoria de la beta 1)

- **La ventana acumulaba gigabytes** con PDF de páginas grandes (1,3 GB por cada pestaña de ALERA, 12,8 GB con 10, y
  no se devolvían al cerrarlas): las imágenes de WPF viven fuera del montón de .NET y el recolector no sabía cuánto
  ocupaban, así que las páginas ya descartadas no se recogían a tiempo. Ahora cada imagen informa su tamaño real al
  recolector (y lo descuenta al liberarse), los búferes de las páginas recibidas del motor se reutilizan en vez de
  dejar basura de decenas de MB por dibujo, y al cerrar una pestaña se recoge enseguida lo que usaba.
- **Motores que crecían al recorrer páginas** (unos 300 MB por pestaña de ALERA tras 30 páginas, porque PDFium conserva
  lo que va leyendo): si un motor pasa de 300 MB y su documento no tiene cambios pendientes, se reinicia con el mismo
  archivo (en la pestaña que se mira, en la misma página y sin parpadeo).

## [1.3.0-beta.2] — 2026-12-21

### Cambiado (memoria con varias pestañas)

- **Caché única para todas las pestañas** de páginas y miniaturas ya dibujadas: un solo tope que depende de la RAM del
  equipo (1/80, entre 48 y 160 MB; 100 MB con 8 GB) y que baja a la mitad si Windows tiene la memoria ocupada sobre el
  80 % (y al mínimo sobre el 90 %). Se descartan primero las imágenes de pestañas que no se miran. Antes eran hasta
  96 MB por pestaña. Las miniaturas que salen de pantalla también se guardan (16 MB en total) en vez de dibujarse de
  nuevo.
- **Pestañas en reposo:** una pestaña que no se mira, sin cambios pendientes, cierra su motor tras 3 minutos (20
  segundos si hay más de 4 pestañas o falta memoria). Al volver a ella se abre otro motor con el mismo archivo, en la
  misma página y con el mismo zoom. Las pestañas con cambios sin guardar, deshacer pendiente, búsquedas en curso o
  contraseña no se duermen.
- **Después de trabajos grandes** (guardar, organizar, comprimir, proteger o exportar un PDF de más de 64 MB, o más de
  20 imágenes), la ventana devuelve la memoria de esos búferes y, si el documento no tiene cambios, su motor se
  reinicia con el mismo archivo: PDFium guardaba en memoria lo que había leído para el trabajo.

## [1.3.0-beta.1] — 2026-12-21

Prioridad de la 1.3: consumo de memoria con varios documentos abiertos. Esta beta solo agrega la medición, para tener
la referencia antes de optimizar.

### Añadido

- Rendimiento → **Prueba de memoria…**: abre 1, 2, 5 y 10 copias de un PDF (o uno de prueba de 2.000 páginas que THOR
  genera y borra), recorre 30 páginas por pestaña, vuelve a cada pestaña y mide memoria privada y residente de la
  ventana y de los motores, el pico durante la prueba, la apertura y los tiempos de respuesta (mediana, p95 y máximo).
  Al final cierra las pestañas de la prueba y mide lo que queda. No se anotan en los recientes ni se envía nada.
- Prueba automática del motor con 2.000 páginas leídas del disco: memoria al abrir, al recorrer y al cerrar.

## [1.2.1] — 2026-12-20

### Añadido

- Vista **Libro** (junto a Continua, Una y Dos): la portada sola y después las páginas de a dos (2-3, 4-5…), como un
  libro abierto, para que las páginas pensadas para ir juntas (mapas a doble página, por ejemplo) queden lado a lado.

### Cambiado

- **Mucha menos memoria con PDF grandes.** El motor ya no recibe el PDF entero: la ventana le entrega un identificador
  de solo lectura de ese único archivo y el motor lo lee del disco por partes, como Acrobat (sigue sin poder abrir
  ningún archivo por su cuenta). Con un PDF de 437 MB, el motor pasa de ~520 MB a ~100 MB. Mientras está abierto,
  otros programas pueden leer el archivo pero no modificarlo; THOR sí puede guardar encima.
- **Páginas dibujadas en memoria:** la pestaña que se mira guarda hasta 96 MB (antes 256 MB por pestaña) y las de
  segundo plano se reducen a 16 MB, para que el consumo no crezca con cada PDF abierto.

### Corregido

- «Memoria insuficiente» al organizar, extraer, girar o combinar un PDF de cientos de MB: el documento nuevo se
  copiaba varias veces en memoria (guardar, agregar el índice, verificar). Ahora queda en una sola copia, en memoria
  nativa, y se envía sin duplicarlo.
- Editar texto: después de deshacer (Ctrl+Z), los párrafos de la página podían quedar sin marcar y no se podía hacer
  clic en ellos para escribir. Deshacer ya no vuelve a crear las páginas de la pestaña: solo las vuelve a dibujar.
- Si la página queda sin marcas, un clic en ella las vuelve a buscar; un error al leerlas se muestra en la barra de
  Editar texto.
- Después del OCR o de crear campos de formulario en la misma pestaña, los párrafos e imágenes se vuelven a marcar.
- Si una página no tiene texto editable (por ejemplo, una página que es una imagen con el texto del OCR invisible),
  la barra de Editar texto lo explica y sugiere «Agregar texto».

## [1.2.0] — 2026-12-20

Mismo código que 1.2.0-beta.15, probado por el autor en su equipo (también con un PDF de 437 MB). Los motores
aislados, la seguridad y la privacidad no cambian. Resumen de las betas:

- **Pantalla de inicio con archivos recientes** (se muestran 10 y se recuerdan 20; se pueden quitar o desactivar).
  El botón «+» de las pestañas lleva al inicio.
- **Una sola ventana:** abrir un PDF con doble clic o arrastrándolo agrega una pestaña a la ventana abierta.
- **Identificar formularios:** detecta recuadros, líneas, casillas y círculos (en la página actual o en todas) y los
  convierte en campos rellenables reales, con revisión previa; doble clic en un campo de la lista lleva a su página.
- **Editar texto:** escribir libremente en un párrafo (se acomoda solo en su ancho, con la misma fuente o una de
  Windows parecida), Enter con el espacio entre párrafos de la página, lo de abajo se corre para no encimarse, mover
  párrafos con guías de alineación y agregar texto nuevo.
- **Imágenes:** mover, cambiar de tamaño, agregar, reemplazar y eliminar; el texto de abajo sigue a la imagen.
- **Deshacer hasta 30 pasos** en Editar texto e Imágenes, también en PDF de cientos de MB (sin copiar el documento).
- **Menos memoria:** un PDF de 420 MB pasó de 1,36 GB a unos 475 MB en el motor; guardar archivos grandes ya no
  duplica el documento en memoria.
- **OCR más liviano:** de 51 a 23 MB (bibliotecas que no usaba reemplazadas por sustitutos vacíos).

## [1.2.0-beta.15] — 2026-12-20

### Cambiado

- **Deshacer de varios pasos (hasta 30) en Editar texto e Imágenes, también en PDF de cientos de MB.** Ya no se copia
  el documento: la página que se edita queda abierta y de cada paso se anota solo lo que cambió (lo agregado, lo
  quitado y dónde estaba, y la posición anterior de lo que se movió). Deshacer aplica lo contrario en esa página: es
  instantáneo y casi no usa memoria.
- Reemplazar imagen deja la nueva en el mismo lugar del orden de dibujo (lo que estaba encima sigue encima).

## [1.2.0-beta.14] — 2026-12-20

### Corregido

- Ctrl+Z al editar texto o imágenes funciona aunque el foco haya quedado en otra casilla (por ejemplo, el número de
  página). Botón **Deshacer** también en las barras de Editar texto e Imágenes (se desactiva si no hay nada que
  deshacer).
- PDF muy grandes: el cálculo de memoria para la copia de deshacer era demasiado prudente y a veces no la guardaba.

## [1.2.0-beta.13] — 2026-12-20

### Corregido

- «Memoria insuficiente» al agregar una imagen (o hacer otro cambio) en un PDF de cientos de MB: la copia para deshacer
  se duplicaba un momento en memoria. Ahora se guarda directo en memoria nativa, sin copias de más, y si aun así no
  cabe, el cambio se hace igual (sin poder deshacerlo) en vez de fallar. Guardar también envía el documento sin
  copiarlo, lo que baja la memoria máxima del motor al guardar archivos grandes.

## [1.2.0-beta.12] — 2026-12-20

### Cambiado

- Editar texto e imágenes en **PDF muy grandes** (más de 64 MB): ahora **Ctrl+Z deshace el último cambio** (antes no se
  podía deshacer nada). El motor guarda una sola copia, y solo si cabe con holgura en su memoria; en documentos
  normales se siguen pudiendo deshacer varios cambios.

## [1.2.0-beta.11] — 2026-12-20

### Cambiado

- Editar → Imágenes: al **agrandar o achicar** una imagen (desde una esquina de abajo), el texto que sigue debajo sube o
  baja lo mismo; al moverla encima de un párrafo, este se corre.
- Agregar imagen: una ilustración grande que empieza más arriba y baja detrás del texto ya no impide agregar la imagen.
  Si lo de abajo no cabe en la página, la imagen se agrega igual y se muestra un aviso (antes era un error).

## [1.2.0-beta.10] — 2026-12-20

### Añadido

- Editar texto: **mover párrafos** con el asa azul que aparece al pasar el mouse. Se alinean solos con los demás
  párrafos (mismo borde izquierdo, misma altura o el espacio habitual entre párrafos) y se muestran líneas guía;
  con Alt se mueven libres. Si el párrafo queda encima de lo que sigue, eso se corre hacia abajo.
- Editar texto: **Agregar texto**. Se hace clic donde se quiere escribir (se alinea con los párrafos) y el texto queda
  como parte del documento, con la letra, el tamaño y el color del párrafo cercano; después se edita o mueve como
  cualquier otro. Lo que sigue debajo se corre para hacerle lugar.
- Editar → Imágenes: **Agregar imagen…**. Se elige una imagen y se hace clic donde va; se acomoda entre los párrafos
  con el ancho de la columna (sin agrandarla más que su tamaño natural) y lo de abajo se corre según su alto. Si no
  cabe en la página, se achica lo justo y se avisa.

## [1.2.0-beta.9] — 2026-12-20

### Añadido

- Editar texto: **«Correr lo de abajo»** (activado por defecto). Si el párrafo crece o se achica, lo que está debajo en
  su columna (texto, imágenes y dibujos) se corre para que no se encime, como en Word, siempre que quepa en la página
  sin tocar el pie de página; si no cabe, no se mueve y se avisa.
- Editar texto: un **Enter** empieza un párrafo nuevo con el espacio entre párrafos que usa la página (no solo el
  interlineado).
- Editar → Imágenes: **Eliminar** (también con Supr) y **Reemplazar…** por otra imagen (JPG, PNG, TIFF, BMP, GIF,
  WebP), que se ajusta sin deformarse al mismo recuadro. La imagen nueva se lee en la ventana y se decodifica en el
  motor aislado.

## [1.2.0-beta.8] — 2026-12-19

### Añadido

- **Editar → Imágenes**: las imágenes de la página se marcan; se arrastran para moverlas y por las esquinas se cambia
  su tamaño (manteniendo la proporción; con Mayús, libre). Queda pendiente (•) hasta Guardar y Ctrl+Z lo deshace
  (salvo en documentos de más de 64 MB). Una página escaneada es una sola imagen de fondo y no se separa.

## [1.2.0-beta.7] — 2026-12-19

### Corregido

- Editar texto en un PDF muy grande (p. ej. 420 MB) cerraba el motor aislado: la copia en memoria para deshacer
  superaba su límite de 2 GB. En documentos de más de 64 MB se edita sin copia (y se avisa que no se puede
  deshacer). Guardar documentos grandes también usa menos memoria (el búfer ya no se duplica al crecer).

### Mejorado

- Si la fuente del PDF no tiene alguna letra nueva, primero se usa la misma familia si Windows la trae (Palatino
  Linotype, Georgia, Calibri, Verdana, Segoe UI, Tahoma) y solo si no, Arial, Times New Roman o Courier New.

## [1.2.0-beta.6] — 2026-12-19

### Añadido

- **Editar → Editar texto**: los párrafos de la página se marcan con línea punteada; al hacer clic en uno se escribe
  libremente y el texto se acomoda solo dentro del mismo ancho, como en Word (Ctrl+Enter o clic fuera para aplicar,
  Esc para cancelar). Se usa la misma fuente si tiene todas las letras nuevas; si no, una de Windows parecida (Arial, Times New
  Roman o Courier New, con su negrita o cursiva) que se incrusta en el PDF, y se avisa. El cambio queda pendiente (•) hasta Guardar y Ctrl+Z lo
  deshace (hasta 10 ediciones seguidas). Límites que se avisan: el párrafo crece hacia abajo sin empujar el resto de
  la página; un párrafo con varios estilos queda con uno; las páginas escaneadas no tienen texto editable.

## [1.2.0-beta.5] — 2026-12-19

### Añadido

- Identificar formularios → **Buscar en todas las páginas**: revisa el documento completo, página por página (se
  puede cancelar), y agrega a la lista los campos de cada una, con su página. Si un nombre se repite en otra página,
  se le agrega «(pág. N)». «Dibujar campo» funciona en cualquier página, y los campos de varias páginas se crean de
  una vez.

## [1.2.0-beta.4] — 2026-12-19

### Corregido

- Identificar formularios no encontraba nada en formularios con estilo (recuadros con relleno celeste y bordes gris
  azulado claro): el umbral de «oscuro» era fijo. Ahora se ajusta al fondo de la página (también sirve para papel
  escaneado algo gris), y las opciones dibujadas con dos círculos superpuestos (con relieve) se reconocen.

## [1.2.0-beta.3] — 2026-12-19

### Cambiado

- El botón «+» de la barra de título (y Ctrl+T) muestra la pantalla de inicio con los archivos recientes, aunque haya
  documentos abiertos, como la pestaña nueva de un navegador. Elegir una pestaña vuelve a su documento.
- Identificar formularios: doble clic en un campo de la lista lleva la vista a ese campo en la página.

### Corregido

- Identificar formularios proponía como opción la «o» de una palabra en páginas escaneadas con OCR (p. ej. en el pie
  de página). Ahora se descarta si el OCR la leyó dentro de una palabra, y los círculos menores de 5,5 pt no cuentan.

## [1.2.0-beta.2] — 2026-12-19

### Corregido

- Identificar formularios no reconocía las opciones (círculos) en PDF con OCR: el texto invisible del OCR había leído
  cada círculo como una letra «o» y se descartaba. Ahora solo cuenta el texto visible. También se reconoce la opción
  ya marcada (◉) aunque en la imagen el punto y el círculo se toquen.
- Una letra redonda pegada a una palabra (la «Q» de «Quiero») podía proponerse como casilla: ahora una casilla tiene
  que estar separada del texto.

## [1.2.0-beta.1] — 2026-12-19

### Añadido

- **Editar → Identificar formularios** (también desde el panel «Formulario» de un PDF sin formulario): THOR busca en
  la página los recuadros, casillas, líneas para escribir y círculos dibujados (PDF escaneados, hechos con fotos o
  convertidos desde Word) y propone campos con el nombre del texto que tienen al lado. Se revisan antes de crear:
  incluir o no, nombre, tipo (texto, casilla u opción), obligatorio, quitar o dibujar los que falten. Se crean como un
  formulario estándar (AcroForm) que se rellena en THOR y en otros lectores, y quedan pendientes (•) hasta Guardar.
  La detección ocurre dentro del motor aislado, sin internet.
- Nueva pestaña **Editar**. «Editar texto» e «Imágenes» llegan en las próximas betas.
- **Archivos recientes** en la pantalla de inicio: muestra los 10 últimos y recuerda 20; abrir con un clic, abrir su
  ubicación, quitar uno, borrar la lista o dejar de recordar. Solo en este equipo (ruta, nombre y fecha; sin
  miniaturas). Los que ya no existen aparecen como «No disponible».
- **Una sola ventana**: al abrir un PDF con doble clic mientras THOR está abierto, se agrega como pestaña en la ventana
  existente, que pasa al frente. El aviso entre ventanas va por una tubería local que solo puede usar el mismo usuario
  de Windows, sin red, y las rutas recibidas se validan.

### Mejorado

- **Memoria con PDF grandes**: el motor dejaba el archivo tres veces en memoria (un PDF de 420 MB usaba ~1,36 GB);
  ahora libera las copias temporales y queda una sola.
- **OCR más liviano (de ~51 MB a ~24 MB)**: libcurl y libarchive se reemplazan por sustitutos propios sin red (Tesseract
  solo los usaría para leer desde internet o idiomas comprimidos), se dejan de distribuir 12 bibliotecas de red y
  compresión, y se quitan los símbolos de depuración de libstdc++. La compilación comprueba que cada DLL del OCR
  encuentra todas sus funciones.
- La pantalla de inicio es más compacta, con «Abrir PDF…» en una franja.

## [1.1.0] — 2026-12-19

Actualización visual: mismo código que 1.1.0-beta.6, probado por el autor en su equipo. Los motores aislados, la
seguridad y la privacidad no cambian. Resumen de las betas:

- Nuevo diseño: barra de título con las pestañas de los documentos, herramientas en seis pestañas por tarea
  (Inicio, Comentar, Organizar, Proteger, Convertir, Herramientas), panel lateral con íconos, barra flotante de
  página y zoom, pantalla de inicio y colores propios en modo claro y oscuro (siguen al tema de Windows).
- Girar solo la página actual en el mismo documento, pendiente hasta Guardar.
- Al crear un PDF desde imágenes, THOR ofrece reconocer su texto (OCR).
- El OCR agrega el texto reconocido al mismo documento, pendiente hasta Guardar (los PDF con contraseña, como copia).
- «Imágenes a PDF» se encuentra en la pestaña Convertir.

## [1.1.0-beta.6] — 2026-12-19

### Cambiado

- OCR en el mismo documento: el texto reconocido se agrega al PDF abierto (misma pestaña) y queda pendiente (•) hasta Guardar, sin crear copias. Un PDF con contraseña sigue guardándose como copia nueva, porque el OCR trabaja sobre una versión sin cifrar.
- «Crear PDF desde imágenes» pasa de Organizar a Convertir, como «Imágenes a PDF» (sigue en la pantalla de inicio).

### Corregido

- El motor vacía el historial de deshacer de comentarios al cerrar o reemplazar el documento.

## [1.1.0-beta.5] — 2026-12-18

Funciones pedidas por el autor durante las pruebas de la 1.1.

### Añadido

- Inicio → Girar → «Esta página a la izquierda / derecha»: gira solo la página actual en el documento abierto. Queda pendiente (• en la pestaña) y se guarda con Guardar junto con los comentarios, sin crear copias. Respeta los permisos del autor, avisa si el documento tiene firma digital y no gira páginas con zonas marcadas para ocultar.
- Crear PDF desde imágenes: al abrir el PDF creado, THOR ofrece reconocer su texto (OCR) para poder buscarlo y copiarlo.

### Cambiado

- El menú Girar separa «Esta página» (se guarda) de «Vista de todas las páginas» (solo para leer).

## [1.1.0-beta.4] — 2026-12-18

### Cambiado

- «Girar» pasa a llamarse «Girar vista» y su menú aclara que gira todas las páginas sin modificar el archivo; incluye un acceso a «Girar solo algunas páginas (en el archivo)…».

## [1.1.0-beta.3] — 2026-12-18

### Corregido

- Al girar la vista en «Una página» o «Dos páginas», la página se vuelve a encajar entera.
- Miniaturas: la página actual se marca con un marco Azul Thor suave en lugar de un bloque de color de todo el ancho; miniaturas centradas.

## [1.1.0-beta.2] — 2026-12-18

### Corregido

- El documento abierto no se dibujaba: el contenedor de documentos necesita su lista interna de pestañas (oculta) para saber cuál mostrar.
- Inicio cabe en una fila: «Ajustar» y «Girar» pasan a menús desplegables y los nombres se acortan; texto de herramientas a 13 px.

## [1.1.0-beta.1] — 2026-12-18

Actualización visual. Sin funciones nuevas ni cambios en los motores, la seguridad o la privacidad.

### Cambiado

- Barra de título propia con las pestañas de los documentos, el logo y los botones de la ventana (incluye los diseños de ajuste de Windows 11 al pasar sobre Maximizar).
- Las herramientas se organizan en seis pestañas por tarea: Inicio, Comentar, Organizar, Proteger, Convertir y Herramientas (Alt + letra subrayada). Todas las funciones de los menús anteriores siguen disponibles, con los mismos atajos.
- Los siete colores de comentario pasan a un selector junto a «Resaltar»; formas y sellos, a menús desplegables.
- Panel lateral con barra de íconos (Páginas, Índice, Formulario, Traducir, Comentarios, Adjuntos) y título del panel abierto.
- Página, zoom y modo de vista (Continua · Una · Dos) en una barra flotante sobre el documento.
- Pantalla de inicio sin documentos con botón «Abrir PDF…» y accesos a crear PDF desde imágenes, convertir Office y procesar varios archivos.
- Colores propios (Azul Thor) en modo claro y oscuro, siguiendo el tema de Windows sin reiniciar; íconos Segoe Fluent Icons de Windows 11 (sin archivos adicionales).

## [1.0.1] — 2026-12-18

### Corregido

- Versión de la Microsoft Store: el ícono de los archivos PDF (con THOR como aplicación predeterminada) se veía más pequeño que el de otros programas. El paquete MSIX incluye ahora el ícono en todos los tamaños (16 a 256 píxeles, con y sin fondo), un ícono propio para los PDF y el índice de recursos `resources.pri`, sin el cual Windows estiraba siempre la imagen de 44 píxeles.

## [1.0.0] — 2026-12-17

Primera versión estable. Mismo código que 1.0.0-rc.3, validado en Windows Sandbox y en un equipo real.

### Distribución

- Microsoft Store: paquete MSIX (`THOR-PDF-1.0.0-store.msix`, versión 1.0.0.0) con la identidad reservada en Partner Center (ID 9PCGN08WX336); Microsoft lo firma al certificarlo.
- GitHub: ZIP portable sin firma, con SHA-256, SBOM CycloneDX, atestación de procedencia y licencias.
- Riesgo residual de Tesseract aceptado por el autor (`docs/riesgos.md`). Instalador .exe pospuesto hasta tener firma gratuita.

## [1.0.0-rc.3] — 2026-12-17

### Corregido

- Al abrir varios PDF a la vez, la preparación del motor aislado podía tardar ~27 s por documento y fallar con «Error catastrófico (E_UNEXPECTED)». El perfil del AppContainer se crea una sola vez, las llamadas se serializan y, si ya existe, solo se deriva su SID; un fallo transitorio se reintenta.
- La ventana de error se ajusta al contenido: el detalle técnico se parte en líneas y la ventana toma el alto necesario.

## [1.0.0-rc.2] — 2026-12-17

### Corregido

- Versión instalada (MSIX): Tesseract (OCR) no cargaba (error 127) porque Windows tomaba las bibliotecas MinGW de qpdf de la carpeta principal del paquete. qpdf y sus bibliotecas pasan a su propia carpeta `qpdf`; la compilación falla si alguna DLL de MinGW queda en la carpeta principal.

## [1.0.0-rc.1] — 2026-12-17

Etapa 5: distribución y publicación. Sin funciones nuevas.

### Corregido

- «Una página» y «Dos páginas» encajan la página (o el par) completa a lo ancho y a lo alto, también en carteles grandes, y se reencajan al cambiar el tamaño de la ventana; el zoom manual desactiva el reencaje.
- El paquete MSIX ya no falla cuando la versión de la tienda coincide con la de prueba.

### Añadido
- **Paquete MSIX** generado en el CI con el SDK de Windows: uno sin firma para la Microsoft Store (Microsoft lo firma
  al certificar) y dos copias firmadas con un certificado de prueba efímero (versión N y N+1) para validar
  instalación, actualización y desinstalación en Windows Sandbox. Solo declara `runFullTrust` (sin `internetClient`)
  y la asociación con archivos `.pdf`. Identidad configurable con variables del repositorio.
- Licencias (`LICENSE.txt`, `THIRD-PARTY-NOTICES.md`) publicadas junto al ZIP, SHA-256 y SBOM en cada versión.
- Documentación: [PRIVACY.md](PRIVACY.md), `docs/requisitos.md`, `docs/manual-usuario.md`, `docs/store/ficha-tienda.md`,
  `docs/publicacion-1.0.md` (canales, bloqueos y checklist) y evaluación del riesgo de Tesseract para 1.0.

### Corregido
- El motor podía no iniciarse si THOR estaba instalado en una carpeta donde Windows no permite ni leer sus permisos
  (paquete MSIX): esa comprobación ahora usa el permiso de lectura ya existente para las aplicaciones.

## [0.4.0] — 2026-12-17

Versión estable de la fase 4 (OCR, traducción y conversión), con las etapas de cierre funcional, seguridad y
privacidad, optimización y dependencias, y pruebas y estabilización completadas. Mismo código que 0.4.0-rc.2.

- 181 pruebas automáticas (incluidas 24 del motor real en Windows) y todas las validaciones manuales del plan de la
  versión candidata superadas: cuenta sin privilegios, sin red, sin conexiones, redacción, cifrado en otro lector,
  regresión y tema oscuro.
- Riesgo residual documentado: Tesseract 5.5.3 (`docs/riesgos.md`).

## [0.4.0-rc.2] — 2026-12-17

### Corregido
- Tema oscuro: el texto normal del informe final (limpieza y ocultación) salía casi negro sobre fondo oscuro. Ahora
  toma el color del tema, y los colores de estado (errores y alertas en rojo, advertencias, contraseña fuerte) usan
  tonos legibles en claro y en oscuro, en todos los diálogos.

## [0.4.0-rc.1] — 2026-12-17

Versión candidata estable (etapa 4: pruebas y estabilización).

### Añadido
- **Pruebas de integración del motor real** en el CI de Windows (24): cifrado AES-256 (R6, contraseña obligatoria,
  permisos, lectura por un lector independiente), redacción irreversible (sin rastro del texto, la información ni el
  XMP en el archivo descomprimido), limpieza profunda (JavaScript, acciones, adjuntos, datos privados, XMP, formularios
  vaciados o fijados, capas ocultas) y **15 documentos dañados o maliciosos** (vacíos, al azar, truncados, xref rota,
  árbol de páginas cíclico, longitud circular, anidamiento profundo, imagen de 60000 × 60000, bomba de compresión,
  página gigante, números inválidos, acciones Launch y JavaScript, XFA): todos se abren o se rechazan limpiamente en
  menos de 60 s. Total: 181 pruebas automáticas.
- Guarda automática: no hay código de red en THOR (salvo la autoprueba, que intenta conectarse a propósito).
- `docs/riesgos.md`: registro de riesgos, con el análisis de las vulnerabilidades pendientes de Tesseract.

### Corregido
- Redacción: si se marcaba una línea completa con rótulo («Nombre: Ana Rojas»), la verificación no detectaba el mismo
  dato con otro rótulo en otra página. Ahora busca también el valor tras el rótulo y los fragmentos con cifras (RUT,
  cuentas, teléfonos). Lo encontró una de las pruebas nuevas.

## [0.4.0-beta.9] — 2026-12-16

### Cambiado
- **PDFium actualizado** de chromium/8193 a chromium/8206 (161.0.8206.0), con correcciones de seguridad de Chromium;
  sigue sin V8 ni XFA, con hash fijado. Lo detectó la vigilancia semanal.
- **NuGet en modo bloqueado** en CI: archivos de bloqueo de los cinco proyectos (también para win-x64) confirmados en
  Git; la restauración falla si un paquete no coincide en versión o hash.

### Pendiente por falta de binario oficial
- Tesseract 5.5.4/5.5.5 corrigen avisos de seguridad, pero no hay instalador oficial de Windows posterior a 5.5.3.
  La vigilancia semanal lo avisará; el riesgo está acotado (OCR en su propio motor aislado, sin red; modelos fijos).

## [0.4.0-beta.8] — 2026-12-16

Etapa de optimización y seguridad de dependencias.

### Añadido
- **Recuperación del motor:** si el motor aislado de un documento se detiene, la pestaña lo avisa con el botón
  «Reabrir documento», que abre el mismo archivo con un motor nuevo y vuelve a la página en que estaba. Si vuelve a
  caer enseguida, avisa que el archivo probablemente lo provoca.
- **Ayuda → Medir rendimiento:** inicio de THOR, apertura y dibujo por documento, memoria y CPU de THOR y de cada
  motor, y espacio de la instalación por módulo. Nada sale del equipo.
- **SBOM** (CycloneDX) en cada versión, con versión, SHA-256 y CPE de cada DLL nativa, los paquetes de .NET y los
  modelos; **Grype** revisa sus vulnerabilidades en cada compilación y cada semana; `dotnet list package --vulnerable`
  en cada compilación; **Dependabot** para acciones y NuGet; vigilancia semanal de versiones de PDFium, qpdf y
  Tesseract.
- **Atestación de procedencia** (Sigstore) del ZIP y la SBOM, verificable con `gh attestation verify`.

### Cambiado
- La caché de compilación del traductor se verifica al restaurarla (SHA-256 del motor y de los modelos).
- CI: acciones fijadas por hash de commit, permisos mínimos por trabajo, ejecuciones concurrentes canceladas fuera
  de main. Tamaño por módulo en el registro de compilación.
- Conversiones a Excel, Word y PowerPoint y exportación de imágenes: la codificación y el armado de archivos se hacen
  fuera del hilo de la ventana (sin congelar la interfaz en documentos grandes).

### Confirmado (sin cambios)
- El traductor ya libera sus recursos tras 5 minutos sin uso (desde 0.4.0-beta.4).
- El OCR usa un motor propio que se cierra al terminar (libera toda su memoria) y cierra Tesseract tras cada trabajo.

## [0.4.0-beta.7] — 2026-12-16

### Corregido
- Autoprueba: Tesseract seguía sin cargar (error 127) porque qpdf se cargaba antes y ambos traen bibliotecas de MinGW
  con el mismo nombre (Windows reutiliza la primera). Ahora la prueba carga Tesseract primero. En el uso real no
  conviven: el OCR corre en su propio motor aislado, que no carga qpdf.

## [0.4.0-beta.6] — 2026-12-16

### Corregido
- Autoprueba del aislamiento: Tesseract figuraba como «no se pudo cargar» porque la prueba lo cargaba sin permitir sus
  dependencias de System32. Ahora carga los motores igual que al usarlos (carpeta propia + System32). El OCR no estaba
  afectado.

## [0.4.0-beta.5] — 2026-12-16

Etapa de seguridad y privacidad: cierre de las brechas críticas y altas de la auditoría.

### Añadido
- **Aviso de contraseña débil** al proteger: evaluación (largo, variedad, contraseñas comunes, repeticiones y
  secuencias) y confirmación explícita para usar una débil. Recomienda 16 caracteres o una frase.
- **Redacción:** quita también la información del documento, los metadatos XMP y los datos privados; al terminar busca
  el texto ocultado en toda la copia (páginas, comentarios, campos, índice) y avisa si aún aparece. Informe final.
- **Limpieza profunda:** informe previo ampliado (XMP, datos privados, campos con datos, firmas, capas y cuántas están
  ocultas); opciones para el formulario (conservar, vaciar o fijar en la página; al vaciar se borran también los
  valores por defecto) y para quitar el contenido de capas ocultas (convierte en imagen las páginas con capas);
  verificación del resultado e informe con lo hecho, lo conservado y **lo que no se pudo analizar o no se revisa**.
- **Firmas digitales:** aviso antes de limpiar, ocultar o proteger un documento firmado (la firma deja de ser válida).
- **Programas externos:** aviso, una vez por sesión, antes de abrir un documento con Microsoft Office o LibreOffice,
  que corren fuera del aislamiento.
- **Autoprueba del aislamiento:** carga PDFium, qpdf, Tesseract y Bergamot en el motor antes de las pruebas y muestra
  cuáles quedaron cargados; nueva prueba de escritura en el registro.
- Pruebas automáticas: evaluador de contraseñas, mensajes nuevos del protocolo y guardas sobre el código fuente (sin
  APIs de registro, línea de comandos del motor sin datos).

### Cambiado
- SECURITY.md reescrito para el estado actual; docs/contrasenas.md revalidado en esta versión.

## [0.4.0-beta.4] — 2026-12-16

Cierre funcional: conversiones sin Microsoft Office.

### Añadido
- Exportar a **Excel (.xlsx)** sin Office: una hoja por página; las columnas se reconstruyen por los huecos verticales
  entre textos; los números sin ambigüedad quedan como números (deduce si el punto es separador de miles, p. ej.
  «1.250.000»); códigos con ceros iniciales, fechas y montos con símbolo quedan como texto.
- Exportar a **PowerPoint (.pptx)** sin Office: una diapositiva por página con la imagen exacta de la página (150 ppp)
  y su texto en las notas del orador.
- Exportar a **Word (.docx)** sin Office: párrafos (une líneas cortadas y guiones de fin de línea), tamaños de letra y
  tablas reales. Si Microsoft Word está instalado se sigue usando Word; también se usa la conversión integrada para
  PDF protegidos, que Word no abre.
- Guardar como: Excel y PowerPoint añadidos a los formatos.
- **Office → PDF con LibreOffice** (gratuito) si Microsoft Office no está instalado. THOR no descarga nada: si no hay
  ningún programa de oficina, explica las dos opciones.
- Doble clic en un **cuadro de texto** ya puesto para cambiar su texto, tamaño o color.
- Nuevo mensaje del motor `GetPageLayout` (palabras con posición), validado al recibirlo; 21 pruebas automáticas nuevas
  (diseño de página, números, Excel, Word, PowerPoint, protocolo).

### Cambiado
- El motor del traductor se cierra tras 5 minutos sin uso y libera la memoria de los modelos; se vuelve a cargar solo.
- SECURITY.md: sección sobre conversiones con programas de oficina (corren fuera del aislamiento).

## [0.4.0-beta.3] — 2026-12-16

### Cambiado
- Barra de herramientas reordenada por grupos: archivo (Abrir, Guardar, Guardar como, Imprimir) · vista (panel
  lateral, Buscar) · páginas · zoom · resaltado y colores · herramientas (nota, texto, dibujo, rectángulo, Firmar).
  Nuevo botón «Guardar como».

## [0.4.0-beta.2] — 2026-12-16

### Añadido
- Archivo → Guardar como… (Ctrl+Mayús+S): un solo diálogo con todos los formatos: PDF (con comentarios y campos
  rellenados), Word (.docx, con Word instalado; incluye los cambios sin guardar), texto (.txt) e imágenes PNG o JPEG
  (una por página, 150 ppp).

### Cambiado
- Todas las ventanas secundarias (diálogos y avisos propios) se adaptan a la pantalla: nunca superan el área útil del
  monitor donde se abren, quedan dentro de ella, se pueden cambiar de tamaño y, si el contenido no cabe, se desplaza
  mientras los botones siguen visibles abajo.
- Exportar texto: el aviso de páginas sin texto remite a Herramientas → Reconocer texto (OCR).

## [0.4.0-beta.1] — 2026-12-16

Fase 4 completa: exportar imágenes y texto, crear PDF desde imágenes, OCR español/inglés, Office ↔ PDF y traductor
local inglés ↔ español. Desde aquí, solo correcciones hasta la 0.4.0 final. Plan de pruebas: docs/pruebas/plan-0.4-beta.md.

## [0.4.0-alpha.7] — 2026-12-16

### Añadido
- Traductor local inglés ↔ español en el panel «Traducir»: traduce el texto seleccionado o la página actual, sin
  conexión, con el motor de Firefox Translations (bergamot) y sus modelos base. Carga bajo demanda (solo la dirección
  usada, la primera vez) y verificación de tamaño y SHA-256 de cada archivo de modelo en memoria antes de cargarlo.
  Corre en un motor aislado propio; carpeta `traductor` con manifiesto, para poder actualizar los modelos.
- Decisión y detalles: docs/adr/0007-traductor-local-bergamot.md. El ZIP crece unos 80 MB.

## [0.4.0-alpha.6] — 2026-12-16

### Cambiado
- Excel → PDF: las hojas sin un ajuste de página propio se ajustan a una página de ancho (y en horizontal si son más
  anchas que altas), en lugar de cortarse en muchas páginas. Solo en memoria: el Excel original no se modifica.

## [0.4.0-alpha.5] — 2026-12-16

### Cambiado
- Office → PDF: si Excel (o Word) falla porque no hay ninguna impresora instalada, se explica cómo activar la impresora
  virtual «Microsoft Print to PDF», que Office necesita para calcular las páginas.

## [0.4.0-alpha.4] — 2026-12-16

### Añadido
- Archivo → Convertir documento de Office a PDF (o arrastrar el documento a la ventana): Word, Excel y PowerPoint
  (también RTF, ODT, ODS, ODP y CSV) usando el Microsoft Office instalado. Office abre el archivo en una instancia
  invisible nueva, con las macros forzadas a desactivadas, en solo lectura, sin agregarlo a recientes ni actualizar
  vínculos; el PDF conserva los títulos como marcadores.
- Archivo → Exportar → Documento de Word (.docx): con la conversión de PDF de Microsoft Word.

### Cambiado
- OCR: si el PDF tiene restricciones, el aviso explica que hace falta la contraseña de permisos para agregarle texto.
- La barra de estado al abrir muestra el número real de páginas (decía 0).

## [0.4.0-alpha.3] — 2026-12-16

### Añadido
- Herramientas → Reconocer texto (OCR): español, inglés o ambos; solo las páginas sin texto (por defecto) o todas.
  Cada página se dibuja a 300 ppp, Tesseract reconoce las palabras y se agregan como texto invisible sobre su lugar
  exacto: el aspecto no cambia, pero se puede buscar, seleccionar y copiar. Avance página a página con cancelación;
  se guarda como copia «- OCR». Todo dentro de un motor aislado nuevo, sin conexión. En un PDF protegido se trabaja
  sobre una copia sin cifrar (pide la contraseña de permisos si hace falta).
- Tesseract 5.5.3 y los datos de idioma español e inglés (tessdata_fast) se incluyen en la carpeta `ocr`, fijados por
  SHA-256 (native/tesseract/tesseract.lock.json). El ZIP crece unos 25 MB.

## [0.4.0-alpha.2] — 2026-12-16

### Añadido
- Archivo → Crear PDF desde imágenes (o arrastrar imágenes a la ventana): lista ordenable, página A4, Carta o del
  tamaño de cada imagen, margen opcional de 1 cm. Las fotos JPEG se incrustan tal cual, sin recomprimir y con la
  orientación del teléfono (EXIF); PNG, BMP, GIF, TIFF (varias páginas) y WebP se decodifican con los códecs de
  Windows y se guardan sin pérdida. Todo ocurre en un motor aislado nuevo.

## [0.4.0-alpha.1] — 2026-12-16

Comienza la fase 4 (conversiones, OCR y traductor local).

### Añadido
- Archivo → Exportar → Páginas como imágenes: PNG o JPEG, a 72, 150 o 300 ppp, todas las páginas o un rango; un
  archivo por página en la carpeta elegida. El motor aislado dibuja las páginas y el programa solo codifica la imagen.
- Archivo → Exportar → Texto (.txt): el texto de todas las páginas, en UTF-8 y separado por página; avisa si hay
  páginas sin texto (escaneadas), que necesitarán OCR.

## [0.3.0] — 2026-12-16

Fase 3 completa y probada en Windows 11 (plan de pruebas de la beta: todo pasa). Sin cambios de código respecto de la
0.3.0-beta.2. Ver las entradas de las alfas y betas 0.3.0 para el detalle.

## [0.3.0-beta.2] — 2026-12-16

### Corregido
- Limpiar datos ocultos quitaba el formulario: el archivo limpio mostraba los campos pero ya no se podían rellenar
  («Este documento no tiene formulario»). Ahora la limpieza se hace con qpdf sobre el documento completo y el
  formulario se conserva (sin sus scripts). Además de lo que ya quitaba, ahora también se quitan las acciones
  automáticas de páginas, campos y enlaces que no sean ir a una página o a una web.

## [0.3.0-beta.1] — 2026-12-16

Fase 3 completa: comentarios (marcado, notas, dibujo, formas, sellos, cuadro de texto), firma manuscrita, formularios
(panel y clic sobre la página), proteger y quitar protección, limpiar datos ocultos y ocultación permanente.
Desde aquí, solo correcciones hasta la 0.3.0 final. Plan de pruebas: docs/pruebas/plan-0.3-beta.md.

### Corregido
- Limpiar datos ocultos → «Quitar comentarios»: los comentarios quitados ya no se ven, pero su texto seguía dentro
  del archivo como objeto sin usar. Ahora qpdf reescribe el resultado solo con lo que se usa.

## [0.3.0-alpha.26] — 2026-12-16

### Seguridad
- Contraseñas: revisión completa (docs/contrasenas.md). No hay logs, archivos temporales ni argumentos de proceso con
  contraseñas. Además, ahora se borran de memoria en cuanto dejan de hacer falta: la trama que las lleva al motor (en
  ambos extremos), los búferes intermedios, la copia entregada a PDFium y a qpdf, y las cajas de la ventana Proteger.

## [0.3.0-alpha.25] — 2026-12-16

### Añadido
- Ocultación permanente (redacción), en Herramientas → Ocultar información: marcar zonas arrastrando sobre la
  página o a partir del texto seleccionado, quitar marcas, y «Aplicar y guardar como…». Se genera una copia nueva.
  Cada página con zonas marcadas se convierte en imagen (200 ppp) con las zonas en negro y se le quita todo lo
  demás (texto, imágenes, dibujos, comentarios, campos); qpdf reescribe el archivo descartando todo objeto que ya
  no se usa, y se quitan la estructura de accesibilidad y las miniaturas, que podrían repetir lo ocultado. Si una
  página ocultada tenía campos, el formulario completo se fija en las páginas (sus valores no quedan escondidos).

## [0.3.0-alpha.24] — 2026-12-16

### Añadido
- Rellenar formularios directamente sobre la página: clic en una casilla o botón de opción para marcarlo; clic en
  un campo de texto o lista para escribir o elegir encima del propio campo. Enter aplica, Tab pasa al campo
  siguiente (Mayús+Tab al anterior), Esc cancela y Ctrl+Enter agrega una línea en campos de varias líneas.
  El panel Formulario sigue disponible y se mantiene sincronizado.

## [0.3.0-alpha.23] — 2026-12-16

### Corregido
- Un cuadro de texto, sello, firma o dibujo puesto encima de un campo de formulario quedaba tapado por el campo:
  el motor de formularios dibuja los campos al final. Ahora los comentarios que caen sobre campos se vuelven a
  poner encima, letra a letra, sin tapar el resto del campo.

## [0.3.0-alpha.22] — 2026-12-16

### Añadido
- Cuadro de texto (Comentar → Cuadro de texto, o el botón de la «T» en la barra): clic en la página, se escribe
  el texto y se elige tamaño (8–36 pt) y color. Las líneas largas se reparten solas. Se puede mover y cambiar de
  tamaño arrastrándolo, deshacer con Ctrl+Z, y aparece en el panel Comentarios.
- Es una anotación «FreeText» estándar: la apariencia se guarda con el contorno de las letras, así que se ve igual
  en cualquier lector, y además lleva el texto y el estilo para que Acrobat pueda editarlo.

## [0.3.0-alpha.21] — 2026-12-16

### Cambiado
- Panel Formulario: si el autor no permite rellenar, los campos aparecen bloqueados desde el principio en lugar de
  dejar escribir y avisar después.

## [0.3.0-alpha.20] — 2026-12-16

### Cambiado
- Proteger → Restringir: las casillas ahora indican lo que se **bloquea** (antes, lo que se permitía, y era fácil
  confundirse: con todo marcado el documento quedaba sin restricciones). Por defecto se bloquea rellenar, comentar,
  modificar y reorganizar. Si no se marca nada, se avisa en lugar de guardar un PDF sin restricciones.

## [0.3.0-alpha.19] — 2026-12-16

### Cambiado
- Proteger con contraseña ahora ofrece dos protecciones independientes, que se pueden usar por separado o juntas:
  «Pedir contraseña para abrir» (cifra el contenido; nadie lo ve sin ella) y «Restringir lo que se puede hacer»
  (con su propia contraseña de permisos). Si solo se pide contraseña para abrir, ya no hace falta la de permisos.
- Al restringir, todo parte bloqueado salvo imprimir y copiar; «Rellenar formularios» y «Comentar» son opciones
  separadas. Antes, por defecto se dejaba rellenar y comentar, por eso Edge permitía editar el formulario.

### Añadido
- Cambiar o quitar la protección de un PDF con restricciones: THOR PDF pide la contraseña de permisos y la
  comprueba sin perder los cambios sin guardar.

## [0.3.0-alpha.18] — 2026-12-16

### Corregido
- Proteger con contraseña fallaba con «unable to find /Root dictionary» en PDF que ya traían una actualización
  incremental (por ejemplo, formularios generados con ReportLab). PDFium, al guardar de forma incremental, escribía
  la referencia al catálogo con una generación distinta de la real. Ahora se protege a partir de una copia
  reescrita por completo, y «Guardar con comentarios» comprueba el resultado incremental y, si el catálogo no es
  coherente, guarda el archivo completo. No tenía relación con el nombre del archivo.
- La ventana de error ya no pierde los botones al achicarla: el detalle se reduce y tiene barra de desplazamiento.

## [0.3.0-alpha.17] — 2026-12-16

### Cambiado
- Formulario: si un campo no se puede rellenar (permiso del autor, campo que rechaza o recorta el texto) se muestra
  una ventana con el motivo, no solo un mensaje en la barra de estado. El motor comprueba el valor que quedó.
- Proteger: se permite poner solo la contraseña de permisos aunque se dejen todos los permisos marcados.

## [0.3.0-alpha.16] — 2026-12-16

### Añadido
- Herramientas › Proteger con contraseña: cifrado AES-256 (revisión 6) con contraseña para abrir y/o permisos
  (imprimir, copiar, comentar y rellenar, modificar, reorganizar). Usa la API en C de qpdf dentro del motor aislado.
- Herramientas › Quitar contraseña: copia sin cifrado (requiere haber abierto con todos los permisos).
- Nueva dependencia: qpdf (Apache-2.0), descargada y verificada por `native/fetch-qpdf.ps1`.

## [0.3.0-alpha.15] — 2026-12-16

### Añadido
- Herramientas › Limpiar datos ocultos: muestra lo que contiene el documento (autor, programa, fechas, adjuntos,
  scripts, formulario, comentarios, índice) y guarda una copia sin información del documento, XMP, adjuntos, scripts
  ni acciones; opcionalmente sin comentarios y con o sin índice. Se vacía también la marca «PDFium» y la fecha que
  PDFium agrega al guardar.

### Corregido
- Protocolo: los tipos de respuesta Ok/Error/Shutdown (90/99/100) coincidían con números de mensajes nuevos; pasan a
  250/251/252.

## [0.3.0-alpha.14] — 2026-12-16

### Añadido
- Mover y ajustar comentarios sobre la página: firmas, sellos, rectángulos, elipses, dibujos y notas. Arrastrar para
  mover; desde la esquina inferior derecha, para cambiar el tamaño (firmas, sellos y dibujos mantienen su proporción).
  Se deshace con Ctrl+Z. Se cambia solo el recuadro: los lectores ajustan la apariencia guardada a él.
  (Con la vista girada no está disponible.)

## [0.3.0-alpha.13] — 2026-12-16

### Corregido
- Recuadro para dibujar la firma: los trazos siguientes podían aparecer desplazados respecto del puntero. Se reemplaza
  InkCanvas (entrada de lápiz sensible a la escala de pantalla) por un lienzo propio que usa la posición exacta del ratón.

## [0.3.0-alpha.12] — 2026-12-16

### Añadido
- Firmar con firma manuscrita (Comentar › Firmar con mi firma…, o botón «Firmar»): dibujar la firma con ratón, lápiz o
  dedo; guardar hasta 20 firmas en el equipo, cifradas con DPAPI para el usuario de Windows
  (%LOCALAPPDATA%\ThorPdf\Firmas); elegir color (azul o negro) y ancho; ponerla con un clic o arrastrando un recuadro
  (mantiene la proporción). Se inserta como sello vectorial (nítido a cualquier tamaño). No es una firma digital.

## [0.3.0-alpha.11] — 2026-12-11

### Cambiado
- Formulario: Enter aplica y pasa al campo siguiente en todos los campos (también casillas y listas), Mayús+Enter
  vuelve al anterior, y Ctrl+Enter agrega una línea en los campos de varias líneas (sugerencia de Francisco).

## [0.3.0-alpha.10] — 2026-12-11

### Cambiado
- Formulario: al confirmar un campo con Enter (o Ctrl+Enter en los de varias líneas) el foco pasa al campo siguiente
  y la página se desplaza hasta él. Tab también recorre los campos.

## [0.3.0-alpha.9] — 2026-12-11

### Cambiado
- Ayuda bajo los campos de varias líneas: «Enter: nueva línea · Ctrl+Enter o clic fuera del campo: aplicar».

## [0.3.0-alpha.8] — 2026-12-11

### Añadido (fase 3: formularios)
- Pestaña «Formulario» en la barra lateral: lista los campos (texto, casillas, opciones, listas) y permite rellenarlos.
  Los valores se aplican con el motor de formularios de PDFium, que regenera la apariencia de cada campo, y se
  guardan con Ctrl+S (actualización incremental). Campos obligatorios marcados con «*»; solo lectura respetado.
- Los campos de formulario ahora se dibujan con su valor actual (antes algunos no se veían).
- Formularios XFA (dinámicos) se detectan y se informa que no se pueden rellenar (el motor no incluye XFA ni JavaScript).
- Se respeta el permiso del autor para rellenar formularios.

## [0.3.0-alpha.7] — 2026-12-10

(La alpha.6 se publicó por error sin este cambio; es igual a la alpha.5.)

### Cambiado
- El color transparente (y «Quitar … de la selección») quita también subrayados y tachados, no solo resaltados,
  con cualquiera de los tres botones. Deshacer los restaura con su tipo y color.

## [0.3.0-alpha.5] — 2026-12-10

### Corregido
- Las muestras de color de la barra se volvían blancas tras usarlas (el estilo del botón cambiaba su fondo):
  el color va ahora en un recuadro interior.

### Añadido
- Color negro. El resaltado negro se bloquea con una explicación: taparía el texto sin borrarlo (no es redacción).

## [0.3.0-alpha.4] — 2026-12-10

### Añadido
- Muestras de color en la barra de herramientas y menú de colores que no se cierra al elegir.
- Color transparente y «Quitar resaltado del texto seleccionado»: quita el resaltado de la zona (se deshace con Ctrl+Z).
- Dibujo a mano alzada (Ctrl+Mayús+D), formas (rectángulo, elipse, flecha, línea) con vista previa al arrastrar.
- Sellos: Aprobado, Revisado, Confidencial, Borrador, Rechazado y Urgente (Helvetica estándar, sin fuentes incrustadas).
- Panel «Comentarios» en la barra lateral: lista de todos los comentarios (también los que ya traía el PDF), ir a la
  página con un clic y eliminar. Eliminar vacía el historial de deshacer.

## [0.3.0-alpha.3] — 2026-12-10

### Cambiado
- Resaltar, subrayar y tachar se ajustan al texto: el motor calcula los rectángulos con las cajas de cada glifo
  (con un margen pequeño) en vez de las cajas holgadas de la fuente, que se salían de la selección.
- Un resaltado nuevo reemplaza al anterior en la zona común en lugar de mezclar colores; las partes no cubiertas
  del resaltado anterior se conservan. Deshacer (Ctrl+Z) restaura el resaltado anterior completo.
- Nota: un resaltado que ya traía el PDF y que se recorta de esta forma pierde su autor y fecha.

## [0.3.0-alpha.2] — 2026-12-09

### Añadido
- Color rojo para comentarios (sugerencia de Francisco).

## [0.3.0-alpha.1] — 2026-12-09

### Añadido (fase 3: comentarios)
- Menú Comentar: resaltar, subrayar y tachar el texto seleccionado (Ctrl+Mayús+H / U / X), con cuatro colores.
- Notas adhesivas (Ctrl+Mayús+N y clic en la página).
- Deshacer el último comentario (Ctrl+Z) y aviso al cerrar con comentarios sin guardar (la pestaña muestra «•»).
- Archivo › Guardar con comentarios (Ctrl+S): el motor genera una actualización incremental, de modo que el contenido
  original queda intacto al inicio del archivo y los comentarios se agregan al final. Se respeta el permiso del autor
  para anotar.

## [0.2.0] — 2026-12-09

Versión final de la fase 2 (sin cambios funcionales respecto a beta.1).

### Cambiado
- SignPath Foundation no aprobó la postulación (2026-12-09). Se quitan las menciones a su firma en README, «Acerca de»
  y notas de publicación. Nuevo plan: Microsoft Store (MSIX) para la versión estable (ADR-0006).

## [0.2.0-beta.1] — 2026-12-09

Fase 2 (organizar páginas) completa. Desde esta versión, la 0.2 solo recibe correcciones.

Incluye todo lo de las alfas 17 a 22: extraer, reordenar, eliminar, girar, dividir, combinar, guardar copia,
organizar con miniaturas (arrastrar y soltar, insertar, deshacer), conservación de índice y datos del documento,
aviso de PDF protegidos por el autor, procesamiento por lotes y compresión de imágenes.

## [0.1.0-alpha.22] — 2026-12-08

### Añadido
- Herramientas › Comprimir PDF, con tres niveles (alta calidad 200 ppp, equilibrada 150 ppp, máxima reducción 100 ppp).
  Recomprime a JPEG las imágenes grandes dentro del motor aislado, con un codificador JPEG propio (sin códecs del sistema).
  No toca imágenes en blanco y negro, con transparencia, pequeñas ni compartidas entre páginas. Cada página modificada se
  compara visualmente con la original y, si cambia de aspecto, vuelve a su versión original. Antes de guardar muestra
  el tamaño antes y después; si no se reduce de forma útil, no guarda nada.
- Comprimir también disponible en Procesar varios archivos (nivel equilibrado).

## [0.1.0-alpha.21] — 2026-12-08

### Añadido
- Herramientas › Procesar varios archivos: girar, extraer, eliminar, dividir, combinar en uno o guardar una copia
  limpia para una lista de PDF. Cada archivo usa su propio motor aislado; los dañados, con contraseña o protegidos
  por su autor se omiten y quedan en el informe. Se puede detener entre archivos. Los resultados nunca reemplazan
  archivos existentes.

## [0.1.0-alpha.20] — 2026-12-08

### Corregido
- PDF protegidos por su autor (permisos que prohíben modificar o ensamblar, p. ej. manuales de fabricantes):
  en lugar de un error técnico al guardar, THOR PDF avisa al intentar organizar y explica la restricción.
  Lo mismo al combinar o insertar un PDF protegido. Se añade el código de error `AssemblyNotAllowed`.
- Organizar con miniaturas: las páginas insertadas desde otro PDF ahora muestran su miniatura (antes, una tarjeta).
- Si falla la generación, los PDF cargados para combinar se conservan y se puede reintentar.

## [0.1.0-alpha.19] — 2026-12-08

### Añadido
- Los archivos generados (extraer, reordenar, eliminar, girar, dividir, combinar, organizar) conservan el índice
  (marcadores) del documento abierto, apuntando a las páginas en su nueva posición, y sus datos (título, autor,
  asunto, palabras clave, aplicación de origen, fecha de creación). Las entradas de páginas eliminadas se quitan.
  Se escribe como actualización incremental verificada con PDFium; si algo no cuadra, se guarda sin índice.

## [0.1.0-alpha.18] — 2026-12-08

### Añadido
- Organizar páginas con miniaturas (Herramientas › Organizar páginas, botón en el panel «Páginas» o Ctrl+Mayús+O):
  arrastrar y soltar para reordenar, selección múltiple con Ctrl/Mayús, girar (Ctrl+L / Ctrl+R), eliminar (Supr),
  mover con Ctrl+← / Ctrl+→, insertar las páginas de otro PDF en cualquier posición y deshacer (Ctrl+Z).
  El resultado se guarda como archivo nuevo; el documento abierto no cambia.
- Hoja de ruta con el plan de versiones (`docs/hoja-de-ruta.md`) y épica de traductor local.

## [0.1.0-alpha.17] — 2026-12-08

### Añadido (fase 2: organizar páginas)
- Herramientas › Organizar páginas: extraer o reordenar, eliminar, girar de forma permanente y dividir cada N páginas.
- Herramientas › Organizar páginas › Combinar con otros PDF (se añaden al final, admite PDF con contraseña).
- Archivo › Guardar una copia (aplica el giro de la vista si lo hay).
- El documento nuevo se genera dentro del motor aislado (sin acceso a disco) y el broker lo guarda de forma atómica
  (temporal + renombrado) en el archivo que elige el usuario. El original nunca se modifica salvo que se elija explícitamente.
- Se respeta la restricción del autor: un PDF cifrado sin permiso de modificar ni ensamblar no se reorganiza.

### Limitaciones conocidas
- El archivo nuevo no conserva el índice (marcadores), la contraseña ni los formularios rellenables.

## [0.1.0-alpha.16] — 2026-12-08
- Al cambiar de vista (continua, una página, dos páginas) el zoom se ajusta al ancho automáticamente.
- PDFium fijado (chromium/8193) con hashes SHA-256 en `native/pdfium/pdfium.lock.json`.

## [0.1.0-alpha.15] — 2026-12-08

### Cambiado

- Interfaz más compacta: menú clásico (Archivo, Edición, Ver, Ir, Herramientas, Ayuda) con todas las funciones y sus atajos, y una barra de herramientas corta con íconos de Windows para lo frecuente (abrir, imprimir, panel, navegación, zoom, ajustar al ancho, modo de vista, buscar). Todos los íconos tienen descripción para lectores de pantalla.

### Corregido

- En «Dos páginas», página siguiente/anterior (Ctrl+AvPág / Ctrl+RePág y los botones) avanzaba de una en una y no cambiaba de par.

## [0.1.0-alpha.14] — 2026-12-08

### Añadido

- Modos de vista en la barra de herramientas: **Continua**, **Una página** (la rueda del ratón pasa de página al llegar al borde) y **Dos páginas** (pares lado a lado). Ajustar al ancho y a la página consideran la fila completa. Cada pestaña recuerda su modo.

Con esto se completan las funciones de lectura de la fase 1.

## [0.1.0-alpha.13] — 2026-12-08

### Corregido

- **Las páginas se dibujaban comprimidas al 75 % del ancho, con una franja negra a la derecha** (visible en las miniaturas) desde la alfa 7. Causa: código de formato de PDFium equivocado (2 = BGR de 3 bytes en lugar de 3 = BGRx de 4 bytes) al dibujar directamente en el búfer. Esto también desalineaba la selección de texto y su resaltado respecto de lo que se veía. Verificado con PDFium 156: 150 de 200 píxeles por fila con el valor erróneo, 200 de 200 con el correcto.

## [0.1.0-alpha.12] — 2026-12-08

### Corregido

- En algunos PDF (por ejemplo, material exportado desde presentaciones) el resaltado de la selección no coincidía con el texto copiado: se calculaba con FPDFText_CountRects, que puede usar otra numeración de caracteres. Ahora el resaltado se construye con las cajas de los mismos caracteres que forman el texto, unidas por línea. Algoritmo validado con PDFium 156 sobre PDF de prueba con acentos y negrita simulada.

## [0.1.0-alpha.11] — 2026-12-08

### Añadido

- Ícono de la aplicación: martillo nórdico sobre documento azul, aportado por Francisco Caudillo Fuentes (16 a 256 píxeles).

### Corregido

- Ctrl+C no copiaba la selección cuando el foco del teclado había quedado en otro control (por ejemplo, el número de página): el portapapeles conservaba lo anterior. Al pulsar sobre una página, el foco pasa al visor.
- El botón «Copiar» (antes «Copiar texto») copia la selección si existe; sin selección, el texto de la página.

## [0.1.0-alpha.10] — 2026-12-08

### Corregido

- El texto copiado no coincidía con la selección resaltada (por ejemplo «Master RTX 40» en vez de «Master RTX 4090 D-RGB»). El texto ahora se arma carácter a carácter con los mismos índices que el resaltado, y Ctrl+C espera a que termine el último cálculo de la selección.

## [0.1.0-alpha.9] — 2026-12-08

### Añadido

- Selección de texto arrastrando con el ratón sobre la página, resaltada en azul; Ctrl+C copia y Esc quita la selección. Funciona con la vista girada.
- Enlaces: los internos saltan a su página; los externos (http, https, mailto) solo se abren tras confirmar viendo la dirección completa y el sitio; cualquier otro esquema y las acciones de lanzamiento o a otros documentos se bloquean.
- Panel «Adjuntos»: lista de archivos incrustados con su tamaño y «Guardar como…». THOR PDF nunca los abre; los tipos ejecutables o con macros piden confirmación y el nombre se limpia de rutas.
- 9 casos de prueba nuevos (53 en total).

### Cambiado

- Compilación y publicación automáticas en GitHub Actions; cada versión nueva aparece en Releases.

## [0.1.0-alpha.8] — 2026-12-08

### Corregido

- La alfa 7 no abría documentos con el Control de aplicaciones inteligentes activo: bloqueaba `ThorPdf.Sandbox.dll` (0x800711C7). Causa: la precompilación ReadyToRun genera DLL con código nativo, que Windows exige firmadas. ReadyToRun queda desactivado hasta tener firma (ADR-0005). Se mantienen las demás mejoras de rendimiento de la alfa 7. *Corrección posterior: la causa era otra. La alfa 8 se bloqueó también sin ReadyToRun; el motivo es la falta de firma y de reputación (ADR-0005).*

## [0.1.0-alpha.7] — 2026-12-08

### Rendimiento

- El motor dibuja cada página directamente en el búfer del mensaje (FPDFBitmap_CreateEx) y el broker crea la imagen desde ese mismo búfer. Antes una página se copiaba 5 o 6 veces (hasta ~35 MB por página en pantallas 4K); ahora 2.
- Las páginas visibles tienen prioridad: las miniaturas esperan a que no haya páginas principales pendientes.
- Caché de hasta 256 MB con las páginas que salen de pantalla: volver a ellas es inmediato.
- Aplicación y motor precompilados (ReadyToRun): arranque más rápido de cada motor.
- La apertura de documentos grandes reserva memoria de una vez en lugar de crecer por duplicación.

### Añadido

- La barra de estado muestra el tiempo de apertura desglosado (lectura, motor, análisis) y cuándo se vio la primera página, con su tamaño en píxeles.
- 3 casos de prueba nuevos del formato de mapa de bits (44 en total).

## [0.1.0-alpha.6] — 2026-12-08

### Añadido

- Ventana **Acerca de** (F1) con autor, versión, licencia, avisos de terceros y nota de firma de SignPath.
- Autor y copyright en las propiedades de los archivos: Francisco Caudillo Fuentes.
- Política de firma de código (`docs/politica-de-firma.md`) para postular al programa de SignPath Foundation.

## [0.1.0-alpha.5] — 2026-12-08

### Añadido

- Búsqueda de texto en todo el documento con resaltado, coincidencia actual destacada, navegación con F3 / Mayús+F3 y opción de mayúsculas. La búsqueda corre página a página sin bloquear la interfaz.
- Panel lateral (F4) con miniaturas de páginas y el índice del documento (marcadores). Las acciones de los marcadores solo se leen para saber a qué página apuntan; nunca se ejecutan.
- Rotación de la vista (Ctrl+R, Ctrl+Mayús+R); también gira miniaturas y resaltados.
- Ventana de propiedades (Ctrl+D): metadatos, versión PDF, cifrado, restricciones declaradas (indicadas como de cortesía) y número de adjuntos.
- Impresión (Ctrl+P) con todas las páginas, la actual o un intervalo, ajuste al papel y giro automático. Se rasteriza a 300 ppp en el motor aislado.
- 11 casos de prueba nuevos para los mensajes de índice, propiedades y búsqueda (41 en total).

### Cambiado

- Ajustar al ancho y a la página tienen en cuenta la rotación.

## [0.1.0-alpha.4] — 2026-12-08

### Corregido

- El motor terminaba con 0xC0000142 en todas las configuraciones (diagnóstico de la alfa 3). Causa: el motor era un programa de consola y Windows necesitaba crear `conhost.exe`, que el Job Object (1 proceso) y la prohibición de procesos hijo impiden. El motor ahora es una aplicación sin consola (`WinExe`) y se lanza con `DETACHED_PROCESS`.

### Añadido

- Diagnóstico con un paso 0 sin ninguna restricción y Job Object y procesos hijo como capas separadas.

## [0.1.0-alpha.3] — 2026-12-08

### Corregido

- El motor aislado se cerraba al iniciar ("El motor de render terminó al iniciar"). Causas probables corregidas: el permiso de lectura del contenedor no llegaba a los archivos ya existentes de la carpeta (ahora se aplica a cada archivo) y la comprobación estricta de handles, incompatible con el runtime de .NET (retirada).
- El empaquetado ZIP fallaba en Windows Sandbox porque el módulo `Compress-Archive` no cargaba; ahora se usa .NET directamente.

### Añadido

- Panel Seguridad → **Diagnóstico**: arranca el motor con cinco combinaciones de aislamiento para identificar cuál lo impide, y **Copiar informe**.
- Los errores del motor indican su código de salida explicado.

## [0.1.0-alpha.2] — 2026-12-08

### Corregido

- Error "Object reference not set to an instance of an object" informado al ejecutar la alfa 1 en Windows Sandbox. Se protegieron los accesos a las pestañas y la barra de herramientas antes de que la ventana termine de crearse, y se reescribió el salto de página sin `BringIndexIntoViewPublic`.
- Una pestaña cerrada mientras se dibujaba una página ya no puede provocar un error.

### Cambiado

- Los errores muestran el detalle técnico completo con un botón **Copiar detalle**, para poder informarlos con precisión. Nada se envía fuera del equipo.
- Los errores al abrir un documento se muestran al usuario en lugar de perderse.

## [0.1.0-alpha.1] — 2026-12-07

### Añadido

- Estructura del repositorio, compilación reproducible con `build.ps1`, CI en Windows.
- Protocolo IPC binario con límites y validación estricta (`ThorPdf.Core`), con 30 casos de prueba automatizados.
- Motor de render con PDFium (sin V8) en proceso separado.
- Aislamiento del motor: AppContainer sin capacidades, Job Object, sin procesos hijo, mitigaciones de proceso.
- Autoprueba del aislamiento en el panel Seguridad.
- Visor WPF con tema Fluent claro/oscuro: pestañas, desplazamiento continuo, zoom, ajustes, navegación por página, pantalla completa, PDF con contraseña, copiar texto de página, arrastrar y soltar.
- Versión portable en ZIP con hash SHA-256.

### Pendiente de verificar

- Compilación y todas las pruebas en Windows 11 (no ejecutadas aún).
