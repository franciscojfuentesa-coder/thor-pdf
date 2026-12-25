# Registro de riesgos de THOR PDF

Riesgos conocidos y aceptados temporalmente, con su mitigación y la condición para cerrarlos. Revisado en la versión
1.3.6 (2026-12-24).

| # | Riesgo | Nivel residual | Mitigación vigente | Se cierra cuando |
|---|---|---|---|---|
| R1 | Tesseract 5.5.3 con vulnerabilidades conocidas | **Cerrado** (2026-12-23) | Actualizado a 5.5.6 | — |
| R2 | Binarios sin firma Authenticode: Smart App Control los bloquea y SmartScreen avisa | Medio (distribución) | Hashes SHA-256 y atestación de procedencia en cada versión | Resuelto en la Store (firma Microsoft). Para el ZIP, cuando SignPath acepte la postulación |
| R3 | Office y LibreOffice corren fuera del aislamiento al convertir | Medio | Aviso antes de usarlos, macros desactivadas, solo lectura, perfil temporal; PDF → Excel/Word/PowerPoint sin Office | — (riesgo inherente; opcional para el usuario) |
| R4 | Las contraseñas viven como cadenas de .NET que no se pueden borrar a voluntad | Bajo | Búferes nativos borrados; nada en disco, registros ni argumentos (`docs/contrasenas.md`) | — (límite de la plataforma) |
| R5 | Sin ACG ni bloqueo de Win32k en el motor (requieren NativeAOT) | Bajo | AppContainer sin capacidades, Job Object, mitigaciones de proceso | Evaluación de NativeAOT (ADR-0003) |
| R6 | qpdf 12.4.3: la 12.4.4 corrige fallos que un PDF preparado puede provocar ([detalle](pruebas/resultados-1.3.6.md#qpdf-1244-pendiente-de-decisión)) | Bajo (por las notas de la versión, sin reproducir) | Motor aislado: se detiene ese documento, no THOR ni los demás | Al actualizar a la 12.4.4. **Pendiente de decisión de Francisco** |

## R1 — Tesseract: cerrado en 1.3.5

Grype informaba tres avisos de severidad media en libtesseract 5.5.3, corregidos en 5.5.4:

| Aviso | Qué lo provoca | ¿Alcanzable en THOR? |
|---|---|---|
| CVE-2026-119338 | Salida PAGE XML de páginas en hebreo o árabe | No: THOR no usa PAGE XML ni esos idiomas |
| CVE-2026-119339 | Cargar un archivo de idioma preparado | No: los de THOR están fijados por SHA-256 |
| CVE-2026-119340 | Cargar un archivo de idioma preparado | No: igual que el anterior |

Los tres no eran alcanzables, pero las versiones posteriores corrigen otros fallos que sí podían importar: 5.5.4, un uso
después de liberar al reemplazar palabras con varios idiomas (THOR reconoce español e inglés a la vez), y 5.5.6, errores de memoria y
bucles con **imágenes** preparadas.

**Por qué ahora:** el riesgo se aceptó el 2026-12-17 porque el proyecto no había publicado un instalador de Windows posterior a 5.5.3.
El 2026-12-19 publicó el de 5.5.6 y la vigilancia semanal lo mostró el 2026-12-21.

**Qué se comprobó:** instalador del repositorio oficial con el SHA-256 que publica GitHub (no está firmado con Authenticode, como el
anterior; THOR no lo ejecuta, solo extrae sus bibliotecas); mismas funciones exportadas; los sustitutos sin red de libcurl y libarchive
siguen cubriendo todo lo que pide; pruebas de OCR y autoprueba del aislamiento. El instalador ya no trae libexpat entre lo que
necesita Tesseract, ni JBIG-KIT, y libssh2 sigue sin distribuirse.

**Riesgo que queda:** el propio de procesar imágenes con código nativo. Se mantienen las mitigaciones:

1. El OCR solo corre cuando el usuario lo pide, en su propio motor aislado (AppContainer sin capacidades: sin red ni archivos), que se
   cierra al terminar.
2. Un fallo del OCR no afecta al documento ni al resto de THOR.
3. Tesseract recibe píxeles dibujados por PDFium, no los archivos de imagen originales.
4. Los datos de idioma están fijados por SHA-256.

### Seguimiento

`.github/workflows/vigilancia.yml` compara cada lunes la versión fijada con la última publicada, y Grype revisa la SBOM.
