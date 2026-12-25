# 1.3.6: resultados de la versión definitiva

Fecha: 2026-12-25. Francisco aprobó la beta.3.1, autorizó pasar a la definitiva sin versión candidata y, el 2026-12-25, fusionarla y publicarla.

El programa es el de la beta.3.1 (commit e82b8b3): `src` y `tests` son idénticos. Cambian el número de versión, la documentación y **qpdf, de la 12.4.3 a la 12.4.4**, por decisión de Francisco del 2026-12-25.

## Compilación definitiva

[51715028753](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51715028753), commit cca04c8. Correcta. Lo posterior es solo documentación. Reemplaza a la 51702933113 (commit 7235120), que llevaba qpdf 12.4.3.

| Control | Resultado |
|---|---|
| Pruebas de lógica, motor y ventana | 173 + 164 + 206 = **543 de 543** (la 1.3.5 tenía 432) |
| Vulnerabilidades en paquetes NuGet | 0, en los siete proyectos |
| Vulnerabilidades en la lista de componentes (Grype, base del 2026-12-24) | 0, en 28 componentes |
| Versiones nuevas de los motores | qpdf, actualizado a la 12.4.4: ver abajo. PDFium 8230 (se usa 8206), sin revisar sus cambios. Tesseract, al día |
| Paso de publicación | Omitido, como corresponde |
| Paquete portátil | 137,3 MB, igual que la 1.3.5 |

Mediciones de esta compilación (varían de una máquina a otra): abrir 2.000 páginas, 17 ms; dibujar una página, 1,7 ms de mediana y 2,4 de p95; memoria privada al abrir, tras 2.000 páginas y al cerrar, 145, 161 y 149 MB; guardar una copia de 133 MB, 2,1 s (1,9 s en la anterior; guardar una copia sin contraseña no usa qpdf).

### qpdf 12.4.4

