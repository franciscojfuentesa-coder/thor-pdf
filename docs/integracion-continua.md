# Compilación y pruebas en GitHub

Estándar permanente del proyecto desde la 1.3.9-beta.9, también para la 1.4 y las que sigan. Lo pidió Francisco el 2026-12-26: en la beta.8, dos compilaciones avisaron de una prueba fallida recién a los 22 y a los 25 minutos.

**La idea:** se ejecuta lo mismo de siempre, pero primero lo que tiene más probabilidad de fallar. Las fases cambian el orden, nunca qué se prueba.

## Las cuatro fases

Cada una empieza solo si la anterior terminó bien.

| Fase | Qué hace | `build.ps1 -Fase` |
|---|---|---|
| 1. Inicial | Número de versión y de la Store, motores con su SHA-256, paquetes, vulnerabilidades de NuGet y compilación | `Compilar` |
| 2. Prioritarias | Las pruebas elegidas, por grupos. Se detiene en la primera que falle | `Prioritarias` |
| 3. Regresión | **La suite completa, siempre entera** | `Regresion` |
| 4. Seguridad y paquetes | SBOM, Grype, ZIP, MSIX y comprobación de lo que se entrega | `Publicar`, análisis y `Empaquetar` |

Sin `-Fase`, `build.ps1` hace todo en orden, en cualquier equipo con Windows. Grype es lo único que solo corre en GitHub.

## Cómo se eligen las prioritarias

Lo hace `tools/ci/Select-PriorityTests.ps1`, solo, en unos segundos:

| Orden | Grupo | De dónde sale |
|---|---|---|
| 1 | Las que fallaron la última vez | Historial de ejecuciones |
| 2 | Las nuevas de la versión | Git: no estaban en la versión anterior |
| 3 | Las de errores corregidos hace poco | Historial, y `tests/prioridad.json` |
| 4 | Las que a veces fallan | Historial, y `tests/prioridad.json` |
| 5 | Las relacionadas con lo que cambió | Git: clases de prueba que nombran lo que se tocó en `src/` |

- Ninguna se repite dentro de la fase.
- Hay un tiempo previsto: 4 minutos en total, y 45 segundos para las relacionadas. Lo que no cabe espera a la suite completa. Lo que falló la última vez y lo anotado a mano van siempre.
- **`tests/prioridad.json`** es corto a propósito: solo lo que ni el historial ni git pueden saber. Si nombra una prueba que ya no existe, la compilación se detiene.
- **El historial** guarda, por prueba, cuánto tarda y cómo le fue en las últimas ejecuciones. Vive en la caché de GitHub. Si se pierde o se daña, solo cambia el orden.

## Qué queda de cada ejecución

En el resumen de la página de GitHub, falle o no: tiempo de cada fase y total, tiempo hasta el primer fallo, pruebas ejecutadas, aprobadas y fallidas, y la comparación con la última completa. Si algo falló, la prueba y el motivo aparecen además como anotación.

| Artefacto | Cuándo |
|---|---|
| `diagnostico`: registros, resultados de las pruebas, tiempos y mediciones | Siempre |
| `thor-pdf-portable`, `thor-pdf-store`, `thor-pdf-msix-prueba` | **Solo si todo terminó bien** |

## Reglas

1. La suite completa se ejecuta siempre entera antes de entregar un paquete. Pasar las prioritarias no basta: hay defectos que solo aparecen en la ejecución completa.
2. No se repite una prueba para que pase. Si a veces falla, tiene una causa: buscarla.
3. No se quita, salta ni debilita una prueba para llegar antes.
4. Al corregir un error, su prueba nueva queda primero sola. Anotarla en `tests/prioridad.json` solo si la prueba ya existía.
5. Un control de seguridad que no se pudo ejecutar cuenta como fallo.

## Lo que se evaluó

| Idea | Decisión |
|---|---|
| Guardar las descargas de los motores | **Sí.** Cada archivo se vuelve a comparar con su SHA-256 al sacarlo de la caché (`native/Descargar.ps1`). Ahorra unos segundos; lo que evita es que un corte de otro servidor haga fallar todo, como pasó dos veces |
| Guardar los paquetes de NuGet | No. Restaurarlos tarda 15 segundos, y traer la caché, algo parecido |
| Reutilizar lo compilado | **Sí.** Se compila una vez; las pruebas y las fases siguientes usan esos archivos |
| Los tres proyectos de prueba a la vez | **Sí**, como antes. La lógica y el motor no usan la pantalla |
| Las pruebas de la ventana a la vez | No. Comparten escritorio, foco, ratón y teclado |
| Repartir las de la ventana en varias máquinas | No. Desaparecerían justo los defectos que solo se ven en la ejecución completa, como el de los temporizadores de la beta.8 |
| Empaquetar mientras se prueba | No. Quita procesador a las pruebas y altera las mediciones |
| Detener la suite completa en su primer fallo | No. Un segundo fallo costaría otra vuelta entera. El primero ya se buscó en la fase 2 |

## Archivos

| | |
|---|---|
| `.github/workflows/ci.yml` | Las fases, la caché y los artefactos |
| `build.ps1` | El trabajo de cada fase |
| `tools/ci/Select-PriorityTests.ps1` | Elige las prioritarias |
| `tools/ci/Write-Report.ps1` | Resumen, anotaciones e historial |
| `tools/ci/Test-Package.ps1` | Comprueba el ZIP: huella, contenido y versión. Abre un PDF ficticio con el programa que lleva adentro |
| `tests/prioridad.json` | Lo anotado a mano |

**Lo que cuesta:** una compilación sin fallos tarda unos 5 minutos más, los de la fase 2. A cambio, un fallo entre las prioritarias se sabe en 2 o 3 minutos, y no en 20 o más.

Una compilación no sirve para comparar velocidad con otra: la máquina de GitHub cambia, y la misma prueba puede tardar casi el doble. Para eso, las dos versiones en la misma máquina, alternadas.

Mediciones de antes y después: [resultados de la beta.9](pruebas/resultados-1.3.9-beta9.md#tiempos-de-compilación).
