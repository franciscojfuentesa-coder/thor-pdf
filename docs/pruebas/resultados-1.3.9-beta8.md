# 1.3.9-beta.8: la ventana de Word y deshacer un cuadro guardado

Fecha: 2026-12-26. Rama `claude/windows-1.3.9`, a partir de la beta.7. **Sin fusionar ni publicar.** Corrige las tres pruebas que fallaron en la [beta.7](resultados-1.3.9-beta7.md#resultado-de-las-pruebas-manuales).

## Compilación

[En curso](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51965839003). Los resultados y los SHA-256 se anotan al terminar.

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

## 3. La prueba intermitente

`TheMode_IsAsked_AndRemembered` (la pregunta de modalidad al exportar a Word) se detuvo cuatro minutos en dos compilaciones de la beta.7.

- **Por qué se detenía:** al fallar algo, un temporizador de la propia prueba seguía repitiéndose cada 5 ms y no la dejaba cerrar. Está corregido desde la beta.7: ahora fallaría de inmediato y mostrando el error.
- **Qué falló antes de eso: no se sabe.** No se pudo repetir en 32 vueltas de su grupo, en seis del conjunto de la ventana (sin las pruebas de traducción) ni en [una compilación completa](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51965839003). No se tocó la prueba ni se alargó ninguna espera.
- **Descartado:** que quede una ventana de diálogo abierta, o un temporizador de otra prueba.

Al repetir el conjunto apareció **otra intermitente**, `Dragging_ReordersTheTabs_WithoutReloadingAnything`, una vez de tres. Movía el cursor antes de que Windows entregara el clic, y entonces el arrastre empezaba donde ya terminaba. Ahora espera el clic, y no un
tiempo. Al exigirlo quedó a la vista otro defecto suyo, que hizo fallar la primera compilación de la beta.8: dos arrastres seguidos en el mismo lugar eran un doble clic, que no arrastra. Ahora deja pasar el plazo que Windows tiene
puesto. Con los dos arreglos, 10 de 10 vueltas. Son defectos de la prueba, no del programa.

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
