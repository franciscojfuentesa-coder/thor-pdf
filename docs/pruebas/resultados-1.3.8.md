# 1.3.8: resultados de las betas

Fecha: 2026-12-25. Rama `claude/windows-1.3.8`, creada desde la última compilación satisfactoria de la 1.3.7. **Sin fusionar ni publicar: falta la revisión de Francisco.** Criterios:
[criterios-1.3.6-a-1.4.0.md](../criterios-1.3.6-a-1.4.0.md).

## Compilación

@@COMPILACION@@

## Los 20 puntos

«Verificado» quiere decir que una prueba automática lo comprueba en Windows, con la ventana y el motor de verdad. **Ninguno está validado a mano todavía.**

| ID | Mejora | Beta | Estado | Cómo quedó |
|---|---|---|---|---|
| T36 | Páginas en blanco y duplicadas | 1 | @@ | Antes, después o al final; del tamaño de la elegida o de un formato. Los campos y comentarios de una copia no quedan unidos a los del original |
| T37 | Copiar páginas entre pestañas | 1 | @@ | Desde un botón o con Ctrl+C y Ctrl+V. Entran con sus cambios sin guardar y como se ven, también giradas. Un PDF que no lo permite se rechaza |
| T38 | Varias páginas a la vez, y deshacer | 1 | @@ | Ctrl, Mayús o «Elegir». Cada paso se deshace y se rehace, con lo que estaba elegido |
| T39 | Recortar y cambiar el tamaño | 1 | @@ | Son opciones separadas. Oficio mide 216 × 330 mm exactos. El aviso dice que recortar no elimina datos |
| T40 | Pares e impares | 1 | @@ | En la ventana de miniaturas y dentro de un intervalo |
| T41 | Dividir por tamaño | 1 | @@ | Se mide cada archivo ya generado. Avisa qué página supera sola el máximo |
| T42 | Dividir según el índice | 1 | @@ | Con nivel. Los destinos repetidos no crean archivos vacíos; la portada sin título queda en «Comienzo» |
| T43 | Intercalar | 1 | @@ | Con el segundo al revés si hace falta. Las páginas que sobran se conservan |

## Pruebas manuales pendientes

Con documentos ficticios. Conviene hacerlas después de las de la 1.3.7.

| # | Dónde | Qué hacer | Qué debería ver |
|---|---|---|---|
| 1 | Windows 11 | Organizar › Organizar con miniaturas. Elija dos páginas con Ctrl+clic y pulse Ctrl+D; después Ctrl+Z y Ctrl+Y | Aparecen dos copias, se van y vuelven, con lo mismo elegido |
| 2 | Windows 11 | Recorte 20 mm a la izquierda de una página, cambie otra a oficio y guarde como PDF nuevo | La miniatura muestra el recorte. El archivo nuevo se ve igual, y el original no cambió |
| 3 | Edge | Abra en Edge el PDF del punto 2 | Mismos tamaños y recorte |
| 4 | Windows 11 | Con dos documentos abiertos, copie páginas de uno (Ctrl+C) y péguelas en el otro (Ctrl+V) | Entran donde se eligió. El primer documento no cambia |
| 5 | Windows 11 | Divida un PDF grande por tamaño, y pulse Esc a mitad de camino en un segundo intento | Archivos bajo el máximo. Al cancelar dice cuántos quedaron |
| 6 | Windows 11 | Intercale un escaneo de anversos con uno de reversos | Las páginas quedan alternadas |
