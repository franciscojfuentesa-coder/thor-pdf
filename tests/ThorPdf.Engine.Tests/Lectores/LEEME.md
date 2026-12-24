# PDF de prueba hechos con otros programas

Sin datos personales: los nombres son inventados y el certificado es autofirmado, de prueba y ya vencido o por vencer.

| Archivo | Origen |
|---|---|
| `libreoffice.pdf` | LibreOffice Writer, exportado con comentarios |
| `pymupdf.pdf` | PyMuPDF (MuPDF): nota, respuesta y resaltado |
| `pypdf.pdf` | pypdf: nota con ventana emergente |
| `acrobat.pdf` | pikepdf, con la **estructura** que usa Acrobat (no lo generó Acrobat): texto enriquecido, ventana emergente, respuesta y estado |
| `linealizado.pdf` | El anterior, optimizado para la web |
| `cifrado.pdf`, `cifrado-rc4.pdf` | El anterior con contraseña `abrir`: AES-256 y RC4 de 128 bits |
| `firmado.pdf` | El anterior firmado con pyHanko |
| `certificado.pdf` | Certificado: su autor solo permite rellenar el formulario |
| `certificado-comentarios.pdf` | Certificado: su autor permite también comentar |
| `guardado-con-rc1.pdf` | `acrobat.pdf` guardado con THOR antes de corregir la tabla de referencias |
