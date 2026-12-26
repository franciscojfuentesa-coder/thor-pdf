# 1.3.9-beta.8: la ventana de Word y deshacer un cuadro guardado

Fecha: 2026-12-26. Rama `claude/windows-1.3.9`, a partir de la beta.7. **Sin fusionar ni publicar.** Corrige las tres pruebas que fallaron en la [beta.7](resultados-1.3.9-beta7.md#resultado-de-las-pruebas-manuales).

## Compilación

[Compilación de GitHub](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51977426977), commit `49f3e51`: **1.124 de 1.124 pruebas** (439 de lógica, 324 del motor y 361 de la ventana). Sin vulnerabilidades conocidas en los paquetes de NuGet ni en los 28 componentes de la lista (Grype, base del 2026-12-26).

| Paquete de la Store | |
|---|---|
| Archivo | `THOR-PDF-1.3.9-beta.8-store-1.3.8.0.msix`, 138.978.432 bytes |
| Interna y visible | `1.3.8.0` y `1.3.9-beta.8` |
| Identidad, editor y capacidad | Los mismos de la beta.7. Solo `runFullTrust`. Sin firma: lo firma Microsoft |
| SHA-256 | `1c02cda1bd08f252c213fca8e1eb287c2e691204f2a68a41d4953cc6452f7ec7` |

El motor aislado, su lanzador y los motores nativos no cambiaron desde la beta.7. La autoprueba de aislamiento, que solo se hacía a mano, es ahora una prueba automática: [6 de 6 en Windows](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51979699363). Se agregó después de armar el paquete, y el programa es el mismo.

**Rendimiento, frente a la beta.7.** Las máquinas de GitHub varían de una compilación a otra: sirve para ver un retroceso, no para afirmar una mejora. No se ve ninguno.

| Medida | Beta.7 | Beta.8 |
|---|---|---|
| Abrir 2.000 páginas | 38 ms | 33 ms |
| Dibujar una página: mediana y percentil 95 | 2,5 y 5,0 ms | 1,6 y 2,7 ms |
| Abrir una pestaña de fondo | 167 ms | 166 ms |
| Convertir 60 páginas con fotos a Word | 5,9 s | 4,6 s |
| Guardar una copia de 133 MB | 2,4 s | 2,0 s |
| Abrir el panel con 10.000 notas | 300 ms | 187 ms |
| Buscar en 2.000 páginas | 25,5 s | 23,0 s |
| Procesador en reposo, en 1,5 s | 0 ms | 0 ms |

## 1. La ventana de Word detrás de THOR

**Qué se encontró.** THOR busca la pregunta de Word por su tipo de ventana, y solo conocía cinco. Con un diálogo de otro tipo no hacía nada: ni lo traía, ni avisaba. Se reprodujo en Windows, con THOR activo y un clic de verdad.

**Qué se descartó.** Windows no deja que un programa ponga cualquier ventana delante de la que se usa, y se sospechaba de eso. Medido: si THOR está activo y encuentra la ventana, sí puede subirla y darle el teclado.

**Lo que no se sabe.** En GitHub no hay Office, así que no se ha visto el tipo de la ventana en el equipo de Francisco. La causa es la más probable, no una confirmada: que cancelar desde THOR sí funcionara también calza con que la pregunta la muestre
otro proceso. Por eso el arreglo no depende de una sola explicación:

| Resguardo | Qué cubre |
|---|---|
| Cuenta cualquier ventana nueva que quede esperando, no solo las de tipo conocido | La causa más probable |
| Se busca también en otros procesos del mismo programa y en el conversor de PDF de Word | Que la muestre otro |
| Si subirla no basta, queda fija encima, y se suelta si se pasa a otro programa | Que algo la vuelva a tapar |
| Botón «Mostrar ventana de Word», junto a «Cancelar» | Que Windows no deje activarla sola: después de un clic en THOR sí lo permite |
| Si Word casi no trabaja por 8 segundos y no se reconoce una pregunta, el botón aparece igual | Que nada de lo anterior la reconozca |

Vale también para Excel y PowerPoint. El teclado se le da una sola vez; después solo se la sube, sin quitárselo a THOR.

**Cancelar** cierra la pregunta, y Word termina por su cuenta. Las ventanas que ya estaban abiertas al empezar no se tocan. Si no se sabe qué Word abrió THOR, no se cierra ninguno.

## 2. Ctrl+Z y Ctrl+Y después de «Guardar cambios»

**Causa, reproducida.** El motor atiende de a un pedido. Después de «Guardar cambios» vuelve a dibujar la página, y si es pesada tarda segundos. Un Ctrl+Z en ese momento queda en espera y no se ve nada; al pulsarlo otra vez, o al mantenerlo apretado, THOR pedía deshacer
lo mismo dos veces. El segundo pedido fallaba, y eso borraba lo que Ctrl+Y debía devolver. Con un documento liviano no pasa, y por eso las pruebas de la beta.7 no lo mostraron.

**Solución.** Los cambios, deshacer y rehacer se atienden de a uno y en el orden en que se pidieron; lo que sobra no borra nada. Si hay que esperar, la barra de estado dice «Deshaciendo…». Vale para comentarios, texto e imágenes.

**Prueba nueva**, con los ocho pasos de la prueba manual, el ratón y el teclado de Windows, y dos páginas ficticias:

| Página | Cómo se pulsa | Beta.7 | Beta.8 |
|---|---|---|---|
| Liviana | Una vez | Bien | Bien |
| Liviana | Mantenido | Bien | Bien |
| Pesada | Una vez | Bien | Bien |
| Pesada | Dos veces | **Falla** | Bien |
| Pesada | Mantenido | **Falla** | Bien |
| Pesada | Ctrl+Y enseguida | **Falla** | Bien |

Compara posición, tamaño, estilo, cantidad de cuadros y los píxeles de la página. Otra prueba compara los píxeles solo con el motor.

**Sin cambios:** al guardar el archivo con Ctrl+S el historial se vacía, como antes. «Guardar cambios», dentro del cuadro, no lo vacía.

## 3. Las pruebas intermitentes

### `TheMode_IsAsked_AndRemembered`: causa encontrada

**No era azar.** En el conjunto completo tardaba siempre entre 3 min 29 s y 4 min 13 s, con un límite de 4 minutos: unas veces pasaba y otras no.

**Causa, en THOR.** Al cerrar una ventana principal no se detenían su revisión de la memoria ni sus avisos de «terminó un trabajo grande» y de «cambiaron los recientes», y eso la conservaba viva. El programa abre una sola y termina con ella, así que no se notaba. Las pruebas abren cientos: después de
una conversión larga, cada ventana ya cerrada recogía la memoria, una tras otra, y la prueba siguiente esperaba por todas. Por eso nunca falló sola ni con su grupo.

**Solución.** La ventana cerrada detiene sus temporizadores y deja de oír esos avisos. Prueba nueva: `AClosedWindow_StopsWorking`. No se tocó la prueba que fallaba ni su límite.

**Resultado.** Ahora tarda entre 5 y 7 segundos. El conjunto de la ventana bajó de unos 23 minutos a 12.

### `Dragging_ReordersTheTabs_WithoutReloadingAnything`: tres defectos de la prueba

Apareció al repetir el conjunto, y con sus primeros arreglos hizo fallar una compilación. No es una falla de THOR.

1. Movía el cursor antes de que Windows entregara el clic, y el arrastre empezaba donde ya terminaba. Ahora espera el clic.
2. Dos arrastres seguidos en el mismo lugar eran un doble clic, que no arrastra. Ahora deja pasar el plazo que Windows tiene puesto.
3. Ese plazo se medía con un reloj más fino que el de Windows, y a veces faltaban unos milisegundos: fallaba en 3 de 5. Ahora se usa el mismo. Es la explicación más probable: no se midió el instante exacto.

### Repeticiones con todo corregido

El conjunto completo de la ventana, con el traductor, pasó 4 de 4 veces: la compilación y [tres repeticiones](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51977424982). Una cuarta no llegó a ejecutar pruebas: falló una descarga al preparar la máquina.

## Resultado de las pruebas manuales

Francisco, 2026-12-26, en Windows 11 con Office 2021. Solo lo que informó:

| Qué | Resultado |
|---|---|
| Exportar a Word con Microsoft Word y con el motor de THOR | Aprobada |
| **Mover un cuadro de texto y Ctrl+Z** | **Con falla:** el texto se quita, como corresponde, pero pueden quedar rectángulos azules en la página. Esc no los quita, se corren con el zoom y desaparecen al reabrir. Se corrige en la [beta.9](resultados-1.3.9-beta9.md) |

**Observación, sin causa conocida:** Word avisó que antes se había producido un error grave al abrir un PDF. Después las conversiones terminaron. Ese aviso es de Word y se refiere a un intento anterior; no dice cuál fue el error. No se atribuye a la memoria ni a THOR, y no se cambió la
conversión. Si vuelve a aparecer, sirve anotar qué documento era, si Word estaba abierto de antes y si la conversión anterior se canceló.

## Pruebas manuales

**Antes de empezar:** en **Acerca de** debe decir `1.3.9-beta.8`. Use documentos ficticios o suyos, sin subirlos.

| # | Qué hacer | Qué debería ver |
|---|---|---|
| 1 | Exporte un PDF a Word con Microsoft Word y no toque nada | La ventana de Word queda delante. Abajo a la izquierda: «Microsoft Word requiere una acción suya para continuar.» y el botón «Mostrar ventana de Word» |
| 2 | Con esa ventana abierta, haga clic en THOR | La ventana de Word sigue encima |
| 3 | Minimice la ventana de Word, si lo permite, o muévala; pulse «Mostrar ventana de Word» | Aparece delante, lista para responder |
| 4 | Pulse Aceptar en Word | El documento se crea. El botón desaparece |
| 5 | Abra un documento suyo en Word. Exporte otro PDF y pulse «Cancelar» en THOR con la pregunta abierta | La pregunta se cierra y su documento sigue abierto. No queda un archivo a medias |
| 6 | Un minuto después, abra el Administrador de tareas | No hay un Word de más. Con el suyo cerrado, no hay ninguno |
| 7 | Convierta a PDF un Excel y un PowerPoint | Terminan. Si preguntan algo, pasa lo mismo que con Word |
| 8 | Repita la prueba 5 de la beta.7 **con el mismo documento**: cree un cuadro, guarde, reabra, edite, «Guardar cambios», clic en un espacio vacío, Ctrl+Z y Ctrl+Y | El texto vuelve y se repite. El cuadro no se mueve, no desaparece ni se duplica |
| 9 | Repita la 8 pulsando Ctrl+Z dos o tres veces seguidas, y después Ctrl+Y | Lo mismo |
| 10 | Al terminar, Herramientas › Autoprueba de aislamiento | 6 de 6 |

**Si la ventana de Word vuelve a quedar detrás,** anote qué dice THOR abajo a la izquierda y mande una captura. Con eso se sabe cuál es la causa:

| Lo que dice | Qué significa |
|---|---|
| «requiere una acción suya» | THOR la encontró, pero Windows no la dejó subir |
| «podría estar esperando una respuesta suya» | No la reconoció |
| Solo «Convirtiendo…» | No la reconoció, y Word sigue trabajando |
