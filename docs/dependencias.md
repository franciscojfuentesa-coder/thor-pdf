# Inventario de dependencias

Toda dependencia nueva se registra aquí antes de añadirse, con licencia, origen y justificación. La SBOM (CycloneDX) se genera en cada compilación.

| Dependencia | Versión | Tipo | Licencia | Se distribuye | Verificación |
| --- | --- | --- | --- | --- | --- |
| .NET SDK / Runtime | 10.0 (LTS) | Plataforma | MIT | Sí (portable) | Firmado por Microsoft |
| PDFium (pdfium-binaries) | chromium/8206 (PDFium 161.0.8206.0), sin V8 ni XFA; fijada en `native/pdfium/pdfium.lock.json` | Nativa | BSD-3 / Apache-2.0 | Sí | SHA-256 fijado |
| PDFium para Android (experimental) | La misma, para ARM64; fijada en `native/pdfium/pdfium-android.lock.json` | Nativa | BSD-3 / Apache-2.0 | Solo en el APK | SHA-256 fijado del paquete y de la biblioteca. x64 solo para el emulador de las pruebas |
| .NET para Android (componente del SDK) | La del SDK 10.0 | Plataforma | MIT | Solo en el APK | Firmado por Microsoft. Incluye el compilador de Android `r8` (BSD-3), que no se distribuye |
| xunit | 2.9.3 | Pruebas | Apache-2.0 | No | Archivo de bloqueo NuGet |
| xunit.runner.visualstudio | 2.8.2 | Pruebas | Apache-2.0 | No | Archivo de bloqueo NuGet |
| Microsoft.NET.Test.Sdk | 17.12.0 | Pruebas | MIT | No | Archivo de bloqueo NuGet |

El programa no usa paquetes NuGet: los de la tabla son solo de las pruebas. qpdf, Tesseract y Bergamot se detallan abajo.

## qpdf (desde 0.3.0-alpha.16)

- Versión 12.4.4. Origen: versiones oficiales de https://github.com/qpdf/qpdf, paquete `qpdf-<versión>-mingw64.zip`.
- Verificación: `native/fetch-qpdf.ps1` compara el SHA-256 con el bloqueo `native/qpdf/qpdf.lock.json` o, la primera
  vez, con el resumen que GitHub publica para el archivo.
- Uso: solo la API en C (`qpdf_read_memory`, `qpdf_set_r6_encryption_parameters2`, `qpdf_write`) dentro del motor aislado.

## Tesseract OCR (desde 0.4.0-alpha.3)

- Origen: instalador oficial para Windows x64 publicado en https://github.com/tesseract-ocr/tesseract/releases
  (versión 5.5.6) y datos de idioma de https://github.com/tesseract-ocr/tessdata_fast (commit fijado).
- Verificación: `native/fetch-tesseract.ps1` comprueba el SHA-256 del instalador y de cada archivo de idioma contra
  `native/tesseract/tesseract.lock.json`. El instalador no se ejecuta: se abre con 7-Zip y se copian solo las 30 DLL
  que necesita libtesseract (lista fija en el bloqueo, calculada a partir de sus importaciones); se omiten las
  herramientas de entrenamiento.
- Ubicación: carpeta `ocr` junto al programa; qpdf va en su propia carpeta `qpdf` (sus bibliotecas MinGW tienen los
  mismos nombres con versiones distintas). Ninguna DLL de MinGW queda en la carpeta principal, porque en la versión
  instalada (MSIX) Windows busca primero allí. Cada motor se carga con búsqueda restringida a su carpeta y a System32.
- Nota: libcurl y libarchive son dependencias de libtesseract (lectura de imágenes por URL o comprimidas) que THOR PDF no usa:
  se distribuyen sustitutos propios sin red, y no las bibliotecas que solo ellas necesitaban (libssh2 y otras).

## Traductor local: bergamot-translator (desde 0.4.0-alpha.7)

- Origen del motor: https://github.com/mozilla/translations (commit fijado), compilado en CI por
  `native/build-bergamot.ps1` (en caché mientras no cambien sus fuentes). Modelos base inglés↔español descargados del
  servicio de modelos de Firefox y verificados por tamaño y SHA-256 contra `native/bergamot/bergamot.lock.json`.
- En tiempo de ejecución, el motor aislado vuelve a verificar cada archivo de modelo contra `traductor/manifest.json`
  antes de cargarlo. Decisión y hallazgos: `docs/adr/0007-traductor-local-bergamot.md`.
- Nota: pcre2 lo descarga la propia compilación de ssplit-cpp (versión fijada en su CMake) al construir el motor.


## Cadena de suministro (desde 0.4.0-beta.8)

| Control | Dónde | Qué hace |
|---|---|---|
| Versiones y hashes fijados | `native/*.lock.json`, `Directory.Packages.props` | Cada descarga se verifica con SHA-256; si no coincide, la compilación se detiene. |
| Caché de compilación verificada | `native/build-bergamot.ps1` | Al restaurar la caché del traductor se comprueban el SHA-256 del motor (anotado al compilarlo) y de cada modelo (contra el bloqueo). Si algo no coincide, se recompila. Las cachés de pull requests no se usan en `main`. |
| SBOM | `tools/New-Sbom.ps1` → `THOR-PDF-<versión>-sbom.cdx.json` en cada versión | Inventario CycloneDX 1.5 de lo que realmente se publica: cada DLL nativa con versión, SHA-256 y CPE (cuando existe); los paquetes de .NET incluidos; datos de idioma y modelos. Su hash va en `SHA256SUMS.txt`. |
| Vulnerabilidades (cada compilación) | `build.ps1`, trabajo `scan` del CI | `dotnet list package --vulnerable` (avisos de GitHub para NuGet) detiene la compilación. Grype revisa la SBOM (NVD y avisos de GitHub): informe completo en el resumen; bloquea la publicación si hay una vulnerabilidad crítica con corrección disponible. |
| Vulnerabilidades (cada semana) | `.github/workflows/vigilancia.yml` | Grype sobre la SBOM de la última versión publicada y comparación de PDFium, qpdf y Tesseract con su última versión. |
| Actualizaciones propuestas | `.github/dependabot.yml` | Acciones de GitHub y paquetes NuGet, semanal, siempre por pull request con CI. |
| Compilación en GitHub | `.github/workflows/ci.yml` | Acciones fijadas por hash de commit; permisos de solo lectura salvo la publicación; credenciales no persistidas; atestación de procedencia (Sigstore) del ZIP y la SBOM, verificable con `gh attestation verify <archivo> --repo franciscojfuentesa-coder/thor-pdf`. |

### Procedimiento para actualizar una dependencia nativa

1. Revisar las notas de la nueva versión (seguridad incluida) y su licencia.
2. Cambiar en el archivo de bloqueo la versión, la URL y el SHA-256 publicado por el proyecto (o calculado sobre la
   descarga oficial y contrastado con el resumen de GitHub).
3. Ejecutar el CI: la compilación verifica el hash, las pruebas y la SBOM; Grype revisa la nueva versión.
4. Registrar el cambio en CHANGELOG.md y probar en Windows Sandbox la función afectada (abrir, OCR, traducir…).

La fijación de versiones no frena los parches: la vigilancia semanal y Dependabot avisan, y el cambio es un archivo de
bloqueo más una ejecución del CI.
