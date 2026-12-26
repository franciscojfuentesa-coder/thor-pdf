# 1.3.9-beta.7: Office con contraseña, la pregunta de Word y deshacer en cuadros de texto

Fecha: 2026-12-26. Rama `claude/windows-1.3.9`, a partir de la beta.6. **Sin fusionar ni publicar.** Corrige lo que Francisco observó al probar a mano la beta.6; lo demás sigue como en [resultados-1.3.9-beta6.md](resultados-1.3.9-beta6.md).

## Compilación

[La de la beta.7](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51883232859): **1.108 de 1.108 pruebas** (lógica 439, motor 321, ventana 348), cinco más que en la beta.6. Sin vulnerabilidades conocidas en los paquetes NuGet ni en los 28 componentes que revisa Grype.
El portable pesa 137.872.654 bytes; SHA-256 `244d5f86467d8f20a0953d14d17878d7160a01d07c7f516eac0094361be1b693`.

**El paquete para el canal privado** sale de [otra compilación](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51897596000), también con 1.108 de 1.108 y sin vulnerabilidades conocidas. El programa y los motores son los mismos; cambian el empaquetado y tres archivos de pruebas.

| | |
|---|---|
| Archivo | `THOR-PDF-1.3.9-beta.7-store-1.3.7.0.msix`, 138.972.105 bytes |
| Interna y visible | `1.3.7.0` y `1.3.9-beta.7` |
| SHA-256 | `81647ca120c921131933f076946369cf9560bd4607e802498fcb8a923dd1085e` |

