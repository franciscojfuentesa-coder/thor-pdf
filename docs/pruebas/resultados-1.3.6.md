# 1.3.6: resultados de la versión definitiva

Fecha: 2026-12-24. **Preparada, sin fusionar ni publicar.** Francisco aprobó la beta.3.1 y autorizó pasar a la definitiva sin versión candidata.

El programa es el de la beta.3.1 (commit e82b8b3). Solo cambian el número de versión y los textos de la documentación: `src`, `tests` y `native` son idénticos.

## Compilación definitiva

[51702933113](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51702933113), commit 7235120. Correcta. Lo posterior es solo documentación.

| Control | Resultado |
|---|---|
| Pruebas de lógica, motor y ventana | 173 + 164 + 206 = **543 de 543** (la 1.3.5 tenía 432) |
| Vulnerabilidades en paquetes NuGet | 0, en los siete proyectos |
| Vulnerabilidades en la lista de componentes (Grype, base del 2026-12-24) | 0, en 28 componentes |
| Versiones nuevas de los motores | **qpdf 12.4.4 corrige fallos de seguridad**: ver abajo. PDFium 8230 (se usa 8206), sin revisar sus cambios. Tesseract, al día |
| Paso de publicación | Omitido, como corresponde |
| Paquete portátil | 137,3 MB, igual que la 1.3.5 |

Mediciones de esta compilación (varían de una máquina a otra): abrir 2.000 páginas, 17 ms; dibujar una página, 1,5 ms de mediana y 3,4 de p95; memoria privada al abrir, tras 2.000 páginas y al cerrar, 158, 165 y 153 MB; guardar una copia de 133 MB, 1,9 s.

### qpdf 12.4.4, pendiente de decisión

THOR usa la 12.4.3. La 12.4.4 salió el 2026-12-20 y sus [notas](https://github.com/qpdf/qpdf/blob/v12.4.4/manual/release-notes.rst) describen fallos que un PDF preparado puede provocar. Grype todavía no los informa. Lectura de las notas, sin haber reproducido ninguno:

- **Los que podrían alcanzar a THOR** agotan la pila, la memoria o el procesador al leer. El efecto sería que ese documento no abra, no se guarde o demore: el motor está aislado y los demás documentos siguen.
- **El de uso de memoria liberada** exige desactivar la recuperación de archivos dañados, y THOR no lo hace. Los de linealización y los de la línea de comandos son de funciones que THOR no usa.

No se actualizó, porque el encargo es conservar exactamente lo validado.

## Los 16 puntos

| ID | Mejora | Resultado | Implementado en | Falta comprobar fuera de GitHub |
|---|---|---|---|---|
| T74 | Archivos grandes | Medido y mejorado | beta.1 | — |
| T75 | Guardado comprobado antes de reemplazar | Implementado | beta.1 | — |
| T76 | Problemas al guardar y archivos eliminados | Implementado | beta.1 | — |
| T77 | Cambios hechos por otro programa | Implementado | beta.1 | — |
| T78 | Cierre y recuperación | Ampliado | beta.1 | Apagado real de Windows |
| T09, T70 | Navegación y orden del dibujo | Mejorado | beta.2 | Equipo físico |
| T68, T71, T72, T73 | Pestañas, memoria, arranque y tamaño | Medidos: ya estaban bien | beta.2 | Equipo físico |
| T44 | Avisos de lo que se perdería | Implementado | beta.3 | — |
| T46 | Exportar sin Office | Verificado; README corregido | beta.3 | Abrir en Microsoft Office |
| T82 | Limpieza e informe | Defecto corregido | beta.3 y 3.1 | — |
| T83 | Otros lectores | Verificado con siete programas | beta.3 | Lectores de Windows |
| T84 | Distribución y accesibilidad | Defectos corregidos | beta.3 | Narrador, instalación y actualización |

Francisco aprobó las tres betas. Ningún punto quedó bloqueado ni aplazado. Detalle: [beta.1](integridad-1.3.6-beta1.md), [beta.2](rendimiento-1.3.6-beta2.md), [beta.3 y 3.1](avisos-1.3.6-beta3.md).

## Frente a la 1.3.5

Medido en la beta.3, nueve rondas alternadas en la misma máquina; no se repitió en la definitiva. PDF de 100 páginas con imágenes, 99 MB.

| | 1.3.5 | 1.3.6 (beta.3) |
|---|---|---|
| Saltar a una página, ms | 204 | 111 |
| Memoria máxima al guardar, MB | 518 | 373 |
| Abrir, ms | 344 | 378 |
| Primera página, ms | 412 | 437 |
| Guardar, ms | 752 | 781 |

Mejora la navegación y la memoria; **abrir y guardar ese documento demoran entre 25 y 35 ms más.**

## Validaciones externas pendientes

- [ ] Abrir en Microsoft Office los archivos exportados a Word, Excel y PowerPoint.
- [ ] Notas, respuestas y sellos en Adobe, Edge, Foxit, PDF-XChange y SumatraPDF.
- [ ] Narrador y Accessibility Insights.
- [ ] Escalado de 150 y 200 % en una pantalla real, y dos monitores con escalas distintas.
- [ ] Usuario estándar de Windows.
- [ ] Equipo físico: arranque, memoria y navegación. Repetir la medición del PDF de cuatro páginas con contraseña.
- [ ] Apagar o reiniciar Windows con cambios sin guardar.
- [ ] Paquete de la Store: instalación limpia, asociación de los PDF y actualización desde la versión anterior, conservando preferencias, recientes y firma guardada.

Quedan aquí las que no consta que se hayan hecho. Si Francisco hizo alguna, basta con que lo diga para marcarla.

## Limitaciones

- **Nota en una página girada:** algunos lectores no dibujan su ícono. Candidato para la 1.3.7.
- **Limpieza:** no revisa el contenido visible. Con más de 1.000.000 de objetos, la verificación es parcial y el informe lo dice.
- **Copia limpiada ilegible:** no se guarda; ese caso no se pudo provocar en una prueba.
- **Exportar a Word:** sin imágenes ni colores. Lo pendiente de Word y Excel está en la [hoja de ruta](../hoja-de-ruta.md), para la 1.3.9.
- **ZIP portable:** sin firma digital; Windows puede bloquearlo.

## Para publicar

Falta la autorización expresa de Francisco. Fusionar en `main` compila de nuevo y publica: el archivo publicado será el de esa compilación, no el de esta. Antes: cambiar la base del
pull request #17 a `main`, y ajustar la fecha del `CHANGELOG.md` si se publica otro día.
