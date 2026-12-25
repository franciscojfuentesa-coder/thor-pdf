# 1.3.9-beta.6: observaciones manuales, compresión, avance e impresión

Fecha: 2026-12-25. Rama `claude/windows-1.3.9`, a partir de la beta.5. **Sin fusionar ni publicar.** Lo anterior de la 1.3.9 está en [resultados-1.3.9.md](resultados-1.3.9.md).

## Compilación

En curso.

## Qué versión se probó a mano

Francisco ejecutó **53 de 53 pruebas** sobre la compilación acumulativa **1.3.8-beta.3**, que incluye la 1.3.7: 45 aprobadas, 7 aprobadas con observaciones y 1 fallida. El informe no dice cuál fue la fallida, así que aquí todas figuran como incidencias. **Esos resultados son de esa compilación.** Nada de la 1.3.9, ni
de esta beta, está validado a mano todavía.

## Incidencias

| # | Qué se observó en la 1.3.8-beta.3 | Dónde se resolvió | Cómo quedó |
|---|---|---|---|
| 1 | La pregunta de Word quedaba escondida detrás de THOR | **beta.6** | Pasa adelante y THOR dice que está esperando. Contestarla no consume el tiempo máximo. Con Office de verdad, a mano |
| 2 | Máxima reducción pesaba más que Equilibrada | **beta.6** | Se prueban todas las calidades permitidas y queda la más liviana de cada foto |
| 3 | Pedir 1 MB o 5 MB daba el mismo archivo | **beta.6** | Se busca foto por foto hasta caber |
| 4 | No se notaba que el tamaño pedido no se logró | **beta.6** | Aviso aparte antes de guardar, con tres opciones |
| 5 | 12 páginas quedaban sin comprimir | **beta.6** | Solo se devuelve la foto que cambia demasiado, no la página |
| 6 | El campo de recorte mostraba solo el último dígito | **beta.6** | Corregido ahí, en la barra de página y en los demás campos de números |
| 7 | Textos verticales metidos entre párrafos, en Word | beta.5 y **beta.6** | Los girados ya iban aparte en la beta.5. Faltaban los escritos letra debajo de letra: corregidos ahora |
| 8 | Poca fidelidad en documentos complejos, e imágenes de páginas mixtas | beta.5 | Tres modalidades. 98 de 98 imágenes en un documento ficticio de 46 páginas. Sigue sin ser idéntico a Office |
| 9 | Fechas y porcentajes como texto en Excel | beta.5 | Quedan como fecha y porcentaje. Con año de dos cifras o lectura doble siguen como texto, a propósito |
| 10 | Columnas vacías, miles y formatos chilenos | beta.5 | Cada celda en su lugar; `$1.250.000` suma como número |
| 11 | Códigos con ceros iniciales | beta.5 | `001234` y los RUT, como texto |
| 12 | Texto tapado que volvía al convertir (1.3.6) | beta.5 | Se mantiene. La prueba cubre ahora once maneras de quitar o tapar |
| 13 | Imprimir páginas sueltas, pares, solo con comentarios, y un resumen | **beta.6** | Ventana de impresión con vista previa |
| 14 | Respuestas y estados en Edge | Sin cambio | Ver «Edge» |

**Pendientes:** los tiempos de Office de verdad no se pueden medir en GitHub, y la mayor parte la ocupa el conversor de Word, que THOR no puede acelerar. El mensaje de Word antes de convertir un PDF no se puede evitar desde fuera: se quita con
la casilla del propio Word.

## Compresión: causas

1. Una sola foto que cambiaba demasiado devolvía la **página entera** a como estaba.
2. Las fotos repetidas y las que tienen transparencia nunca se achicaban.
3. Cada perfil probaba una sola calidad, aunque otra más alta diera un archivo menor para esa foto.
4. Los perfiles y el modo por tamaño usaban reglas distintas, y este hacía a lo más tres intentos con el archivo completo.

Ahora cada foto se prueba con todas las calidades que permite lo pedido y se queda con la más liviana que se ve bien. La protección de apariencia sigue, foto por foto. No se convierten páginas en fotos.

Presentación **ficticia** de 46 láminas, 21.552.738 bytes, con fotos repetidas, transparencias y fotos ya comprimidas:

| Pedido | beta.5 | beta.6 | Diferencia |
|---|---|---|---|
| Alta calidad | 16.899.084 | 11.418.709 | −32 % |
| Equilibrada | 14.371.367 | 4.280.819 | −70 % |
| Máxima reducción | 12.177.895 | 1.045.228 | −91 % |
| Menos de 5 MB, hasta 100 ppp | 12.177.895, no cabe | 4.052.479, cabe | |
| Menos de 1 MB, hasta 100 ppp | 12.177.895, no cabe | 1.045.228, cabe | |
| 150 ppp, calidad 80 | 14.922.440 | 4.745.347 | −68 % |
| 50 ppp, calidad 20 | 11.582.210 | 228.041 | −98 % |
| 600 ppp, calidad 95 | 20.007.129 | 14.941.099 | −25 % |
| Páginas devueltas enteras | 6 | 0 | |
| Tiempo por perfil | 2,5 a 5,8 s | 4,4 a 9,2 s | Más lento: prueba más calidades |

Revisado: qpdf sin errores, texto idéntico página por página. El documento se armó con las situaciones que fallaban; **uno real bajará menos**. El de 46 páginas de Francisco no está aquí, así que no hay cifras de él.

## Avance de los trabajos