**Observación abierta:** antes de esa compilación, `TheMode_IsAsked_AndRemembered` (la pregunta de modalidad al exportar a Word) se quedó detenida en dos de cuatro, con el mismo programa. La prueba no terminaba de cerrar porque un temporizador suyo
seguía vivo. Ya no puede pasar eso, pero **no se supo qué falló antes**: pasó en la siguiente sin mostrar un error. La causa se encontró en la [beta.8](resultados-1.3.9-beta8.md#3-las-pruebas-intermitentes).

## Lo observado

| Qué se observó | Causa | Cómo quedó | Comprobado |
|---|---|---|---|
| Un Word con contraseña mostraba un error técnico | THOR le pide a Office que falle en vez de preguntar la contraseña, pero trataba esa respuesta como una falla desconocida | Un aviso dice que tiene contraseña, qué hacer y que el original no cambió. El detalle, solo con «Copiar detalle». No se ofrece LibreOffice, que tampoco podría | Con archivos ficticios. Falta con Office de verdad |
| La pregunta de Word quedaba debajo | Se la traía adelante una sola vez: si algo la volvía a tapar, ahí quedaba. Y si no se sabía qué Word abrió THOR (Windows puede tener uno preparado de antes), no se la buscaba | Se revisa varias veces por segundo y se la sube si THOR la tapa, sin quitar el teclado. Si no se sabe cuál es, se traen solo las preguntas nuevas, y no se cierra nada | Con la pregunta de otro programa. Falta con Office de verdad. **No se sabe cuál de las dos causas ocurría en el equipo de Francisco** |
| Ctrl+Z y Ctrl+Y no hacían nada en un cuadro guardado | Hacer clic en un comentario no llevaba el teclado al documento: si estaba en el número de página o en la búsqueda, los recibía esa casilla. Al editar el cuadro, un Ctrl+Z de más lo dejaba vacío | El clic y la edición llevan el teclado al documento, y el cuadro vuelve hasta lo que tenía | Doble clic, escribir, Ctrl+Z y Ctrl+Y, dentro y después, simulados sobre la ventana real. El cuadro no se mueve |
| No aparecía la calidad al exportar a JPEG | **No es una falla de la 1.3.9.** Tiene calidad de 40 a 100, que aparece al elegir JPEG, y resoluciones de 72, 150, 300, 600 u otra. La ventana de la captura, con tres resoluciones y sin calidad, es la de la 1.3.8 y anteriores | Sin cambios en el código. La guía pide ahora confirmar la versión | Lectura del código y de la captura |

Los `.doc` y `.xls` antiguos con contraseña se reconocen por la respuesta de Word o Excel, así que hay que tener ese programa. Con LibreOffice, y con los `.odt`, `.ods` y `.odp`, sigue el mensaje general, que menciona la contraseña como causa posible.

## Resultado de las pruebas manuales

Francisco, 2026-12-26, en su equipo con Windows 11 y Office 2021, con el paquete instalado desde el canal privado de la Store.

| Qué | Resultado |
|---|---|
| Aviso de Word con contraseña (1) | Aprobada |
| **Ventana de Word delante de THOR (2)** | **Fallida:** sigue detrás |
| **Al volver a THOR, la ventana pasa adelante (3)** | **Fallida:** no pasa. Cancelar desde THOR sí funciona |
| Ctrl+Z y Ctrl+Y al editar un cuadro guardado (4) | Aprobada |
| **Ctrl+Z y Ctrl+Y después de «Guardar cambios» (5)** | **Fallida** |
| JPEG con calidad (6) | Aprobada |
| Paquete de la Store en el equipo real, y autoprueba de aislamiento 6 de 6 | Aprobada |
| Preferencias e historial al actualizar | Aprobada |
| Campos de números | Aprobada |
| Compresión y aviso de tamaño no alcanzado | Aprobada |
| Impresión por páginas y con comentarios | Aprobada |
| OCR de algunas páginas y cancelar | Aprobada |
| No copiar, al exportar a Excel | Aprobada |
| PDF desde imágenes, con giro y márgenes | Aprobada |
| Traducción con columnas y cifras | Aprobada |

Las tres fallidas se corrigen en la [beta.8](resultados-1.3.9-beta8.md).

## Pruebas manuales

**En el equipo de Francisco, el portable no arranca** (2026-12-26): el Control inteligente de aplicaciones bloquea `ThorPdf.Worker.dll` porque no tiene firma (evento 3077, `0x800711C7`, directiva `VerifiedAndReputableDesktop`). En Windows Sandbox funciona. No es una falla
de la beta ni se desactiva ninguna protección: se prueba con el paquete del [canal privado de la Store](../distribucion-privada.md).

**Antes de empezar:** mire **Acerca de**: debe decir `1.3.9-beta.7`. Si también abre un portable en el mismo equipo, cierre el otro: pueden estar abiertos los dos a la vez.

Reemplazan a la 3, 6, 15 y 20 de la beta.6. Las otras 16 de esa lista no cambian.

| # | Dónde | Qué hacer | Qué debería ver |
|---|---|---|---|
| 1 | Windows 11, Word | Convierta a PDF un Word con contraseña | «No se pudo convertir: el archivo tiene contraseña», sin texto técnico. El original sigue igual y no se crea un PDF |
| 2 | Windows 11, Word | Exporte un PDF a Word y no toque nada | La ventana de Word con el botón Aceptar queda delante de THOR |
| 3 | Windows 11, Word | Con esa ventana abierta, haga clic en THOR | La ventana de Word vuelve a quedar encima. «Cancelar» de THOR sigue funcionando |
| 4 | Windows 11 | Haga clic en el número de página. Después, doble clic en un cuadro ya guardado, escriba algo y pulse Ctrl+Z y Ctrl+Y | Vuelve el texto que tenía, sin quedar vacío, y se repite |
| 5 | Windows 11 | Pulse «Guardar cambios» y después Ctrl+Z y Ctrl+Y en la página | El texto vuelve y se repite. El cuadro no se mueve |
| 6 | Windows 11 | Exporte páginas como imágenes, elija **JPEG** y compare calidad 60 y 95 | Aparece «Calidad». El de 60 pesa menos y los dos miden lo mismo |
