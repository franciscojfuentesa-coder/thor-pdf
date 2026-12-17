# Requisitos de THOR PDF

| | Mínimo | Recomendado |
|---|---|---|
| Sistema | Windows 11 de 64 bits (x64) | Windows 11 23H2 o posterior |
| Procesador | x64 de 2 núcleos | 4 núcleos o más (OCR y traducción más rápidos) |
| Memoria | 4 GB de RAM | 8 GB de RAM |
| Espacio en disco | 400 MB libres | 1 GB libre |
| Tarjeta gráfica | No requiere GPU dedicada | — |
| Internet | No requiere | — |
| Cuenta | Usuario estándar (sin permisos de administrador) | — |
| Opcional | Microsoft Office o LibreOffice, solo para convertir documentos de Office a PDF | — |

Mediciones de referencia (0.4.0-beta.9, Windows 11, `docs/pruebas/registro-pruebas.md`): inicio en 0,7 s; PDF de 100
páginas abierto en 0,3 s; unos 320 MB de memoria con un documento abierto; instalación de 288 MB.

Windows 10 (22H2, x64) debería funcionar porque el paquete declara 10.0.19041 como mínimo, pero **no está validado**:
se informa como no compatible hasta probarlo. No hay versión para ARM64.
