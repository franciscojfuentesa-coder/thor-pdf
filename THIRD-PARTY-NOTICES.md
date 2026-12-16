# Avisos de terceros — THOR PDF 0.1.0-alpha.15

THOR PDF se distribuye bajo la licencia Apache-2.0 (archivo `LICENSE`). Incluye o usa los siguientes componentes:

| Componente | Uso | Licencia | Origen |
| --- | --- | --- | --- |
| .NET Runtime y Windows Desktop Runtime (WPF) | Ejecución de la aplicación (incluido en la versión portable) | MIT | https://github.com/dotnet/runtime, https://github.com/dotnet/wpf |
| PDFium | Motor de lectura y renderizado PDF | BSD-3-Clause y Apache-2.0 (ver `LICENSE-pdfium.txt` y carpeta `licenses`) | https://pdfium.googlesource.com/pdfium |
| pdfium-binaries | Compilación binaria de PDFium sin V8 | MIT (scripts de compilación) | https://github.com/bblanchon/pdfium-binaries |

El ícono de la aplicación (`assets/thor-pdf-icon-original.png`) fue aportado por el autor del proyecto y se distribuye con la misma licencia.

Solo para desarrollo (no se distribuyen): xUnit (Apache-2.0), Microsoft.NET.Test.Sdk (MIT).

Las licencias exactas de cada versión se verifican al fijarla y se registran en `docs/dependencias.md`.

## qpdf

- Proyecto: https://github.com/qpdf/qpdf — Licencia: Apache-2.0 (texto incluido como LICENSE-qpdf.txt).
- Uso: API en C de libqpdf, cargada dentro del motor aislado, para cifrar documentos (AES-256).
- Se distribuye la compilación oficial mingw64 para Windows con sus dependencias (bibliotecas de ejecución de
  GCC/MinGW, zlib, libjpeg), cada una con su propia licencia libre incluida en el paquete de qpdf.
