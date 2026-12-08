# Avisos de terceros — THOR PDF 0.1.0-alpha.10

THOR PDF se distribuye bajo la licencia Apache-2.0 (archivo `LICENSE`). Incluye o usa los siguientes componentes:

| Componente | Uso | Licencia | Origen |
| --- | --- | --- | --- |
| .NET Runtime y Windows Desktop Runtime (WPF) | Ejecución de la aplicación (incluido en la versión portable) | MIT | https://github.com/dotnet/runtime, https://github.com/dotnet/wpf |
| PDFium | Motor de lectura y renderizado PDF | BSD-3-Clause y Apache-2.0 (ver `LICENSE-pdfium.txt` y carpeta `licenses`) | https://pdfium.googlesource.com/pdfium |
| pdfium-binaries | Compilación binaria de PDFium sin V8 | MIT (scripts de compilación) | https://github.com/bblanchon/pdfium-binaries |

Solo para desarrollo (no se distribuyen): xUnit (Apache-2.0), Microsoft.NET.Test.Sdk (MIT).

Las licencias exactas de cada versión se verifican al fijarla y se registran en `docs/dependencias.md`.
