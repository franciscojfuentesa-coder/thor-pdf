# Rendimiento: 1.3.1 beta 2.1 y beta 3

Mediana de 9 vueltas por versión (3 rondas alternadas en la misma máquina de compilación, sin la vuelta de calentamiento). Fotos: 60
páginas ilustradas. Largo: 2.000 páginas de texto. Cada vuelta, 300 pasos.

| | Fotos β2.1 | Fotos β3 | Largo β2.1 | Largo β3 |
|---|---|---|---|---|
| Abrir hasta ver la página (ms) | 208 | 217 | 174 | 171 |
| Paso de desplazamiento, mediana (ms) | 0,2 | 0,2 | 0,4 | 0,4 |
| Paso, p95 (ms) | 1,5 | 1,4 | 1,8 | 1,6 |
| Paso más lento (ms) | 15,7 | 16,6 | 17,3 | 28,5 |
| CPU al desplazar (%) | 181 | 184 | 207 | 211 |
| Salto a una página lejana (ms) | 119 | 113 | 71 | 61 |
| Memoria de la ventana (MB) | 138 | 142 | 164 | 171 |
| Memoria del motor (MB) | 85 | 82 | 34 | 33 |
| CPU en reposo (ms/s) | 0,0 | 0,0 | 0,0 | 0,0 |

Memoria de la ventana después de cerrar todo: 85 MB y 89 MB.

## Apagado de Windows

Con el mismo mensaje que envía Windows (`WM_QUERYENDSESSION`) y un documento con cambios sin guardar:

- **Beta 2.1:** THOR preguntaba, y aunque se respondiera que no, la ventana se cerraba. WPF no atiende a «Cancelar» durante un apagado.
- **Beta 3:** THOR pide esperar, no se cierra nada y no aparece ninguna pregunta detrás de la pantalla de Windows.
