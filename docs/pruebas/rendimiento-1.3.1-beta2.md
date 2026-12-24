# 1.3.1 beta 2 frente a beta 1

Medido el 2026-12-23 en una máquina de GitHub Actions (windows-latest), las dos versiones en la misma máquina y alternadas: 3 arranques
por versión, cada uno con una vuelta de calentamiento que se descarta y 3 que cuentan. Son la ventana y los motores reales, movidos por
una prueba; no es un equipo de uso diario ni un monitor físico. «Fotos»: 60 páginas con una imagen grande cada una. Cada vuelta: abrir,
300 pasos de desplazamiento, 5 saltos de página, reposo y cierre.

| Medida (mediana de 9) | Fotos, beta 1 | Fotos, beta 2 | 2.000 págs., beta 1 | 2.000 págs., beta 2 |
|---|---|---|---|---|
| Abrir y ver la primera página (ms) | 295 | 302 | 240 | 240 |
| Paso de desplazamiento, mediana (ms) | 0,4 | 0,4 | 0,6 | 0,6 |
| Paso, percentil 95 (ms) | 1,4 | 2,2 | 1,7 | 2,4 |
| Paso más lento de la serie, mediana (ms) | 8,8 | 17,3 | 19 | 33,5 |
| CPU de la ventana al desplazarse (% de un núcleo) | 288 | 206 | 327 | 237 |
| Saltar a una página lejana (ms) | 135 | 152 | 100 | 60 |
| Memoria privada de la ventana (MB) | 134 | 131 | 156 | 166 |
| Memoria privada del motor (MB) | 75 | 85 | 33 | 34 |
| CPU en reposo (ms por segundo) | 8 | 0 | 8 | 0 |

- El paso más lento de todas las series fue de 33 ms en la beta 1 y 48 ms en la beta 2 (un cuadro a 60 Hz son 17 ms).
- La diferencia viene de la miniatura que sigue a la página: marca una fila al cambiar de página y, al detenerse, mueve la lista y
  dibuja las miniaturas de alrededor (de 6 a 17 en memoria, antes 5, siempre las del comienzo).
- Después de cerrar los documentos: 85 MB en la beta 1 y 84 MB en la beta 2.
