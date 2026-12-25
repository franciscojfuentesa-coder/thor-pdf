# Seguridad de THOR PDF

Estado a la versión 1.3.6. Riesgos aceptados y su mitigación: `docs/riesgos.md`. Este documento describe qué protege THOR PDF, cómo, y qué no protege.

## Modelo

Todo documento se trata como potencialmente malicioso. El proceso principal (broker) lee el archivo y entrega sus
bytes a un **motor aislado** (`ThorPdf.Worker.exe`). Todo lo que interpreta el contenido del PDF corre dentro de ese
motor: PDFium (lectura, dibujo, formularios), qpdf (cifrado, limpieza, reescritura), Tesseract (OCR) y Bergamot
(traducción). El motor corre:

1. En un **AppContainer sin capacidades**: no puede abrir conexiones de red ni leer o escribir los archivos del
   usuario, ni escribir en su registro.
2. En un **Job Object**: un único proceso (no puede crear procesos hijo), memoria máxima de 2 GiB, sin acceso a
   escritorio, portapapeles ni configuración del sistema; se termina al cerrar THOR PDF.
3. Con **mitigaciones fijadas al crearlo**: ASLR de alta entropía, terminación ante corrupción del heap, handles
   estrictos, sin puntos de extensión, sin fuentes ni imágenes remotas.
4. Con **PDFium sin V8**: no hay intérprete de JavaScript. El entorno de formularios se inicia solo para dibujar y
   rellenar campos, sin ninguna función de retorno: las acciones del documento (JavaScript, abrir archivos, enviar
   formularios, abrir enlaces) no se ejecutan.

El broker valida cada mensaje del motor (tamaños, rangos, codificación, que un resultado sea un PDF). Una respuesta
inválida o un tiempo excedido detiene ese motor sin afectar a otras pestañas. Los enlaces solo se abren si el usuario
los confirma, y solo con esquemas permitidos (http, https, mailto). Los adjuntos nunca se abren ni se ejecutan: solo
se pueden guardar.

**Verificación:** Proteger › Seguridad y autoprueba. Desde la 0.4.0-beta.5, la autoprueba carga los
cuatro motores en el proceso aislado antes de las pruebas y muestra cuáles quedaron cargados; después intenta leer el
perfil del usuario, leer la carpeta Documentos, escribir fuera del contenedor, conectarse a internet, crear un proceso
y escribir en el registro. Cada intento debe quedar bloqueado (`PASA`).

## Contraseñas y cifrado

- Cifrado **AES-256** (PDF 2.0, revisión 6) con qpdf. Dos protecciones independientes: contraseña para abrir y
  restricciones con su propia contraseña de permisos.
- THOR avisa cuando una contraseña es **débil** (corta, común, repetitiva o secuencial) y pide confirmación explícita
  para usarla. Recomienda 16 caracteres o más, o una frase de varias palabras. La evaluación ocurre solo en memoria.
- Las contraseñas **no** se escriben en registros, archivos temporales, argumentos de procesos, variables de entorno,
  configuración ni mensajes de error. Viajan al motor por una tubería anónima y los búferes se borran tras usarlos.
  Detalle y límites (cadenas de .NET, archivo de paginación, volcados de memoria): `docs/contrasenas.md`.
- Las restricciones de imprimir, copiar o modificar dependen de que el otro programa las respete; la contraseña para
  abrir sí impide ver el contenido en cualquier programa. Si se olvida la contraseña para abrir, el documento no se
  puede recuperar.

## Ocultar información (redacción)

Cada página con zonas marcadas se convierte en una imagen con las zonas en negro y se le quita todo lo demás: texto
(también la capa invisible del OCR), imágenes originales, dibujos, comentarios y campos. Además se quitan la
información del documento, los metadatos XMP, los datos privados y la estructura de accesibilidad, y qpdf reescribe
el archivo completo sin revisiones anteriores ni objetos sin usar. Al terminar, THOR **busca el texto ocultado en el
resto de la copia** (texto de todas las páginas, comentarios, campos e índice) y avisa si todavía aparece. No revisa
imágenes de otras páginas. El original nunca se modifica.

## Limpieza de datos ocultos

Antes de limpiar, THOR muestra lo que encontró: información del documento, metadatos XMP, datos privados de
aplicaciones, adjuntos, scripts, acciones automáticas, comentarios, índice, campos con datos, firmas digitales y capas
(y cuántas están ocultas). El usuario elige qué hacer con los comentarios, el índice, el formulario (conservar, vaciar
o fijar en la página) y las capas ocultas (convertir en imagen las páginas que las usan). El resultado se verifica y
el informe final dice lo que se quitó, lo que se conservó y **lo que no se pudo analizar o no se revisa** (por
ejemplo, el contenido visible de las páginas, formularios XFA o errores de estructura reparados). THOR no afirma que un
documento quedó completamente limpio.