Un solo componente, abajo a la izquierda. El porcentaje sale de páginas o partes terminadas; si no se conocen, la barra solo se mueve. El tiempo restante aparece cuando el ritmo es parejo. Durante la espera de Office lo dice en vez de simular avance.

## Impresión

`8,11` · `1-5` · `1-5,8,11`, actual, con comentarios, pares o impares, y resumen. Un PDF que no permite imprimir no se imprime; uno que solo permite baja calidad sale a 150 ppp.

## Edge

THOR guarda las respuestas y los estados como lo define el formato PDF, y así los muestran Acrobat, Foxit, PDF-XChange y SumatraPDF, según las pruebas de Francisco en la 1.3.8-beta.3. No se encontró documentación de Microsoft que diga que Edge
agrupa respuestas o muestra estados. Lo más probable es que sea un límite del lector. **No se cambió nada.** No se pudo probar en Edge desde aquí.

## Privacidad y seguridad

- Once maneras de quitar o tapar un dato (corregirlo, eliminar la página, ocultarlo, limpiarlo, dejarlo en los datos del documento, taparlo con negro, blanco o una foto, blanco sobre blanco, capa apagada y fuera de la hoja):
  no aparece en Word (tres modalidades), Excel (por página y como imagen), PowerPoint ni texto. El texto invisible se comprueba aparte, en la lectura de la página que usan todas.
- Ninguna dependencia, permiso, conexión ni registro nuevo. El motor sigue aislado.
- Análisis de vulnerabilidades: en la compilación, en curso.

## Rendimiento

Medición en curso: 1.3.6, 1.3.8, beta.5 y beta.6, alternadas en la misma máquina.

## Android

Lo compartido (compresión, lectura de páginas y permisos de impresión) se llevó a la rama experimental. Compilación en curso.

## Pruebas manuales pendientes

Solo lo nuevo, lo que falló y lo que cambió. No repite ninguna de las 53 aprobadas, salvo donde esta beta tocó esa parte. Con documentos ficticios o suyos, sin subirlos.

| # | Dónde | Qué hacer | Qué debería ver | Por qué está |
|---|---|---|---|---|
| **Números** | | | | |
| 1 | Windows 11 | Organizar › Recortar: escriba 20,5 en los cuatro campos | Se lee «20,5» completo, con la «×» al lado | Observación |
| 2 | Windows 11 | Haga clic en el número de página de abajo y escriba 46 | Se lee el número | Su captura |
| **Office 2021** | | | | |
| 3 | Windows 11 | Convierta un PDF a Word y **no toque nada** | La pregunta de Word aparece delante. Abajo, THOR dice que espera su respuesta | Observación |
| 4 | Windows 11 | Repita y pulse Cancelar en THOR con la pregunta abierta | Se cierra. No queda ningún Word a medias | Nuevo |
| 5 | Windows 11 | Con un documento suyo abierto en Word y una presentación en PowerPoint, convierta otros dos | Los suyos siguen abiertos | Corregido en la 1.3.9 |
| 6 | Windows 11 | Convierta a PDF un Word con contraseña | Avisa, no queda esperando | Nuevo en la 1.3.9 |
| **Compresión y avance** | | | | |
| 7 | Windows 11 | El Scrum Master con los tres niveles. Anote los bytes | Máxima no pesa más que Equilibrada, ni esta más que Alta | Observación |
| 8 | Windows 11 | El mismo, menos de 1 MB | Si no cabe: aviso con las cuatro cifras y tres botones | Observación |
| 9 | Windows 11 | Compare al 200 % y guarde. Ábralo en Edge y Adobe | Las fotos se ven bien, también las que tienen fondo transparente | Cambió el motor |
| 10 | Windows 11 | Mire abajo a la izquierda mientras comprime, y cancele una vez | Página, porcentaje y tiempo. Al cancelar no queda archivo | Nuevo |
| **Word y Excel sin Office** | | | | |
| 11 | Sandbox | El documento que tenía textos verticales, a Word «equilibrada». Ábralo en Word 2021 | Los textos verticales van aparte y los párrafos, completos | Observación |
| 12 | Sandbox | La planilla financiera de tres páginas, a Excel | Fechas y porcentajes se ordenan y suman. Sin columnas vacías | Observación |
| **Impresión** | | | | |
| 13 | Con impresora o PDF-XChange Lite | Imprima `1-5,8,11` | La vista previa y lo impreso son esas siete páginas | Nuevo |
| 14 | Lo mismo | Solo páginas con comentarios, con el resumen | Esas páginas y, al final, el texto de los comentarios | Nuevo |
| **Lo demás de la 1.3.9** | | | | |
| 15 | Windows 11 | Doble clic en un cuadro de texto ya guardado, cámbielo, Ctrl+Z y Ctrl+Y | Cambia, vuelve y se repite sin moverse | Nuevo en la 1.3.9 |
| 16 | Windows 11 | OCR de las páginas `1,3` de un escaneo; cancele un segundo intento | Palabras y tamaños antes de agregar | Nuevo en la 1.3.9 |
| 17 | Windows 11 | Traduzca una página con dos columnas y montos | Frases enteras y los mismos montos | Nuevo en la 1.3.9 |
| 18 | Windows 11 | Convierta a Excel un PDF que no permite copiar | No lo convierte y explica por qué | Nuevo en la 1.3.9 |
| 19 | Edge | Un PDF hecho con imágenes: una girada, hoja oficio, margen 20 mm | Igual que en la vista previa | Nuevo en la 1.3.9 |
| 20 | Windows 11 | Exporte tres páginas a JPEG con calidad 60 y con 95 | El de 60 pesa menos; los dos miden lo mismo | Nuevo en la 1.3.9 |