La 12.4.4 salió el 2026-12-20. Sus [notas](https://github.com/qpdf/qpdf/blob/v12.4.4/manual/release-notes.rst) describen fallos que un PDF preparado puede provocar en la 12.4.3. Se leyeron las notas; no se reprodujo ninguno.

- **Origen:** paquete oficial `mingw64`. Su SHA-256 coincide con el que publica el proyecto y quedó fijado en `native/qpdf/qpdf.lock.json`. Trae las mismas cuatro bibliotecas; solo cambia `qpdf30.dll`.
- **Los fallos que podrían alcanzar a THOR** agotan la pila, la memoria o el procesador al leer. El de memoria liberada exige desactivar la recuperación de archivos dañados, y THOR no lo hace. Los de linealización y de la línea de comandos son de funciones que THOR no usa.
- **Un cambio de comportamiento:** según las notas, si un campo principal de un formulario mal armado dice depender de otro que no lo reconoce, qpdf quita ese vínculo (no el campo).
- **12.4.3 frente a 12.4.4, en Linux:** se generaron 16 documentos ficticios con cada una (comentarios, texto, imagen, formularios, contraseña, firma, organizar, combinar, comprimir, limpiar y ocultar). Mismos tamaños, salvo 4 bytes en el protegido y editado. Los 16 de la 12.4.4 se abren bien en qpdf, MuPDF, pypdf y Poppler, y las dos firmas de prueba siguen íntegras.

## Los 16 puntos

| ID | Mejora | Resultado | Implementado en | Falta comprobar fuera de GitHub |
|---|---|---|---|---|
| T74 | Archivos grandes | Medido y mejorado | beta.1 | — |
| T75 | Guardado comprobado antes de reemplazar | Implementado | beta.1 | — |
| T76 | Problemas al guardar y archivos eliminados | Implementado | beta.1 | — |
| T77 | Cambios hechos por otro programa | Implementado | beta.1 | — |
| T78 | Cierre y recuperación | Ampliado | beta.1 | Apagado real de Windows |
| T09, T70 | Navegación y orden del dibujo | Mejorado | beta.2 | — |
| T68, T71, T72, T73 | Pestañas, memoria, arranque y tamaño | Medidos: ya estaban bien | beta.2 | — |
| T44 | Avisos de lo que se perdería | Implementado | beta.3 | — |
| T46 | Exportar sin Office | Verificado; README corregido | beta.3 | — |
| T82 | Limpieza e informe | Defecto corregido | beta.3 y 3.1 | — |
| T83 | Otros lectores | Verificado con siete programas | beta.3 | Adobe, Foxit, PDF-XChange y SumatraPDF |
| T84 | Distribución y accesibilidad | Defectos corregidos | beta.3 | Instalación y actualización por la Store |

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

## Validaciones manuales de Francisco

Informadas por Francisco el 2026-12-25 como satisfactorias, **hechas con la beta.3.1**, antes de cambiar qpdf. No entregó cifras.

- [x] Microsoft Office 2021: abre lo exportado, con las limitaciones de conversión ya identificadas (T47 y T48, anotadas para la 1.3.9).
- [x] Compatibilidad con Microsoft Edge.
- [x] Narrador de Windows.
- [x] Dos monitores y escalado.
- [x] Equipo físico y Windows Sandbox.
- [x] Sin internet, OCR y traducción.
- [x] Preferencias, recientes y firmas se conservan.
- [x] Limpieza y ocultación de información.
- [x] Rendimiento y apertura de documentos.

### Por repetir con qpdf 12.4.4

THOR usa qpdf para poner y quitar contraseñas, guardar un PDF protegido, crear campos de formulario, limpiar, ocultar y calcular los avisos de lo que se perdería. Lo demás no pasa por él.

- [ ] Abrir la nueva compilación y un PDF cualquiera: confirma que Windows acepta el archivo nuevo.
- [ ] Proteger un PDF con contraseña, abrirlo en THOR y en Edge; agregar una nota, guardar y reabrir; quitar la contraseña.
- [ ] «Limpiar datos ocultos» en un PDF con adjuntos o comentarios: el informe dice qué se quitó y la copia se abre en Edge.
- [ ] Ocultar una zona con texto: en la copia no se puede buscar ni copiar.
- [ ] Crear un campo de texto y una casilla, guardar, reabrir y rellenarlos.
- [ ] Extraer páginas de un PDF con adjuntos o enlaces internos: aparece el aviso de lo que se perdería.

**Conformidad general:** el 2026-12-25, con esta lista a la vista, Francisco respondió que lo veía bien y autorizó publicar. No detalló cada punto; por eso las casillas siguen sin marcar.

No hace falta repetir Office, Narrador, monitores, OCR, traducción, preferencias ni rendimiento.

## Validaciones externas pendientes

- [ ] Notas, respuestas y sellos en Adobe, Foxit, PDF-XChange y SumatraPDF.
- [ ] Usuario estándar de Windows, si corresponde.
- [ ] Apagar o reiniciar Windows de verdad con cambios sin guardar.
- [ ] Paquete de la Store: instalación limpia, asociación de los PDF y actualización desde la versión anterior.
- [ ] Accessibility Insights: no consta que se haya usado.

## Limitaciones

- **Nota en una página girada:** algunos lectores no dibujan su ícono. Candidato para la 1.3.7.
- **Limpieza:** no revisa el contenido visible. Con más de 1.000.000 de objetos, la verificación es parcial y el informe lo dice.
- **Copia limpiada ilegible:** no se guarda; ese caso no se pudo provocar en una prueba.
- **Exportar a Word:** sin imágenes ni colores. Lo pendiente de Word y Excel está en la [hoja de ruta](../hoja-de-ruta.md), para la 1.3.9.
- **ZIP portable:** sin firma digital; Windows puede bloquearlo.

## Publicación

Fusionar en `main` compila de nuevo: el archivo publicado es el de esa compilación, no el de la 51715028753. El código es el mismo.