Desde la 1.3.6 la limpieza recorre todos los objetos del archivo, hasta 1.000.000. Antes no quitaba los adjuntos enlazados solo por `/AF` (por
ejemplo, los de una factura electrónica) ni los metadatos de las imágenes, y el informe no lo decía. Aplicar ocultación no quita adjuntos, capas ni
metadatos: su informe avisa si quedan. **Las versiones hasta la 1.3.5 tienen este defecto.**

El resultado de la comprobación es uno de tres, y solo el primero dice que no se encontró nada:

- **Completa:** se miraron todos los objetos de la copia (en la ocultación, todos los lugares donde el texto podría repetirse).
- **Parcial:** algo quedó sin mirar (demasiados objetos, partes dañadas, adjuntos o capas donde no se busca). No se sabe si queda algo.
- **Fallida:** se encontraron restos o no se pudo abrir la copia. Una copia limpiada que no se puede leer para comprobarla no se guarda.

**Firmas digitales:** limpiar, ocultar, proteger, editar texto u organizar invalidan la firma en la copia, y THOR lo advierte antes. Los
comentarios se agregan detrás de lo firmado, sin tocarlo: la firma sigue siendo válida y el verificador señala que hubo cambios posteriores. Si no
se pueden agregar así, o el autor certificó el documento y no los permite, THOR pregunta antes de guardar.

## Cambios sin guardar

Para recuperarlos si el motor se detiene, se conservan **solo en memoria** (64 MB por documento, 256 MB en total). No se escribe ninguna copia en
el disco.

## Guardado

Se escribe en un temporal de la misma carpeta y solo reemplaza al anterior si pasa la comprobación. Esta la hace el **motor aislado**: recibe un
identificador de solo lectura del temporal, no una ruta, y nada de lo que compara sale de él. Si otro programa cambió el archivo, no se reemplaza.
El motor anota la huella SHA-256 de lo que generó y la compara con la del archivo leído del disco: cubre todos los bytes, también en un documento con
contraseña para abrir, sin conservar la contraseña. La huella está solo en memoria. Lo que no pasa la comprobación solo se puede dejar en una copia
aparte, con un nombre que no exista.

## Programas externos (fuera del aislamiento)

- **PDF → Excel, Word y PowerPoint** se hacen sin Office: el motor aislado entrega las palabras, los dibujos y las
  imágenes con su posición y THOR arma el archivo. Los archivos generados no llevan macros, fórmulas ni metadatos, y solo
  conservan vínculos web y de correo (en Excel, ninguno). Desde la 1.3.9 no incluyen el texto tapado, recortado, invisible
  o de capas apagadas; en las versiones anteriores sí pasaba.
- **Office → PDF** (y PDF → Word, cuando Word está instalado) usa Microsoft Office o LibreOffice instalados por el
  usuario. Esos programas corren **fuera del aislamiento**, con los permisos del usuario (pueden leer sus archivos y
  usar la red). THOR lo advierte antes de la primera conversión de cada sesión, y los abre sin ventana, en solo
  lectura, sin agregarlos a recientes y con las macros desactivadas (Office: `AutomationSecurity = ForceDisable`;
  LibreOffice: perfil temporal nuevo con la seguridad de macros por defecto, que se borra al terminar). Convierta solo
  documentos de confianza.
- THOR nunca descarga ni instala programas.

## Cadena de suministro

Versiones y SHA-256 fijados para cada dependencia, caché de compilación verificada, SBOM en cada versión, revisión
de vulnerabilidades con Grype y `dotnet list package --vulnerable`, Dependabot, acciones de CI fijadas por hash y
atestación de procedencia del ZIP. Detalle: `docs/dependencias.md`.

## Privacidad

Sin telemetría, sin cuentas, sin publicidad, sin conexiones de red propias. El OCR y la traducción funcionan sin
conexión con modelos incluidos y verificados por SHA-256. El texto traducido solo vive en memoria.

## Limitaciones conocidas

- No se aplica ACG (prohibir código dinámico) ni el bloqueo de llamadas Win32k, porque el JIT de .NET los necesita
  (requieren NativeAOT, ADR-0003). LPAC está desactivado por defecto hasta probarlo.
- Las contraseñas existen como cadenas de .NET que no se pueden borrar a voluntad (ver `docs/contrasenas.md`).
- El ZIP portable no está firmado con Authenticode: Smart App Control puede bloquearlo y SmartScreen muestra «Editor desconocido». La
  versión de la Store la firma Microsoft.
- La revisión automática de vulnerabilidades de las bibliotecas nativas depende de su CPE en NVD; PDFium no tiene
  versiones propias en NVD y se revisa por las notas de seguridad de Chromium (vigilancia semanal de versiones).
- La limpieza no revisa el contenido visible; la redacción no revisa imágenes fuera de las zonas marcadas.

## Informar de una vulnerabilidad

Mientras no exista un canal público, informe en privado al responsable del proyecto (por ejemplo, con los avisos de
seguridad privados de GitHub del repositorio). No publique detalles antes de que exista una corrección.
