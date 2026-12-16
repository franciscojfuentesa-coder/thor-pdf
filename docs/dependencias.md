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
