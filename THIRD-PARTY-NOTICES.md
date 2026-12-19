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

- Proyecto: https://github.com/qpdf/qpdf — Licencia: Apache-2.0 (texto incluido como qpdf\LICENSE-qpdf.txt).
- Uso: API en C de libqpdf, cargada dentro del motor aislado, para cifrar documentos (AES-256).
- Se distribuye la compilación oficial mingw64 para Windows con sus dependencias (bibliotecas de ejecución de
  GCC/MinGW, zlib, libjpeg), cada una con su propia licencia libre incluida en el paquete de qpdf.

## Tesseract OCR (carpeta `ocr`)

- Proyecto: https://github.com/tesseract-ocr/tesseract — Licencia: Apache-2.0 (texto incluido como `ocr/LICENSE-tesseract.txt`).
- Datos de idioma (`ocr/tessdata/spa.traineddata`, `eng.traineddata`): https://github.com/tesseract-ocr/tessdata_fast — Apache-2.0.
- Uso: API en C de libtesseract, cargada dentro del motor aislado, para reconocer texto de páginas escaneadas.
- Las DLL provienen del instalador oficial para Windows x64 (compilado con MinGW-w64/MSYS2) y son bibliotecas
  libres con sus propias licencias: Leptonica (BSD-2-Clause), libpng (libpng), libjpeg-turbo (IJG/BSD), libtiff
  (libtiff), libwebp (BSD-3-Clause), giflib (MIT), OpenJPEG (BSD-2-Clause), JBIG-KIT (GPL-2.0 o posterior), LERC
  (Apache-2.0), zlib (zlib), xz/liblzma (dominio público/0BSD), zstd (BSD-3-Clause), libdeflate (MIT) y las
  bibliotecas de ejecución de GCC/MinGW-w64 (GPL-3.0 con excepción de biblioteca de ejecución; winpthreads:
  MIT/BSD). Los textos completos están en los proyectos de origen y en https://packages.msys2.org.
- Desde la 1.2, `ocr/libcurl-4.dll` y `ocr/libarchive-13.dll` son sustitutos mínimos propios de THOR PDF (Apache-2.0,
  código en `native/tesseract/stubs`): Tesseract solo los usaría para leer imágenes desde internet o idiomas
  comprimidos, así que no se distribuyen libcurl, libarchive ni las bibliotecas que solo ellas necesitaban. A
  `libstdc++-6.dll` se le quitan los símbolos de depuración (`objcopy --strip-debug`); su código no cambia.

## Traductor local (carpeta `traductor`)

- Motor: bergamot-translator y Marian (fork de Mozilla), https://github.com/mozilla/translations — MPL-2.0 (Marian: MIT).
  Incluye, enlazados estáticamente: SentencePiece (Apache-2.0), intgemm (MIT), onnxjs/Eigen (MIT / MPL-2.0),
  ssplit-cpp (Apache-2.0), PCRE2 (BSD-3-Clause con excepción), ruy y simd_utils (Apache-2.0 / zlib).
- Modelos inglés↔español (versión base) de Firefox Translations — MPL-2.0 (ver `traductor/LICENSE-modelos.txt`).
- El código fuente correspondiente está en el commit indicado en `native/bergamot/bergamot.lock.json`; el puente de
  THOR PDF está en `native/bergamot/`.
