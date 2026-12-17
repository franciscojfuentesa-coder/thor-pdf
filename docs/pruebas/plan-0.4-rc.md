# Plan de pruebas manuales — 0.4.0-rc.1

Solo lo que no está cubierto por las 181 pruebas automáticas ni por las validaciones en Windows ya registradas
(`registro-pruebas.md`). Use PDF sin datos personales.

| # | Prueba | Cómo | Resultado esperado |
|---|---|---|---|
| 1 | Cuenta sin privilegios | En Windows Sandbox, PowerShell como administrador: `net user prueba Thor-Prueba-2026! /add`. Luego `runas /user:prueba "C:\ruta\THOR-PDF\ThorPdf.exe"` (escriba la contraseña). | THOR abre; abrir un PDF, OCR, traducir y la autoprueba (6 de 6) funcionan sin pedir permisos de administrador. |
| 2 | Sin red (offline) | Cree `sin-red.wsb` con `<Configuration><Networking>Disable</Networking></Configuration>`, ábralo, copie THOR y use: abrir, buscar, OCR, traducir, exportar a Excel, proteger, limpiar. | Todo funciona igual sin conexión. |
| 3 | Sin conexiones propias | Con THOR abierto y usado (OCR y traducción incluidos), en PowerShell: `Get-NetTCPConnection -OwningProcess (Get-Process ThorPdf, ThorPdf.Worker).Id -ErrorAction SilentlyContinue` | Sin resultados (ninguna conexión de THOR ni de sus motores). |
| 4 | Redacción de una línea completa | Con `prueba-redaccion.pdf`, marque la línea entera «Nombre del cliente: Ana Rojas Fuentes» y aplique. | El informe avisa en rojo que «ana rojas fuentes» todavía aparece en la página 2. |
| 5 | Interoperabilidad del cifrado | Proteja un PDF con contraseña para abrir y ábralo en Edge y, si tiene, en Chrome, Firefox o Acrobat Reader en su equipo. | Todos piden la contraseña y muestran el documento. |
| 6 | Regresión rápida | Abrir, buscar, seleccionar, comentar, rellenar, imprimir en «Impresora PDF», guardar como (los 7 formatos). | Igual que en las betas. |
