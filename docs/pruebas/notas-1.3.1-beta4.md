# Notas y guardado de la 1.3.1 (beta 4)

Medido en la máquina de compilación (Windows, GitHub Actions) el 2026-12-23.

## Guardar sin perder nada

| Caso | Antes (rc.1) | Ahora |
|---|---|---|
| Guardar una copia de un PDF protegido con formulario | Sin contraseña, permisos ni formulario | Conserva todo, también con la vista girada |
| Guardar una copia sin cambios | Documento nuevo | Idéntico al original, byte por byte |
| Firmado, y no se puede agregar al final | Se reescribía y rompía la firma sin avisar | Pregunta antes |
| Certificado que no permite comentar | Se guardaba sin avisar | Pregunta antes |
| Extraer, dividir, combinar… con contraseña, firma o formulario | Los perdía sin avisar | Avisa qué se pierde |
| PDF 1.5 o posterior (tabla de referencias en un flujo) | Archivo que qpdf y pypdf dan por dañado | Correcto; los anteriores se corrigen al guardarlos otra vez |

El último lo provoca PDFium: agrega la tabla sin `/Type /XRef` ni `endobj`.

## Otros lectores

Archivos en `tests/ThorPdf.Engine.Tests/Lectores`. En cada uno se cambió una nota, se agregó otra y se guardó; el resultado se abrió con otros
programas en Linux.

| Origen | qpdf (estricto) | MuPDF | pypdf | Poppler |
|---|---|---|---|---|
| LibreOffice, PyMuPDF, pypdf | Bien | Bien | Bien | Bien |
| Estructura de Acrobat: comprimida, para la web, AES-256, RC4 | Bien | Bien | Bien | Bien |
| Firmado y certificado (pyHanko) | Bien | Bien | Bien | Bien |

En los firmados, pyHanko confirma que lo firmado sigue íntegro y que la firma es válida, y señala cambios posteriores que no reconoce como
permitidos.

**Sin probar:** Adobe Acrobat, Foxit y PDF-XChange (no se pueden ejecutar aquí). Los archivos «de Acrobat» copian su estructura, no los hizo
Acrobat.

## Rendimiento

| Medida | Resultado |
|---|---|
| Listar 10.000 notas en 2.000 páginas | 0,27 s |
| Releer una página tras un cambio (antes se releía todo) | 0,05 ms |
| Buscar en 20.000 comentarios | 0,08 s |
| 133 MB con una nota y un título cambiado: Guardar una copia | 133 MB, 2,0 s |
| El mismo: Guardar como PDF | 133 MB, 1,7 s |
