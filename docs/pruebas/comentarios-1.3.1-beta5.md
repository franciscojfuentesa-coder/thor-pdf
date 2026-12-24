# Comentarios en la 1.3.1 (beta 5)

Medido en la máquina de compilación (Windows, GitHub Actions) el 2026-12-24.

## Cómo quedan en el PDF

- **Respuesta:** una nota que apunta a su comentario (`/IRT`), como la define ISO 32000.
- **Estado:** una nota oculta con `/State` y `/StateModel /Review`, su autor y su fecha. Cada cambio de una persona responde al anterior suyo; así
  se conserva el historial. Reabierto se escribe `None`, el valor estándar de «sin estado».
- PDFium no puede escribir enlaces. THOR deja una marca al azar en el nombre de una clave y, en el PDF ya generado, la cambia por el enlace sin
  mover un byte. Si algo no es como se esperaba, no guarda.

## Otros lectores

En cada archivo se agregaron dos respuestas y tres estados, se deshizo una respuesta más y se guardó. Se comprobó con THOR y con otros programas.

| Origen | THOR al reabrir | qpdf (estricto) | MuPDF, pypdf y Poppler | Enlaces |
|---|---|---|---|---|
| LibreOffice, PyMuPDF, pypdf | Bien | Bien | Bien | Correctos |
| Estructura de Acrobat: comprimida, para la web, AES-256, RC4 | Bien | Bien | Bien | Correctos |
| Guardado con la rc.1 (tabla dañada) | Bien, reparado | Bien | Bien | Correctos |
| Firmado y certificado que admite comentarios (pyHanko) | Bien | Bien | Bien | Correctos |
| Certificado que no los admite | THOR pregunta antes de guardar | — | — | — |

En los firmados, pyHanko confirma que lo firmado sigue íntegro y que la firma es válida, y señala cambios posteriores que no reconoce como permitidos.

## Rendimiento

| Medida | Resultado |
|---|---|
| Dibujar una página, sin y con conversaciones | 1,0 y 0,9 ms |
| Responder (motor) | 0,16 ms |
| Guardar 2.000 respuestas nuevas en 2.000 páginas | 1,2 s |
| Abrir el panel con 10.000 notas (4.000 comentarios) en 2.000 páginas | 0,28 s |
| Filtrar · saltar al siguiente pendiente · responder, con esa lista | 31 · 23 · 70 ms |
| Memoria de la ventana (.NET): panel cerrado, abierto, cerrado otra vez | 79,6 · 84,7 · 80,6 MB |
| Memoria privada de todo el proceso, en los mismos momentos | 196 · 212 · 223 MB |
| Motor al recorrer 2.000 páginas: abierto, tras 1.000, tras 2.000 | 153 · 159 · 159 MB |

La memoria privada no baja al cerrar el panel: incluye las páginas dibujadas durante la prueba y lo que Windows y .NET retienen para volver a usar. La
lista en sí se libera.

## Límites

- **Sin probar:** Adobe Acrobat, Foxit y PDF-XChange (no se pueden ejecutar aquí).
- THOR solo pone «Completado» y «Reabierto». Los demás estados se leen y se muestran, pero no se eligen.
- Al reabrir, otros lectores pueden mostrar «Ninguno» en lugar de «Reabierto».
- Si el comentario viene sin `/Type` (opcional; pypdf lo omite), las respuestas que le puso **otro** programa se ven sueltas. Con las de THOR no pasa:
  lo agrega al guardar.
- Al combinar varios archivos se conservan los comentarios, no la contraseña, la firma ni el formulario. THOR lo avisa.
