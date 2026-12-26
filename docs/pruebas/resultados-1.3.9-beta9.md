# 1.3.9-beta.9: rectángulos que quedaban en la página, y compilación por fases

Fecha: 2026-12-26. Rama `claude/windows-1.3.9`, a partir de la beta.8. **Sin fusionar ni publicar.** Corrige la falla que Francisco encontró en la [beta.8](resultados-1.3.9-beta8.md#resultado-de-las-pruebas-manuales).

## Compilación

[Compilación de GitHub](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51989768734), commit `93433bd`: **1.152 de 1.152 pruebas** (439 de lógica, 324 del motor y 389 de la ventana), más la autoprueba de aislamiento con el motor del paquete. Ninguna fallida ni omitida.

Sin vulnerabilidades conocidas en los paquetes de NuGet ni en los componentes de la SBOM (Grype, base del 2026-12-26).

| | Portable | Paquete de la Store |
|---|---|---|
| Descarga, con sesión de GitHub | [thor-pdf-portable](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51989768734/artifacts/17929251949) | [thor-pdf-store](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51989768734/artifacts/17929282150) |
| Archivo que va adentro | `THOR-PDF-1.3.9-beta.9-win-x64-portable.zip` | `THOR-PDF-1.3.9-beta.9-store-1.3.9.0.msix`, 138.979.622 bytes |
| SHA-256 de ese archivo | `f4555a97ec4f3fc030e974a6d3c357bad9bcd45df3000b3c140747e85f6e9b54` | `2d0755eb2f49b1f4dad647a18cf0ddaa0148cebb2d695d2150ccd19cce1bf6df` |
| Interna y visible | — | `1.3.9.0` y `1.3.9-beta.9` |
| Firma | Sin firma | Sin firma: la pone Microsoft. Identidad, editor y capacidad, los mismos de la beta.8 |

El ZIP se descomprimió en GitHub y se abrió con él un PDF ficticio: 1,8 segundos hasta mostrarlo.

## 1. Los rectángulos azules

**Causa, confirmada en Windows.** Mientras se arrastra, THOR muestra un rectángulo provisional. Al soltar, lo quitaba y después liberaba el ratón, pero todavía no había anotado que el arrastre terminó. Windows avisa en ese mismo instante dónde está el cursor; THOR lo tomaba por otro
movimiento, empezaba un arrastre nuevo y ponía **otro** rectángulo. Enseguida olvidaba cuál era, y ya nadie podía quitarlo.

Se comprobó con el programa de la beta.8 y las pruebas nuevas: la pila de llamadas va de `MoveEnd` a `ReleaseMouseCapture`, `Page_MouseMove` y `MoveBegin`.

| Lo que se veía | Por qué |
|---|---|
| Quedaba al mover, y podían ser varios | Uno por cada arrastre |
| Ctrl+Z no lo quitaba | Ctrl+Z deshace cambios del documento, y el rectángulo no es uno |
| Esc no lo quitaba | THOR ya no sabía cuál era |
| Se corría con el zoom | Estaba puesto en píxeles de la pantalla |
| Desaparecía al reabrir | Nunca estuvo en el PDF |

**Solución.** Todo lo que se arrastra sobre la página pasa por un mismo lugar (`MainWindow.Gestures.cs`), con un orden fijo: primero olvidar el arrastre, después quitar la figura y al final liberar el ratón. No se recarga el PDF ni se vuelve a dibujar la página.

Se cancela, y no deja nada, al: perder el ratón, pulsar Esc, deshacer o rehacer, cambiar el zoom, girar, cambiar de herramienta, de página o de pestaña, y cerrar.

**Otras herramientas revisadas**

| Herramienta | Qué se encontró |
|---|---|
| Notas, dibujos y sellos al moverlos | La misma falla: usan el mismo mecanismo |
| Dibujar rectángulos, líneas, campos u ocultaciones | Si se interrumpía, la figura quedaba y el dibujo seguía al volver a mover |
| Mover un párrafo | Esc no lo cancelaba |
| Mover una imagen | Podía quedar corrida en la pantalla si Windows quitaba el ratón |

## 2. Ctrl+Z y Ctrl+Y

Con el ratón y el teclado de Windows, en una página liviana y en una pesada (20.000 figuras). Tras cada paso se comparan el PDF, los píxeles de la página y las figuras provisionales de la ventana.

| Paso | Hacer | Deshacer | Rehacer |
|---|---|---|---|
| Crear el cuadro | Bien | Bien | Bien |
| Cambiar el texto | Bien | Bien | Bien |
| Mover | Bien | Bien | Bien |
| Cambiar el tamaño | Bien | Bien | Bien |
| Eliminar | Bien | Bien | Bien |
| Todo seguido, hacia atrás y hacia adelante | — | Bien | Bien |
| Todo seguido, sin esperar a ver cada uno | — | Bien | Bien |

Se conservan posición, tamaño y formato; no hay cuadros repetidos. En el PDF guardado queda solo el cuadro. La ventana nunca tardó más de 0,2 s en responder.

**Un detalle medido:** al deshacer un cambio de tamaño, unos pocos puntos del borde de las letras pueden quedar con una diferencia de 1 en 255. Es redondeo y no se ve. La prueba acepta hasta 8; el rectángulo que quedaba cambia más de 30.

**Pruebas nuevas:** 27 casos en `TextBoxGestureTests`. Con el programa de la beta.8 fallan todos los movimientos y la secuencia completa; las interrupciones se probaron ahí solo en parte, porque la primera falla dejaba pegadas a las siguientes. Con la beta.9 pasan las 27.

| Prueba | Casos |
|---|---|
| Mover un cuadro varias veces, también sin dejar de mover la mano al soltar | 3 |
| Interrumpir un movimiento: Esc, Ctrl+Z, zoom, rueda, giro, herramienta, página, pestaña, cierre y ratón perdido | 10 |
| Interrumpir un dibujo | 8 |
| Interrumpir el arrastre de un párrafo | 4 |
| La secuencia completa de la tabla | 2 |

## 3. Tiempos de compilación

Pendiente: se completa con las mediciones de la compilación final.

## 4. Lo que no cambió

El motor aislado, las conversiones, el OCR, la impresión, la compresión y Android. La observación de Francisco sobre el aviso de error de Word quedó [registrada](resultados-1.3.9-beta8.md#resultado-de-las-pruebas-manuales) sin atribuirle causa.

**Encontrado de paso, sin corregir:** `ThorPdf.exe --prueba-memoria`, una opción de línea de comandos que ninguna pantalla ofrece, abre THOR pero no empieza la prueba. «Medir rendimiento», en Herramientas, es otra ruta. No afecta a quien usa el programa; queda anotado para otra versión.

## Pruebas manuales

**Antes de empezar:** en **Acerca de** debe decir `1.3.9-beta.9`. Use documentos ficticios o suyos, sin subirlos.

| # | Qué hacer | Qué debería ver |
|---|---|---|
| 1 | Con el mismo PDF en que lo vio: ponga un cuadro de texto y muévalo cinco veces, sin detener la mano al soltar | Ningún rectángulo azul |
| 2 | Ctrl+Z hasta el principio, y Ctrl+Y hasta el final | Cada paso vuelve, sin rectángulos ni cuadros repetidos |
| 3 | Arrastre el cuadro y, sin soltar, pulse Esc | Vuelve a su lugar. Al mover el ratón no pasa nada |
| 4 | Arrastre el cuadro y, sin soltar, gire la rueda con Ctrl | Cambia el zoom. No queda nada en la página |
| 5 | Repita la 1 con una nota, un rectángulo y su firma | Lo mismo |
| 6 | Guarde, cierre y abra | Todo donde lo dejó |
| 7 | Al terminar, Herramientas › Autoprueba de aislamiento | 6 de 6 |

**La portable no va firmada.** En su equipo, el Control inteligente de aplicaciones bloqueó antes una versión portable. Si vuelve a pasar, no desactive nada: use Windows Sandbox o el canal privado de la Store.
