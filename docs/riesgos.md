# Registro de riesgos de THOR PDF

Riesgos conocidos y aceptados temporalmente, con su mitigación y la condición para cerrarlos. Revisado en la versión
1.0.0-rc.1 (2026-12-17).

| # | Riesgo | Nivel residual | Mitigación vigente | Se cierra cuando |
|---|---|---|---|---|
| R1 | Tesseract 5.5.3 y dos bibliotecas de su instalador (libexpat, libssh2) con vulnerabilidades conocidas | Bajo-medio | Ver detalle abajo | Exista un instalador oficial de Windows ≥ 5.5.4 (vigilancia semanal) o se compile Tesseract en el CI |
| R2 | Binarios sin firma Authenticode: Smart App Control los bloquea y SmartScreen avisa | Medio (distribución) | Hashes SHA-256 y atestación de procedencia en cada versión | Firma con SignPath Foundation (etapa 5) |
| R3 | Office y LibreOffice corren fuera del aislamiento al convertir | Medio | Aviso antes de usarlos, macros desactivadas, solo lectura, perfil temporal; PDF → Excel/Word/PowerPoint sin Office | — (riesgo inherente; opcional para el usuario) |
| R4 | Las contraseñas viven como cadenas de .NET que no se pueden borrar a voluntad | Bajo | Búferes nativos borrados; nada en disco, registros ni argumentos (`docs/contrasenas.md`) | — (límite de la plataforma) |
| R5 | Sin ACG ni bloqueo de Win32k en el motor (requieren NativeAOT) | Bajo | AppContainer sin capacidades, Job Object, mitigaciones de proceso | Evaluación de NativeAOT (ADR-0003) |

## R1 — Tesseract: vulnerabilidades pendientes

Grype (sobre la SBOM de 0.4.0-beta.9) informa 31 avisos en tres componentes de la carpeta `ocr`:

| Componente | Versión | Avisos | Corregidos en | Ejemplos |
|---|---|---|---|---|
| libtesseract | 5.5.3 | 3 medios | 5.5.4 | CVE-2026-119338, CVE-2026-119339, CVE-2026-119340 |
| libexpat | 2.8.2 | 18 (13 altos, 5 medios) | 2.8.4 a 2.11.0, o sin corrección publicada | CVE-2026-76641, CVE-2026-77214, CVE-2026-117610, CVE-2026-66046 |
| libssh2 | 1.11.1 | 10 (1 crítico, 8 altos, 1 medio) | sin corrección publicada | CVE-2026-7598 (crítico), CVE-2026-55200 |

**Por qué no se actualiza:** Tesseract 5.5.4 (que corrige 17 avisos) y 5.5.5 están publicados como código fuente,
pero el proyecto no publicó un instalador de Windows posterior a 5.5.3 (el que THOR fija y verifica por SHA-256).
THOR no usa binarios de terceros sin origen verificable.

### Aplicabilidad real en THOR

- **libssh2** se carga solo porque libcurl la necesita; Tesseract usa libcurl para leer imágenes desde una URL. THOR
  entrega cada página como píxeles en memoria (`TessBaseAPISetImage`) y nunca usa entradas por URL ni por archivo.
  Además, el motor no tiene red. **No alcanzable.**
- **libexpat** la usan bibliotecas de formatos de archivo (libarchive) que THOR no usa con datos del documento: los
  datos de idioma son archivos fijos verificados por SHA-256. **No alcanzable con un documento.**
- **libtesseract 5.5.3:** según las notas de 5.5.4, las correcciones tratan de lecturas fuera de rango con cadenas
  UTF-8 truncadas, datos de modelo malformados, la salida PAGE XML y un uso después de liberar al reemplazar palabras
  con varios idiomas. THOR no carga modelos de terceros (fijos y verificados) ni usa PAGE XML, pero **sí reconoce con
  dos idiomas a la vez (español + inglés) sobre imágenes que vienen del documento**: un documento preparado podría,
  en teoría, provocar un fallo de memoria en el OCR. **Parcialmente alcanzable.**

### Mitigaciones vigentes

1. El OCR solo corre cuando el usuario lo pide, nunca al abrir un documento.
2. Corre en **su propio motor aislado** (AppContainer sin capacidades: sin red, sin acceso a los archivos ni al
   registro del usuario; un único proceso, 2 GiB de memoria como máximo), que se cierra al terminar. La autoprueba
   de 0.4.0-beta.7 lo verificó en Windows con Tesseract cargado.
3. Un fallo del OCR no afecta al documento ni al resto de THOR: se informa y el original no cambia.
4. Las imágenes que recibe Tesseract son píxeles dibujados por PDFium, no los archivos de imagen originales.
5. Los datos de idioma están fijados por SHA-256.

**Nivel residual: bajo-medio.** Un atacante necesitaría un fallo de Tesseract explotable con píxeles y, además, salir
de un AppContainer sin capacidades.

### Evaluación para la publicación pública (1.0)

| Criterio | Evaluación |
|---|---|
| Probabilidad | Baja: requiere un documento preparado, que el usuario ejecute OCR sobre él y un fallo de Tesseract explotable con píxeles. |
| Impacto si ocurre | Limitado: el código corre en un AppContainer sin red ni acceso a archivos, en un proceso propio que se cierra al terminar. Para pasar de ahí haría falta además un fallo de Windows. |
| Alternativas | Esperar un instalador oficial ≥ 5.5.4 (sin fecha) o compilar Tesseract en el CI (trabajo adicional, sin costo). Quitar el OCR de 1.0 eliminaría una función ya validada. |
| Transparencia | Riesgo declarado en SECURITY.md, en este registro y en la SBOM de cada versión. |

**Recomendación: aceptar el riesgo para 1.0**, manteniendo la vigilancia semanal y actualizando apenas exista un
binario oficial verificable.

**Decisión: riesgo aceptado para 1.0** por el autor, Francisco Caudillo Fuentes, el 2026-12-17.

### Seguimiento

- `.github/workflows/vigilancia.yml` compara cada lunes la versión fijada con la última publicada y lista los archivos
  de la última versión (aparecerá el instalador de Windows cuando exista); Grype revisa la SBOM publicada.
- Alternativa si el instalador no llega: compilar Tesseract 5.5.x en el CI desde el código fuente, sin libcurl ni
  libarchive (como ya se hace con el traductor). Requiere una decisión, porque amplía el mantenimiento.
