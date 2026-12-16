# Inventario de dependencias

Toda dependencia nueva se registra aquí antes de añadirse, con licencia, origen y justificación. El SBOM CycloneDX se generará automáticamente a partir de la iteración 2.

| Dependencia | Versión | Tipo | Licencia | Se distribuye | Verificación |
| --- | --- | --- | --- | --- | --- |
| .NET SDK / Runtime | 10.0 (LTS) | Plataforma | MIT | Sí (portable) | Firmado por Microsoft |
| PDFium (pdfium-binaries) | chromium/8193 (PDFium 160.0.8193.0), sin V8 ni XFA; fijada en `native/pdfium/pdfium.lock.json` | Nativa | BSD-3 / Apache-2.0 | Sí | SHA-256 fijado |
| xunit | 2.9.3 | Pruebas | Apache-2.0 | No | Archivo de bloqueo NuGet |
| xunit.runner.visualstudio | 2.8.2 | Pruebas | Apache-2.0 | No | Archivo de bloqueo NuGet |
| Microsoft.NET.Test.Sdk | 17.12.0 | Pruebas | MIT | No | Archivo de bloqueo NuGet |

La aplicación y el motor no usan paquetes NuGet de terceros en esta alfa.

## qpdf (desde 0.3.0-alpha.16)

- Origen: versiones oficiales de https://github.com/qpdf/qpdf, paquete `qpdf-<versión>-mingw64.zip`.
- Verificación: `native/fetch-qpdf.ps1` compara el SHA-256 con el bloqueo `native/qpdf/qpdf.lock.json` o, la primera
  vez, con el resumen que GitHub publica para el archivo.
- Uso: solo la API en C (`qpdf_read_memory`, `qpdf_set_r6_encryption_parameters2`, `qpdf_write`) dentro del motor aislado.

## Tesseract OCR (desde 0.4.0-alpha.3)

- Origen: instalador oficial para Windows x64 publicado en https://github.com/tesseract-ocr/tesseract/releases
  (versión 5.5.3) y datos de idioma de https://github.com/tesseract-ocr/tessdata_fast (commit fijado).
- Verificación: `native/fetch-tesseract.ps1` comprueba el SHA-256 del instalador y de cada archivo de idioma contra
  `native/tesseract/tesseract.lock.json`. El instalador no se ejecuta: se abre con 7-Zip y se copian solo las 33 DLL
  que necesita libtesseract (lista fija en el bloqueo, calculada a partir de sus importaciones); se omiten las
  herramientas de entrenamiento.
- Ubicación: carpeta `ocr` junto al programa, separada de las DLL de qpdf (mismos nombres, versiones distintas). El
  motor la carga con búsqueda restringida a esa carpeta y a System32.
- Nota: libcurl, libssh2 y libarchive son dependencias de libtesseract (lectura de imágenes por URL o comprimidas);
  THOR PDF no las usa y el motor aislado no tiene red.

