# ADR-0002: PDFium como motor de render, sin V8

- Estado: aceptada (7 de diciembre de 2026, ligada a D1)

## Decisión

Usar PDFium (BSD-3/Apache-2.0) compilado sin V8 ni XFA, obtenido del proyecto pdfium-binaries y verificado por hash SHA-256 fijado en `native/pdfium/pdfium.lock.json`.

## Motivos

- Licencia compatible con Apache-2.0 (decisión D1: código abierto permisivo). MuPDF (AGPL) queda descartado.
- PDFium está sometido a fuzzing continuo por su uso en Chrome.
- La variante sin V8 elimina por construcción la ejecución de JavaScript del documento.

## Consecuencias y riesgos

- El primer fijado de versión confía en la publicación de pdfium-binaries (confianza en el primer uso). Mitigación prevista para la fase 1: compilar PDFium desde la fuente de Google en CI y comparar.
- Las actualizaciones de seguridad de PDFium exigen actualizar el bloqueo; el proceso se documentará en el manual de mantenimiento.
