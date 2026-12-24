# Validación final de la 1.3.1 (rc.1)

Medido en la máquina de compilación (Windows, GitHub Actions) el 2026-12-23. «Antes» es la beta 3.

## Recuperación

| Comprobación | Antes | Ahora |
|---|---|---|
| Texto, varias líneas, casilla, lista, desplegable y opciones: caída del motor, reabrir, guardar y abrir el archivo | Bien | Bien, con prueba automática |
| Valor escrito mientras el motor caía, o en un campo del que no se había salido | Se perdía | Se recupera |
| Campo con largo máximo que recorta el texto | No contaba como cambio sin guardar | Cuenta, se muestra lo que quedó y se recupera |
| Ediciones de texto con letras nuevas hasta perder la protección | 64 | La fuente que comparten se cuenta una vez |
| OCR de un PDF de 83 MB | Quedaba sin protección, sin aviso | Protegido: conserva 84 KB. Reabrirlo tarda 0,3 s |
| Pasar el límite | No se avisaba hasta la caída | Aviso con «Guardar», y la memoria se libera |

## Tamaño al guardar

PDFium vuelve a escribir todas las imágenes al guardar después de cambiar el texto de una página.

| Un párrafo editado en | Antes | Ahora |
|---|---|---|
| 83 MB | 166 MB, 0,3 s | 83 MB, 0,3 s |
| 288 MB | **Error: no se podía guardar** | 287 MB, 0,9 s |

Con firma digital o contraseña se mantiene el guardado anterior: el original queda intacto al principio y el archivo sí crece.

## Memoria

Ocho pestañas; 40 MB de imágenes agregadas en cada una, sin guardar. Memoria privada de la ventana.

| Momento | Registro | Aumento de la ventana | Con protección |
|---|---|---|---|
| Sin cambios | 0 | — | 8 |
| 1 pestaña con cambios | 40 MB | +36 MB | 8 |
| 4 | 160 MB | +114 MB | 8 |
| 6 | 240 MB | +187 MB | 8 |
| 7 | 240 MB | +181 MB | 7 (una avisa) |
| 8 | 240 MB | +194 MB | 6 (dos avisan) |
| 3 guardadas y las demás cerradas | 0 | por debajo del inicio | — |

Solo con el límite de 64 MB por documento, diez pestañas podían llegar a 640 MB. Por eso se agregó uno común de 256 MB; al pasarlo cede el
documento que más ocupa, no el último que se tocó.

## Tesseract 5.5.3 y 5.5.6

12 páginas con ruido y leve inclinación, en español e inglés.

| | 5.5.3 | 5.5.6 |
|---|---|---|
| Palabras | 760 | 760 |
| Letras correctas | 99,63 % | 99,63 % |
| Tiempo | 2,5 s | 2,6 s |
| Memoria máxima del motor | 301 MB | 301 MB |
| Avisos de Grype | 3 medios | 0 |

El OCR también se probó con la carpeta tal como se publica (19 bibliotecas, sin libcurl ni libarchive).
