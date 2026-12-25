# Política de privacidad de THOR PDF

[English version below](#english)

Vigente desde: 2026-12-17 · Aplica a THOR PDF 1.0 y posteriores (Microsoft Store y versión portable de GitHub).

## Resumen

**THOR PDF no recopila, no envía y no vende ningún dato.** Todo el procesamiento de documentos ocurre en su equipo.

## Qué datos trata THOR PDF

- **Sus documentos.** Se leen y procesan solo en su equipo, dentro de un motor aislado sin acceso a internet. THOR PDF
  no los copia a ningún servidor ni los guarda fuera de donde usted decida.
- **Cambios sin guardar.** THOR los conserva en memoria (hasta 64 MB por documento y 256 MB entre todos) para recuperarlos si el motor de ese documento se
  detiene. No se escriben en el disco y se olvidan al guardar o cerrar. Si un documento supera el límite, THOR lo avisa y recomienda guardar.
- **Contraseñas de documentos.** Se usan en memoria para abrir o proteger el archivo y no se guardan.
- **Firmas manuscritas guardadas** (opcional). Se guardan en su perfil de Windows, cifradas con la protección de datos
  de Windows (DPAPI), solo si usted decide guardarlas. Al desinstalar la versión de la Store se eliminan.
- **Archivos recientes** (desde la 1.2; se puede desactivar). La pantalla de inicio recuerda la ruta, el nombre y la
  fecha de los últimos 20 PDF abiertos (muestra 10; se puede cambiar) y, desde la 1.3.7, por dónde iba la lectura de cada uno (página, altura, zoom
  y modo de vista) con el tamaño y la fecha del archivo para no equivocarse si cambió. Todo en `%LOCALAPPDATA%\ThorPdf\recientes.json`, solo en su equipo. No
  guarda miniaturas ni contenido. «Quitar de la lista» borra un archivo del registro, «Borrar lista» los borra todos y
  «No recordar archivos recientes» borra la lista y deja de anotar.
- **Preferencias** (desde la 1.3). Idioma, tema, color, modo de lectura, cantidad de recientes, panel lateral, barra de página y, si lo escribe, el nombre para sus comentarios nuevos (que además queda, con la fecha, dentro de los PDF donde los ponga), en
  `%LOCALAPPDATA%\ThorPdf\preferencias.json`, solo en su equipo.
- **Traducciones y texto reconocido (OCR).** Se generan en su equipo con modelos incluidos en la aplicación y no se
  guardan salvo que usted las copie o guarde.

## Qué no hace THOR PDF

- No tiene telemetría, estadísticas de uso, publicidad ni cuentas de usuario.
- No se conecta a internet. La única excepción es que **usted** abra un enlace de un documento: THOR PDF pregunta
  antes y lo abre en su navegador.
- No descarga ni instala componentes por su cuenta.
- Si usted convierte documentos con Microsoft Office o LibreOffice instalados en su equipo, esos programas se rigen
  por sus propias políticas.

## Microsoft Store

Si instala THOR PDF desde la Microsoft Store, Microsoft puede tratar datos de la instalación y las actualizaciones
según su propia declaración de privacidad. THOR PDF no recibe esos datos.

## Contacto

Preguntas o reportes: abra un *issue* en <https://github.com/franciscojfuentesa-coder/thor-pdf/issues>. Para problemas
de seguridad, vea [SECURITY.md](SECURITY.md).

---

**English summary:** THOR PDF does not collect, transmit or sell any data. Documents are processed locally in an
isolated engine without network access. No telemetry, ads or accounts. This program will not transfer any information
to other networked systems unless specifically requested by the user.

---

<a id="english"></a>

# THOR PDF privacy policy

Effective: 2026-12-17 · Applies to THOR PDF 1.0 and later (Microsoft Store and portable version from GitHub).

## Summary

**THOR PDF does not collect, send or sell any data.** All document processing happens on your computer.

## What data THOR PDF handles

- **Your documents.** They are read and processed only on your computer, inside an isolated engine with no internet
  access. THOR PDF does not copy them to any server or store them anywhere other than where you choose.
- **Document passwords.** They are used in memory to open or protect the file and are not stored.
- **Saved handwritten signatures** (optional). They are stored in your Windows profile, encrypted with Windows data
  protection (DPAPI), only if you choose to save them. Uninstalling the Store version removes them.
- **Recent files** (since 1.2; can be turned off). The start screen remembers the path, name and date of the last 20 PDFs
  opened (it shows 10; you can change this) and, since 1.3.7, where you were reading in each one (page, height, zoom and view mode) with the
  file’s size and date, so as not to go wrong if it changed. All in `%LOCALAPPDATA%\ThorPdf\recientes.json`, only on your computer. It stores no
  thumbnails or content. You can remove one file, clear the whole list, or turn the feature off, which also clears the list.
- **Preferences** (since 1.3). Language, theme, color, reading mode, number of recent files, side panel, page bar and, if you type it, the name for your new comments (which is also written, with the date, inside the PDFs where you add them), in
  `%LOCALAPPDATA%\ThorPdf\preferencias.json`, only on your computer.
- **Translations and recognized text (OCR).** They are generated on your computer with models included in the app and are
  not stored unless you copy or save them.

## What THOR PDF does not do

- It has no telemetry, usage statistics, advertising or user accounts.
- It does not connect to the internet. The only exception is when **you** open a link in a document: THOR PDF asks first
  and opens it in your browser.
- It does not download or install components on its own.
- If you convert documents with Microsoft Office or LibreOffice installed on your computer, those programs are governed by
  their own policies.

## Microsoft Store

If you install THOR PDF from the Microsoft Store, Microsoft may process installation and update data under its own privacy
statement. THOR PDF does not receive that data.

## Contact

Questions or reports: open an issue at <https://github.com/franciscojfuentesa-coder/thor-pdf/issues>. For security
problems, see [SECURITY.md](SECURITY.md).
