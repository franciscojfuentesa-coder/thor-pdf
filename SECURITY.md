# Seguridad de THOR PDF

## Modelo

Todo documento se trata como potencialmente malicioso. El proceso principal (broker) lee el archivo y entrega sus bytes a un motor que corre:

1. En un **AppContainer** sin capacidades: no puede abrir conexiones de red ni leer o escribir los archivos del usuario.
2. En un **Job Object**: un único proceso, memoria máxima de 2 GiB, sin acceso a escritorio, portapapeles ni configuración del sistema; se termina al cerrar THOR PDF.
3. Con **creación de procesos hijo prohibida** y mitigaciones fijadas al crearlo (ASLR de alta entropía, terminación ante corrupción del heap, handles estrictos, sin puntos de extensión, sin fuentes ni imágenes remotas).
4. Con **PDFium sin V8**: no hay intérprete de JavaScript. Tampoco se inicializa el entorno de formularios, así que no se ejecutan acciones del documento.

El broker valida cada respuesta del motor (tamaños, rangos, codificación). Una respuesta inválida o un tiempo excedido detiene ese motor sin afectar a otras pestañas.

## Conversiones con programas de oficina

- **PDF → Excel, Word y PowerPoint** se hacen sin Office: el motor aislado entrega las palabras con su posición y THOR
  arma el archivo. Los archivos generados no llevan macros ni metadatos.
- **Office → PDF** (y PDF → Word, si Word está instalado) usa Microsoft Office o LibreOffice instalados por el usuario.
  Estos programas corren **fuera del aislamiento**, con los permisos del usuario. THOR los abre sin ventana, con las
  macros desactivadas (Office: `AutomationSecurity = ForceDisable`; LibreOffice: perfil temporal nuevo, con la
  seguridad de macros por defecto) y sin agregar el archivo a recientes. Convierta solo documentos de confianza.
- THOR nunca descarga ni instala programas de oficina.

## Limitaciones conocidas de la alfa 1

- El aislamiento **no está verificado** hasta registrar la autoprueba en Windows 11 (`docs/pruebas/verificacion-alfa.md`).
- No se aplica ACG (prohibir código dinámico) ni el bloqueo de llamadas Win32k, porque el JIT de .NET los necesita. Se resolverá compilando el motor con NativeAOT (ADR-0003).
- LPAC está desactivado por defecto hasta probarlo.
- Los binarios no están firmados con Authenticode (decisión D4 pendiente). SmartScreen mostrará "Editor desconocido".
- Las acciones de GitHub en CI están fijadas por etiqueta, no por hash.

## Informar de una vulnerabilidad

Mientras no exista un canal público, informe en privado al responsable del proyecto. No publique detalles antes de que exista una corrección.
