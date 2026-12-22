# Memoria de los motores: beta 7 contra beta 8 (2026-12-22)

Medido en la compilación de GitHub (Windows, sin interfaz) con motores reales y aislados. La memoria, los dibujos y los
reinicios son reales; las pausas de quien lee (2 s por página) son simuladas. **No incluye la memoria de la ventana**, que se
mide en un equipo con Rendimiento › Prueba de memoria.

Documentos: ilustrado (416 MB, 500 páginas con una foto cada una) y de texto (2.000 páginas). Página de 1240×1754.
«Pico» es memoria privada / residente de todos los motores.

## Resultado final

| Caso | Beta 7 | Beta 8, 4 GB | Beta 8, 8 GB | Beta 8, 16 GB | Beta 8, 32 GB |
|---|---|---|---|---|---|
| 1 ilustrado, 500 páginas | 311 / 331 | 155 / 177 | 202 / 223 | 250 / 270 | 302 / 321 |
| 2 ilustrados | 323 / 366 | 256 / 298 | 261 / 304 | 263 / 304 | 262 / 304 |
| 5 ilustrados | 369 / 452 | 223 / 309 | 224 / 310 | 225 / 310 | 225 / 310 |
| 10 ilustrados | 324 / 426 | 170 / 276 | 172 / 276 | 171 / 276 | 172 / 276 |
| 10 de texto | 273 / 373 | 121 / 223 | 120 / 223 | 120 / 223 | 121 / 223 |

- En reposo: 5 ilustrados, de 97 a 64 MB; 10 ilustrados, de 70 a 37 MB; 10 de texto, de 57 a 24 MB.
- Página (mediana / p95): ilustrado 46–48 / 51–66 ms en la beta 7 y 45–46 / 48–53 ms en la beta 8.
- Apertura: 124–230 ms y 125–155 ms. Reactivar una pestaña: 127–146 ms y 125–151 ms (sin diferencia).
- Reinicios: iguales con varias pestañas. Con un solo documento largo: 1 en la beta 7; 3, 2, 1 y 1 según la RAM.

## Cada cambio por separado

| Cambio | Resultado | Decisión |
|---|---|---|
| Reutilizar el búfer de página en el motor | Ilustrado 474 → 438 MB; texto 70 → 37 MB | Se conserva |
| Umbral de 150 MB (un ilustrado, 6 s por página) | 303 → 153 MB, 5 reinicios | Con 4 GB |
| Umbral de 200 MB | 303 → 202 MB, 3 reinicios | Con 8 GB |
| Umbral de 250 MB | 303 → 250 MB, 2 reinicios | Con 16 GB |
| Umbral de 300 MB | 303 → 283 MB, 1 reinicio | Con 32 GB o más |
| Umbral con 5 documentos alternando | 323 MB con cualquiera | Sin efecto: ahí manda el reposo |
| Presupuesto global, 4 PDF de 150 páginas | 4 GB: 454 → 273 MB; 8, 16 y 32 GB: sin cambio | Se conserva como tope |
| Esperar 5 s de quietud para reiniciar el activo | Leyendo sin pausa el pico subía a 438 MB | Descartado: 1 s y sin espera desde 1,5 veces el umbral |
| Agrupar recolecciones al cerrar 10 pestañas | 10 → 1; tiempo detenido 8–12 → 8–10 ms | Se conserva por simplicidad: no ahorra tiempo de forma clara |
| Sin recolección al abrir un PDF grande | 11 ms menos por apertura | Se conserva |

## Modos de lectura

Original 3,4 ms · sepia 7,2 ms · oscuro 6,8 ms · gris suave 6,7 ms por página (mediana), sin memoria adicional. La primera
versión del modo oscuro tardaba 58,9 ms y se reescribió.

Para repetir la comparación de reglas: `THOR_EXPERIMENTOS=1` y las pruebas de `EngineMemoryExperiment`.
