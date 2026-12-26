# Estado actual

Actualizado el 2026-12-26. Actualizar al cerrar cada versión.

| | |
|---|---|
| Versión publicada | **1.3.6**, autorizada por Francisco el 2026-12-25. Es la beta.3.1 (commit e82b8b3) con el número final y qpdf 12.4.4 |
| Rama y commit | `main`, etiqueta `v1.3.6`: fusión del pull request [#17](https://github.com/franciscojfuentesa-coder/thor-pdf/pull/17) |
| Compilación | La de `main` que creó la etiqueta. La revisada antes por Francisco: [51715028753](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51715028753), 543 de 543 pruebas |
| GitHub | [Publicada](https://github.com/franciscojfuentesa-coder/thor-pdf/releases/tag/v1.3.6) |
| Microsoft Store | Pública: **1.3.6** (confirmado por Francisco el 2026-12-26). Hay un [canal privado](distribucion-privada.md) para betas: Francisco instaló y probó desde ahí la 1.3.9-beta.7 (`1.3.7.0`). La 1.3.9-beta.8 (`1.3.8.0`) y la beta.9 (`1.3.9.0`) están compiladas; no consta que se hayan enviado. Lo envía Francisco |
| Betas de la 1.3.6 | Beta.1: #15, commit fd4b160. Beta.2: #16, commit 0d7409f. Beta.3 y 3.1: #17. Las tres, aprobadas |
| **En revisión** | **1.3.7-beta.3**, con las tres betas, en el pull request [#18](https://github.com/franciscojfuentesa-coder/thor-pdf/pull/18), rama `claude/serene-edison-1rd5g0`. Sin fusionar ni publicar: falta que Francisco la pruebe. [667 de 667 pruebas](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51768588852). |
| **También en revisión** | **1.3.8-beta.3**, con sus tres betas, en el pull request [#20](https://github.com/franciscojfuentesa-coder/thor-pdf/pull/20), rama `claude/windows-1.3.8`. Incluye la 1.3.7. Sin fusionar ni publicar. [813 de 813 pruebas](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51770611764) |
| **Y también en revisión** | **1.3.9-beta.9** en el pull request [#21](https://github.com/franciscojfuentesa-coder/thor-pdf/pull/21), rama `claude/windows-1.3.9`. Incluye la 1.3.7 y la 1.3.8. Sin fusionar ni publicar. [Compilación](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51989768734): 1.152 de 1.152 pruebas. Faltan las [7 pruebas manuales](pruebas/resultados-1.3.9-beta9.md#pruebas-manuales). La 1.4 no está empezada |
| Android | Experimental, sin publicar: pull request [#19](https://github.com/franciscojfuentesa-coder/thor-pdf/pull/19), rama `claude/android-experimental`. Versión `0.1.0-experimental.2`, con el código de la 1.3.9: se fusiona después de Windows |

La 1.3.5 se probó como 1.3.1 (betas 1 a 5 y una rc.1 anterior a los comentarios) y salió como 1.3.5. No hubo una candidata final: entre la beta 5
aprobada y la 1.3.5 solo cambiaron el número y los textos.

**La 1.3.7** programa sus 17 puntos y tres mejoras de conversión: lugar de lectura, búsqueda sin tildes con lista de resultados, atrás y adelante, pestañas que se mueven y se recuperan, color de las notas, y orden, filtros y acciones en
lote en el panel de comentarios. Estado de cada punto, mediciones, límites y pruebas manuales: [resultados-1.3.7.md](pruebas/resultados-1.3.7.md).

**La 1.3.8** programa sus 20 puntos: organizar con miniaturas, copiar páginas e imágenes entre documentos, dividir por tamaño o por índice, intercalar, medidas, giro, recorte y transparencia de las imágenes, imprimir con o sin
comentarios, y comprimir hasta un tamaño comparando antes y después. Resultados, límites y pruebas manuales: [resultados-1.3.8.md](pruebas/resultados-1.3.8.md).

**La 1.3.9** programa sus 14 puntos: editar cuadros de texto, avisar de fuentes que faltan, rehacer, conversiones a Word, Excel, PowerPoint, texto e imágenes rehechas, OCR por páginas con resultado previo, y traducción por párrafos.
Resultados y límites: [resultados-1.3.9.md](pruebas/resultados-1.3.9.md) y [conversiones-1.3.9.md](pruebas/conversiones-1.3.9.md). La **beta.6** corrige lo observado a mano en la 1.3.8: compresión, ventanas de Office,
avance de los trabajos, impresión por páginas y campos de números: [resultados-1.3.9-beta6.md](pruebas/resultados-1.3.9-beta6.md). La **beta.7**, tres fallas vistas al probarla: [resultados-1.3.9-beta7.md](pruebas/resultados-1.3.9-beta7.md).
La **beta.8**, las que siguieron fallando: la ventana de Word y deshacer un cuadro guardado: [resultados-1.3.9-beta8.md](pruebas/resultados-1.3.9-beta8.md). La **beta.9**, los rectángulos que quedaban al mover un cuadro, y la [compilación por fases](integracion-continua.md): [resultados-1.3.9-beta9.md](pruebas/resultados-1.3.9-beta9.md).

## Los 67 puntos, de la 1.3.6 a la 1.3.9

«Verificado» es con pruebas automáticas; «en parte» quiere decir que además falta algo que solo se puede mirar a mano. Ninguno de los que siguen se da por validado hasta que lo diga Francisco.

| Versión | Puntos | Verificados | Verificados en parte | Validados por Francisco |
|---|---|---|---|---|
| 1.3.6 | 16 | [Detalle](pruebas/resultados-1.3.6.md) | — | Publicada con su aprobación |
| 1.3.7 | 17 | 15 | 2: T26 y T35, con Narrador, escalas y otros lectores | Probada en la 1.3.8-beta.3 |
| 1.3.8 | 20 | 19 | 1: T32, con una impresora | 53 pruebas en la beta.3: 45 bien, 7 con observaciones, 1 fallida |
| 1.3.9 | 14 | 11 | 3: T47, T48 y T53, con Office de verdad | Las pruebas de la beta.7, salvo 3: [detalle](pruebas/resultados-1.3.9-beta7.md#resultado-de-las-pruebas-manuales) |

**La 1.3.6** reúne tres betas. Resultados, estado de los 16 puntos y validaciones pendientes: [resultados-1.3.6.md](pruebas/resultados-1.3.6.md).

**En la beta.3 de la 1.3.6**, aprobada por Francisco con la corrección beta.3.1: avisos con lo que de verdad se pierde al crear un documento nuevo, limpieza que llega a adjuntos y metadatos fuera de los lugares habituales, informe por partes, tiempos de
apertura sin lo que nadie esperó, y accesibilidad. Resultados y pendientes: [avisos-1.3.6-beta3.md](pruebas/avisos-1.3.6-beta3.md).

**En la beta.2 de la 1.3.6**, aprobada por Francisco en Windows Sandbox: se dibuja primero lo que se ve, los guardados no repiten imágenes, un solo aviso al guardar con el nombre de un original que ya no está, y «Medir rendimiento» con el
motor de cada documento. Pestañas, memoria, arranque y tamaño se midieron y ya estaban bien. 510 pruebas. Resultados, descartes y limitaciones: [rendimiento-1.3.6-beta2.md](pruebas/rendimiento-1.3.6-beta2.md).

**En la beta.1 de la 1.3.6**, aprobada por Francisco en Windows Sandbox: guardado comprobado antes de reemplazar (con huella SHA-256), avisos con botones propios, cambios externos, original eliminado, disco lleno
o desconectado, copia para revisión, menos memoria al guardar. 483 pruebas aprobadas. Resultados,
limitaciones y estado de los 16 puntos: [integridad-1.3.6-beta1.md](pruebas/integridad-1.3.6-beta1.md). 

## Funciones

El uso de cada una está en el [manual](manual-usuario.md).

- **Leer:** pestañas, vista continua, una o dos páginas y libro, zoom, búsqueda, índice, miniaturas, adjuntos, enlaces, impresión por páginas con vista previa y resumen de comentarios, teclado, pantalla completa,
  modos sepia, oscuro y gris suave.
- **Comentar:** resaltar, subrayar, tachar, notas, dibujo, formas, sellos, cuadros de texto y firma manuscrita. Respuestas, estados con historial, panel
  con búsqueda y filtros, autor opcional.
- **Editar:** párrafos, texto nuevo e imágenes: mover, medir, girar, recortar, transparencia y copiar; cuadros de texto ya puestos; deshacer y rehacer.
- **Formularios:** rellenar, y crear campos detectándolos en la página.
- **Organizar:** ordenar, girar, recortar, duplicar, extraer, eliminar, dividir, combinar, intercalar, comprimir y procesar varios archivos.
- **Proteger:** AES-256, permisos, limpieza de datos ocultos y ocultación permanente con verificación.
- **Convertir:** a Word, Excel y PowerPoint sin Office, con modalidades e informe; a texto e imágenes; desde imágenes y Office.
- **Herramientas:** OCR en español e inglés, traducción inglés ↔ español, prueba de rendimiento, autoprueba de aislamiento.
- **Recuperación:** si el motor se detiene, se reabre con los cambios sin guardar. Aviso al apagar Windows.
- **Aplicación:** español e inglés, claro y oscuro, siete acentos, alto contraste, recientes, una sola ventana.

## Pruebas

| Conjunto | Resultado (compilación de la 1.3.5) |
|---|---|
| `Core.Tests` | 167 de 167 |
| `Engine.Tests` | 115 de 115 |
| `App.Tests` | 150 de 150 |
| Vulnerabilidades (NuGet y Grype sobre la SBOM) | 0 |

- **PDF guardados, abiertos con otros programas:** qpdf, MuPDF, pypdf, Poppler y pyHanko, con archivos de varios orígenes, cifrados, firmados y certificados:
  [comentarios](pruebas/comentarios-1.3.1-beta5.md), [notas y guardado](pruebas/notas-1.3.1-beta4.md).
- **Francisco, en Windows 11:** aprobó la beta 5 y comprobó que las respuestas y los estados funcionan en Adobe.

## Rendimiento

De la compilación de la 1.3.5, en una máquina de GitHub. Varía de una ejecución a otra: comparar solo dentro de la misma.

| Medida | Resultado |
|---|---|
| Abrir un PDF de 2.000 páginas (motor) | 28 ms |
| Dibujar una página: mediana y p95 | 2,9 y 3,7 ms |
| Memoria del motor: al abrir, tras 1.000 y tras 2.000 páginas | 145, 154 y 154 MB |
| Página de 1240×1754 en modo original, sepia, oscuro y gris | 3,6 · 6,9 · 6,1 · 6,0 ms |
| Abrir el panel con 10.000 notas en 2.000 páginas | 268 ms |
| Lista de comentarios en memoria: cerrada, abierta, cerrada otra vez | 135,0 · 140,1 · 135,9 MB |
| Responder y guardar 2.000 respuestas | 0,13 ms cada una; 1,1 s |
| Guardar una copia de 133 MB | 133 MB, 2,9 s |
| Reabrir con sus cambios un PDF de 83 MB con OCR | 0,5 s |
| Tamaño instalado y ZIP | 257 MB y 137 MB |

Más detalle: [memoria](pruebas/memoria-1.3-beta8.md), [validación](pruebas/validacion-1.3.1.md), [desplazamiento](pruebas/rendimiento-1.3.1-beta3.md).

## Limitaciones conocidas

- **Tamaño:** hasta 512 MB por PDF.
- **Recuperación:** 64 MB de cambios por documento y 256 MB en total; al pasarlos, THOR avisa que guarde. No sobrevive a un cierre forzado de THOR.
- **Comentarios:** los de solo lectura no admiten respuesta ni estado. Las respuestas no llevan estado propio. Al reabrir, otros lectores pueden mostrar
  «Ninguno». Las respuestas que **otro** programa puso a una nota sin `/Type` se ven sueltas.
- **Compresión:** una foto que cambiaría demasiado se deja como estaba. Tarda más que en la 1.3.8, porque prueba más calidades.
- **Páginas:** organizar, dividir, combinar o comprimir crea un documento nuevo sin contraseña, firma, formulario, adjuntos, estado de las capas ni enlaces internos. THOR avisa de lo que haya.
- **Nota en una página girada:** las que puso la 1.3.6 o una anterior no se ven en MuPDF (y es probable que tampoco en SumatraPDF); están en el archivo. Desde la 1.3.7 las nuevas sí se ven.
- **Conversiones sin Office:** no son idénticas a las de Office. Lo que falta, medido: [límites](pruebas/conversiones-1.3.9.md#límites-frente-a-office).
- **1.3.6 publicada:** al convertir, el texto tapado o invisible pasa al archivo. Corregido en la 1.3.9. La ocultación permanente no está afectada.
- **PDF firmado o con contraseña:** editar texto puede aumentar mucho el tamaño, porque no se reescribe entero.
- **Firma digital con certificado:** no se puede firmar.
- **ZIP portable sin firma:** Windows puede bloquearlo o tardar en abrirlo. La versión de la Store no tiene ese problema.
- **Memoria del Administrador de tareas:** no baja de inmediato al cerrar pestañas o el panel, aunque se haya liberado.
- **Plataforma:** solo Windows 11 x64. Windows 10 no está validado.

Defectos encontrados al preparar la 1.3.9, y desde cuándo: [resultados](pruebas/resultados-1.3.9.md#defectos-encontrados). Riesgos aceptados: [riesgos.md](riesgos.md).

## Validaciones pendientes

- [ ] La 1.3.9-beta.9: [7 pruebas](pruebas/resultados-1.3.9-beta9.md#pruebas-manuales) de lo corregido.
- [ ] De las [10 de la beta.8](pruebas/resultados-1.3.9-beta8.md#pruebas-manuales), Francisco informó la exportación a Word, aprobada, y los rectángulos, corregidos en la beta.9. Del resto no dijo nada: la ventana de Word delante de THOR, cancelar, Excel y PowerPoint.
- [x] La 1.3.9-beta.7, en Windows 11 con Office 2021: [todo aprobado, salvo tres pruebas](pruebas/resultados-1.3.9-beta7.md#resultado-de-las-pruebas-manuales) que se corrigen en la beta.8. Francisco, 2026-12-26.
- [x] La 1.3.7 y la 1.3.8, juntas en la 1.3.8-beta.3: 53 de 53 ejecutadas, 45 bien, 7 con observaciones y 1 fallida. [Qué pasó con cada una](pruebas/resultados-1.3.9-beta6.md#incidencias).
- [x] Saber qué falló en la prueba `TheMode_IsAsked_AndRemembered`: las ventanas ya cerradas seguían recogiendo la memoria ([detalle](pruebas/resultados-1.3.9-beta8.md#3-las-pruebas-intermitentes)).
- [x] La 1.3.9-beta.7 por el [canal privado](distribucion-privada.md) funciona en el equipo donde el portable no arrancaba, con la autoprueba 6 de 6. Al actualizar se conservan las preferencias y el historial. Francisco, 2026-12-26.
- [ ] Al actualizar, la firma manuscrita guardada sigue: no se mencionó en esa prueba.
- [ ] Apagar o reiniciar Windows con cambios sin guardar. Está probado solo con el mensaje simulado.
- [x] Un PDF real de más de 400 MB (426 MB, 200 páginas): beta.1 en Windows Sandbox, 2026-12-24.
- [x] Guardar y reabrir después de recuperar el motor: Francisco, beta.2, 2026-12-24.
- [x] La beta.2 en Windows Sandbox. Equipo físico: beta.3.1, 2026-12-25.
- [x] La beta.3.1: aprobada por Francisco el 2026-12-24.
- [ ] Las comprobaciones externas de la 1.3.6: [lista](pruebas/resultados-1.3.6.md#validaciones-externas-pendientes).
- [x] Comentarios en Adobe, Foxit, PDF-XChange y SumatraPDF: Francisco, 1.3.8-beta.3. En Edge no se pudieron comprobar respuestas ni estados.
- [ ] Accessibility Insights. Narrador, comprobado por Francisco en la beta.3.1. Los nombres que Windows entrega al lector ya los comprueba una prueba.
- [ ] Permisos de GitHub desde el proyecto nuevo de Claude: relanzar una compilación.
- [x] Permisos de GitHub desde el proyecto nuevo: subir una rama, abrir un pull request y fusionarlo (#14, 2026-12-24).

La evaluación de ReadyToRun, que nunca se midió, está en la [hoja de ruta](hoja-de-ruta.md) como mejora futura.

## Mantenimiento pendiente

- **Dependabot:** 7 pull requests abiertos (acciones de GitHub, `Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`). Son saltos de versión mayor: revisarlos juntos y con
  autorización. Fusionarlos en `main` compila, pero no publica mientras la versión siga siendo una ya publicada.
- **Ramas ya fusionadas** que se pueden borrar: `v1.3.1`, `v1.3`, `ui-1.2`, `ui-1.1`, `fix-1.2.1`. `medicion-b1` y `medicion-b2` eran de mediciones y tampoco se necesitan.
