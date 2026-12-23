# Pasos lentos del desplazamiento y miniaturas (1.3.1 beta 2.1)

La comparación de la beta 2 mostró pasos aislados más lentos que en la beta 1 y se atribuyeron a las miniaturas. Aquí se comprobó:
la misma ventana, 1.500 pasos por fila (5 vueltas de 300, en orden alternado y con una vuelta previa descartada), en la máquina de
compilación.

| Documento | Variante | Mediana | p95 | p99 | Más de 16 ms |
|---|---|---|---|---|---|
| Fotos (60 páginas) | Como está | 0,31 ms | 1,6 | 2,6 | 4 |
| Fotos | Panel lateral cerrado | 0,31 | 1,7 | 2,8 | 2 |
| Fotos | Sin marcar la miniatura | 0,30 | 1,6 | 2,5 | 0 |
| Fotos | Sin miniaturas de reserva | 0,33 | 1,6 | 2,3 | 3 |
| Texto (2.000 páginas) | Como está | 0,45 | 1,8 | 4,9 | 4 |
| Texto | Panel lateral cerrado | 0,46 | 2,0 | 6,0 | 1 |
| Texto | Sin marcar la miniatura | 0,47 | 1,9 | 4,8 | 4 |
| Texto | Sin miniaturas de reserva | 0,46 | 2,0 | 5,0 | 1 |

- En ninguno de los 8 pasos más lentos de cada fila cambió la cantidad de miniaturas en pantalla.
- Sin panel lateral la mediana, el p95 y el p99 son los mismos. Los pasos de más de 16 ms son entre 0 y 4 de cada 1.500: muy pocos
  para distinguir las variantes.
- Muchos de los más lentos coinciden con una pausa de la recolección de memoria de .NET o con la llegada de una página nueva.

Conclusión: no se cambió nada. Ninguna variante demostró una mejora y cada una quitaría algo (la marca de la página actual o la reserva
de miniaturas).
