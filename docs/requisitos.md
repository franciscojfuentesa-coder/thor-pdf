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

Referencia: la 1.3.6 instalada ocupa 257 MB. Memoria y tiempos en [estado actual](estado-actual.md#rendimiento); inicio en 0,7 s y PDF de 100 páginas
en 0,3 s, medidos en Windows 11 con la 0.4.0-beta.9.

**Control inteligente de aplicaciones (Smart App Control).** La versión portable (ZIP) no tiene firma digital. En
equipos con ese control activo, Windows revisa o bloquea los archivos del motor aislado (aviso «Parte de esta
aplicación se ha bloqueado… ThorPdf.Worker.dll») y la apertura de documentos se vuelve mucho más lenta (medido el
2026-12-17: unos 28 s en la primera apertura de cada sesión; después, menos de 1 s). La versión de la Microsoft Store, firmada
por Microsoft, no tiene esta limitación y es la recomendada para esos equipos. No se recomienda desactivar el control.

Windows 10 (22H2, x64) debería funcionar porque el paquete declara 10.0.19041 como mínimo, pero **no está validado**:
se informa como no compatible hasta probarlo. No hay versión para ARM64.
