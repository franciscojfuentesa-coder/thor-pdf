# Registro de pruebas

| Prueba | Fecha | Windows (versión/edición) | Cuenta | Resultado | Observaciones |
| --- | --- | --- | --- | --- | --- |
| A. Compilación (alfa 1) | 2026-12-08 | Windows Sandbox (WDAGUtilityAccount) | estándar | parcial | Compilación y publicación completadas por el usuario; resultado de las pruebas automatizadas no informado |
| Arranque (alfa 1) | 2026-12-08 | Windows Sandbox | estándar | **falla** | NullReferenceException al iniciar o abrir; corregido en alfa 2, pendiente de reverificar |
| A. Compilación (alfa 2) | 2026-12-08 | Windows Sandbox, Windows 10.0.26100 | WDAGUtilityAccount | **pasa** | 30 de 30 pruebas automatizadas superadas; 34 advertencias de análisis, sin errores |
| Arranque (alfa 2) | 2026-12-08 | Windows Sandbox | WDAGUtilityAccount | **pasa** | Ventana principal y tema Fluent correctos |
| Empaquetado ZIP (alfa 2) | 2026-12-08 | Windows Sandbox | WDAGUtilityAccount | **falla** | `Compress-Archive` no carga; corregido en alfa 3 |
| Apertura de PDF y autoprueba (alfa 2) | 2026-12-08 | Windows Sandbox | WDAGUtilityAccount | **falla** | El motor aislado termina al iniciar; corrección y diagnóstico en alfa 3 |
| A. Compilación (alfa 3) | 2026-12-08 | Windows Sandbox, Windows 10.0.26100 | WDAGUtilityAccount | **pasa** | 30 de 30 pruebas; 7 advertencias; ZIP y SHA-256 generados |
| Diagnóstico del motor (alfa 3) | 2026-12-08 | Windows Sandbox | WDAGUtilityAccount | **falla** | Las 5 configuraciones terminan con 0xC0000142; causa común: motor de consola bajo Job Object. Corregido en alfa 4 |
| A. Compilación (alfa 4) | 2026-12-08 | Windows Sandbox, Windows 10.0.26100 | WDAGUtilityAccount | **pasa** | 30 de 30 pruebas; 6 advertencias |
| B. Aislamiento (alfa 4) | 2026-12-08 | Windows Sandbox | WDAGUtilityAccount | **pasa** | Autoprueba 5 de 5 (perfil, carpeta del documento, escritura externa, red y procesos hijo bloqueados); diagnóstico 6 de 6 configuraciones OK. Pendiente: comprobación independiente con Process Explorer (B3) |
| C1 Abrir PDF (alfa 4) | 2026-12-08 | Windows Sandbox | WDAGUtilityAccount | **pasa** | Comprobante de 1 página y manual técnico de 17 páginas |
| C3 Zoom (alfa 4) | 2026-12-08 | Windows Sandbox | WDAGUtilityAccount | **pasa** | 139 % y 316 % con nitidez correcta |
| C4 Navegación (alfa 4) | 2026-12-08 | Windows Sandbox | WDAGUtilityAccount | **pasa** | Indicador de página «5 de 17» |
| C5 Varias pestañas (alfa 4) | 2026-12-08 | Windows Sandbox | WDAGUtilityAccount | **pasa** | Dos documentos abiertos a la vez |
| C2, C6–C13, D, E | | | | no ejecutada | |
| Arranque, Acerca de (alfa 6) | 2026-12-08 | Windows 11 (10.0.26300), equipo real | Francisco | **pasa** | Ventana Acerca de correcta en tema oscuro |
| B. Aislamiento (alfa 6) | 2026-12-08 | Windows 11 (10.0.26300), equipo real | Francisco | **pasa** | Autoprueba 5 de 5; diagnóstico 6 de 6 |
| F1–F3 Búsqueda (alfa 6) | 2026-12-08 | Windows 11, equipo real | Francisco | **pasa** | |
| F4 Miniaturas (alfa 6) | 2026-12-08 | Windows 11, equipo real | Francisco | **pasa** | |
| F6 Rotación y ajustes (alfa 6) | 2026-12-08 | Windows 11, equipo real | Francisco | **pasa** | |
| F7 Propiedades (alfa 6) | 2026-12-08 | Windows 11, equipo real | Francisco | **pasa** | PDF de 100 páginas cifrado AES-256 (revisión 6): metadatos, versión 1.7 y restricciones correctas |
| F8 Impresión (alfa 6) | 2026-12-08 | Windows 11, equipo real | Francisco | **pasa** | PDF de prueba generado |
| C2 Documento grande (alfa 6) | 2026-12-08 | Windows 11, equipo real | Francisco | **observación** | PDF de 100 páginas (8 MB) tarda bastante en abrir. Mejoras de rendimiento y medición de tiempos en alfa 7 |
| Apertura con Smart App Control (alfa 7) | 2026-12-08 | Windows 11, equipo real | Francisco | **falla** | `ThorPdf.Sandbox.dll` bloqueada (0x800711C7) por ser imagen ReadyToRun sin firma. ReadyToRun desactivado en alfa 8. **Causa corregida:** la alfa 8 se bloqueó también sin ReadyToRun (fila siguiente y ADR-0005) |
| Arranque con Smart App Control (alfa 8) | 2026-12-08 | Windows 11 (10.0.26300), equipo real | Francisco | **falla** | Visor de eventos: .NET Runtime 1026, FileLoadException 0x800711C7 al cargar `ThorPdf.dll` (sin ReadyToRun) y cierre de ThorPdf.exe (Application Error 1000, 0xE0434352). Confirma que el bloqueo afecta a cualquier compilación nueva sin firma, no solo a ReadyToRun |
| G1 Selección y copia (alfa 9) | 2026-12-08 | Windows Sandbox | — | **falla** | Resaltado correcto pero el texto copiado no coincide («Master RTX 40», «or² Master RTX 4»). Corregido en alfa 10 |
| G1 Selección y copia (alfa 10) | 2026-12-08 | Windows Sandbox | — | **falla** | Se pegó el texto completo de la página en vez de la selección. Causa probable: foco del teclado fuera del visor o uso del botón «Copiar texto» (página completa). Corregido en alfa 11 |
| Ícono (alfa 11) | 2026-12-08 | Windows Sandbox | — | **pasa** | |
| G1 Selección y copia (alfa 11) | 2026-12-08 | Windows Sandbox | — | **falla** | PDF de CertiProf: resaltado «propósito, términos y definicione», copiado «ance, propósito, términos». Discrepancia de numeración entre texto y rectángulos; corregido en alfa 12 |
| G1 Selección y copia (alfa 12) | 2026-12-08 | Windows Sandbox | — | **falla** | Resaltado «un equipo internacional», copiado «Con un equipo inte». Causa raíz: páginas dibujadas al 75 % del ancho (miniaturas con franja negra) por formato de mapa de bits erróneo desde alfa 7. Corregido en alfa 13 |
| G1 Selección y copia (alfa 13) | 2026-12-08 | Windows Sandbox | — | **pasa** | CertiProf: «Un conjunto cohesivo de responsabilid» y «l Scrum Team» copiados igual que lo resaltado |
| Miniaturas a ancho completo (alfa 13) | 2026-12-08 | Windows Sandbox | — | **pasa** | Sin franja negra |
| H1–H4 Modos de vista (alfa 14) | 2026-12-08 | Windows Sandbox | — | **pasa con observación** | Dos páginas y una página funcionan. Ctrl+AvPág en dos páginas avanzaba de a una página; corregido en alfa 15. Pedido: menú más compacto (alfa 15) |
| Menú compacto y avance de a pares (alfa 15) | 2026-12-08 | Windows Sandbox | Francisco | **pasa** | |
| Ajuste automático al ancho al cambiar de vista (alfa 16) | 2026-12-08 | Windows Sandbox | Francisco | **pasa** | |
| Fase 2: extraer, reordenar, eliminar, girar, dividir, combinar (alfa 17) | 2026-12-08 | Windows Sandbox | Francisco | **pasa** | Todas las operaciones y la apertura del resultado funcionan. SmartScreen evitado con «Desbloquear» en el zip |
| Organizar con miniaturas: arrastrar, selección múltiple, insertar, deshacer (alfa 18) | 2026-12-08 | Windows Sandbox | Francisco | **pasa** | |
| Organizar un manual con permisos restringidos (alfa 19) | 2026-12-08 | Windows Sandbox | Francisco | **falla (esperado, mensaje mejorable)** | PDF AES-256 con «modificar» y «ensamblar» prohibidos: se bloquea correctamente pero con diálogo de error técnico. Corregido en alfa 20 con aviso claro. Miniaturas de páginas insertadas: corregido en alfa 20 |
| Aviso de PDF protegido y miniaturas de páginas insertadas (alfa 20) | 2026-12-08 | Windows Sandbox | Francisco | **pasa** | |
| Procesar varios archivos (alfa 21) | 2026-12-08 | Windows Sandbox | Francisco | **pasa** | |
| Comprimir PDF (alfa 22) | 2026-12-09 | Windows Sandbox | Francisco | **pasa** | |
| Uso general de la 0.2.0-beta.1 | 2026-12-09 | Windows Sandbox | Francisco | **pasa** | Sin errores reportados |
| Comentarios: resaltar, subrayar, tachar, notas, deshacer, guardar, ver en Edge, aviso al cerrar (0.3.0-alpha.1) | 2026-12-09 | Windows Sandbox | Francisco | **pasa** | Sugerencia: agregar color rojo (hecho en alpha.2) |
| Resaltado sobre otro resaltado y ajuste a la selección (0.3.0-alpha.2) | 2026-12-10 | Windows Sandbox | Francisco | **falla** | Los colores se mezclaban y el resaltado se salía de la selección. Corregido en alpha.3 |
| Colores y herramientas (0.3.0-alpha.3) | 2026-12-10 | Windows Sandbox | Francisco | **pasa con observaciones** | Reemplazo de color correcto. El menú de colores se cerraba al elegir; pidió color transparente para quitar resaltados. Panel, dibujo, formas y sellos aún no existían (hechos en alpha.4) |
| Dibujo, formas, sellos, panel y vista en Edge (0.3.0-alpha.4) | 2026-12-10 | Windows Sandbox | Francisco | **pasa con observaciones** | Las muestras de color quedaban blancas; pidió color negro. Corregido en alpha.5 |
| Colores estables y negro (0.3.0-alpha.5) | 2026-12-10 | Windows Sandbox | Francisco | **pasa con observación** | El transparente no quitaba subrayados. Corregido en alpha.6 |
| Transparente quita subrayados y tachados (0.3.0-alpha.7) | 2026-12-10 | Windows Sandbox | Francisco | **pasa** | |
| Rellenar formulario desde el panel y ver resultado en Edge (0.3.0-alpha.8) | 2026-12-11 | Windows Sandbox | Francisco | **pasa** | Duda sobre Ctrl+Intro: aclarar en la interfaz |
| Enter al siguiente campo (0.3.0-alpha.10) | 2026-12-11 | Windows Sandbox | Francisco | **pasa con sugerencia** | Pidió Mayús+Enter para volver y quitar Ctrl+Enter como «aplicar». Hecho en alpha.11 |
| Enter / Mayús+Enter en el formulario (0.3.0-alpha.11) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | Pidió firmas manuscritas guardadas y de tamaño ajustable (alpha.12) |
| Firmas manuscritas (0.3.0-alpha.12) | 2026-12-16 | Windows Sandbox | Francisco | **pasa con observación** | Al dibujar, la segunda parte de la firma no quedaba donde estaba el puntero. Corregido en alpha.13 |
| Lienzo de firma corregido (0.3.0-alpha.13) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | Pidió mover y ajustar la firma ya puesta (alpha.14) |
| Mover y ajustar firmas y comentarios (0.3.0-alpha.14) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | |
| Limpiar datos ocultos (0.3.0-alpha.15) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | |
| Proteger con contraseña (0.3.0-alpha.16) | 2026-12-16 | Windows Sandbox | Francisco | **falla / por aclarar** | No pudo proteger «solo con permisos»; el formulario no se dejó rellenar (también en el original, según indica). En pruebas con PDFium el formulario de ejemplo se rellena bien; se agregan avisos visibles en alpha.17 para ver el motivo |
| Proteger formulario con actualización incremental (0.3 alfa 18) | 2026-12-16 | Linux (qpdf --check) | Claude | **pasa** | El guardado completo produce un catálogo válido; el incremental de PDFium se detecta y se descarta |
| Proteger: contraseña para abrir y restricciones por separado (0.3 alfa 20) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | Edge muestra «permisos limitados» y bloquea comentar, editar y rellenar; THOR avisa al intentar rellenar |
| Cuadro de texto: añadir, mover, tamaño, guardar, ver en Edge (0.3 alfa 22) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | Detectado: queda tapado por los campos de formulario (corregido en alfa 23) |
| Comentarios y firma encima de campos de formulario (0.3 alfa 23) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | Texto y firma quedan por delante del campo |
| Rellenar formulario con clic sobre la página (0.3 alfa 24) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | Texto, casillas, opciones, lista, varias líneas; visible en Edge tras guardar |
| Redacción: prototipo (PDFium + qpdf) (0.3 alfa 25) | 2026-12-16 | Linux | Claude | **pasa** | Tras ocultar, el valor del campo y el texto de la página no aparecen en el archivo sin comprimir |
| Redacción en Windows: comprobante bancario (0.3 alfa 25) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | Zonas negras en THOR y Edge; el nombre ocultado no aparece al buscar en ninguno de los dos |
| Beta 1 · A: limpiar comentarios sin restos | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | |
| Beta 1 · B1: repaso de comentarios | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | |
| Beta 1 · B2: formulario en archivo limpiado | 2026-12-16 | Windows Sandbox | Francisco | **falla** | La limpieza quitaba el formulario; corregido en beta 2 |
| Beta 2 · plan completo (A, B2, B3, B4, C) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | Formulario conservado tras limpiar; Edge respeta restricciones; redacción sin coincidencias al buscar |
| Exportar páginas como imágenes y texto (0.4 alfa 1) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | Imágenes vistas en Edge dentro de la Sandbox |
| JPEG con orientación EXIF 3, 6 y 8 (0.4 alfa 2) | 2026-12-16 | Linux (PDFium) | Claude | **pasa** | Página idéntica a la foto girada según EXIF |
| Crear PDF desde imágenes (0.4 alfa 2) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | |
| OCR: prototipo Tesseract + capa de texto invisible (0.4 alfa 3) | 2026-12-16 | Linux | Claude | **pasa** | Texto con tildes y ñ reconocido; búsqueda de «Pérez» en el lugar correcto |
| OCR en Windows Sandbox (0.4 alfa 3) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | PDF con restricciones pide la contraseña de permisos (esperado) |
| Office → PDF y PDF → Word (0.4 alfa 4) | 2026-12-16 | PC (Office 2019) | Francisco | **pasa** (Word, PDF→Word) / **falla** (Excel) | Excel exige una impresora instalada: mensaje guiado en alfa 5 |
| Excel → PDF con ajuste a una página de ancho (0.4 alfa 6) | 2026-12-16 | Windows Sandbox + Office 2019 | Francisco | **pasa** | Requiere una impresora virtual (Microsoft PS Class Driver en la Sandbox) |
| Traductor local inglés ↔ español (0.4 alfa 7) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | |
| Conversión integrada a Excel, Word y PowerPoint (0.4 beta 4) | 2026-12-16 | Linux (pypdfium2 + Core) | Claude | **pasa** | Tabla con montos chilenos separada en 5 columnas; guion de fin de línea unido; archivos abiertos con openpyxl, python-docx y python-pptx; 21 pruebas automáticas. Falta abrirlos en Excel, Word, PowerPoint y LibreOffice en Windows |
| Vaciar campos de formulario (0.4 beta 5) | 2026-12-16 | Linux (pikepdf + pypdfium2) | Claude | **pasa** | Con /V y /AP solo, el valor quedaba en /DV; corregido quitando /DV. El texto ya no está en el archivo y la casilla queda desmarcada |
| Auditoría de contraseñas (0.4 beta 5) | 2026-12-16 | Código fuente | Claude | **pasa** | Sin registros, temporales con contraseña, argumentos ni variables; guardas automáticas en CI. Falta Process Monitor en Windows |
| Autoprueba con 4 motores (0.4 beta 5) | 2026-12-16 | Windows Sandbox 10.0.26100 | WDAGUtilityAccount | **pasa con observación** | 6 de 6 bloqueadas (perfil, documento, escritura, red, procesos, registro) con PDFium, qpdf y Bergamot cargados; Tesseract no cargó en la prueba por las opciones de carga (corregido en beta 6) |
| Contraseña débil y fuerte (0.4 beta 5) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | «Débil» en rojo y «Fuerte» en verde |
| Contraseña en temporales (0.4 beta 5) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | Búsqueda de la contraseña en %TEMP% sin resultados |
| Aviso de programa externo (0.4 beta 5) | 2026-12-16 | Windows Sandbox / PC | Francisco | **pasa** | Aviso antes de convertir con Word |
| Limpieza: vaciar y fijar formulario (0.4 beta 5) | 2026-12-16 | Windows | Francisco | **pasa** | |
| Autoprueba (0.4 beta 6) | 2026-12-16 | Windows Sandbox 10.0.26100 | WDAGUtilityAccount | **pasa con observación** | 6 de 6 bloqueadas; Tesseract con error 127 por choque de nombres de DLL con qpdf cargado antes (orden corregido en beta 7) |
| Firma digital: avisos y limpieza (0.4 beta 6) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | Informe «Se quitaron 1 firma(s)…» |
| Capas ocultas (0.4 beta 6) | 2026-12-16 | Windows Sandbox | Francisco | **pasa** | |
| Redacción con verificación (0.4 beta 6) | 2026-12-16 | Windows Sandbox | Francisco | **no ejecutada** | Se usó el rectángulo de comentarios en vez de «Marcar zonas a ocultar» |
| Autoprueba con 4 motores (0.4 beta 7) | 2026-12-16 | Windows Sandbox 10.0.26100 | WDAGUtilityAccount | **pasa** | PDFium, qpdf, Tesseract y Bergamot cargados en el motor aislado; 6 de 6 bloqueadas (perfil, documento, escritura, red, procesos hijo, registro) |
| Redacción con verificación (0.4 beta 7) | 2026-12-16 | Windows Sandbox + Edge | Francisco | **pasa** | Nombre tapado en la página 1; el informe avisó «ATENCIÓN… todavía aparece en el texto de la página 2» (no se marcó a propósito); Edge: título, autor, creador y productor vacíos |
| Cadena de suministro en CI (0.4 beta 9) | 2026-12-16 | GitHub Actions | CI | **pasa** | NuGet en modo bloqueado; sin paquetes vulnerables; caché del traductor verificada por SHA-256; SBOM de 49 componentes; Grype sin hallazgos fuera de las bibliotecas de Tesseract; atestación de procedencia creada |
| Tamaño por módulo (0.4 beta 9) | 2026-12-16 | GitHub Actions | CI | **medido** | Instalación 287,7 MB (programa, .NET, PDFium y qpdf 160,5 · traductor 76,4 · OCR 50,8); ZIP 141,8 MB |
| Medir rendimiento (0.4 beta 9) | 2026-12-17 | Windows Sandbox, 24 núcleos, 8 GB | Francisco | **medido** | Inicio 696 ms; PDF de 100 páginas: apertura 291 ms (lectura 13 · motor 217 · análisis 56), primera página 40 ms, dibujo medio 143 ms/página; RAM: interfaz 238 MB, motor 82 MB, total 320 MB en uso (180 MB privados); instalación 288 MB |
| Traductor se cierra sin uso (0.4 beta 9) | 2026-12-17 | Windows Sandbox | Francisco | **pasa** | Tras 6 minutos queda un ThorPdf.Worker menos |
| Exportar 100 páginas a PowerPoint sin congelar (0.4 beta 9) | 2026-12-17 | Windows Sandbox | Francisco | **pasa** | |
| PDFium chromium/8206 (0.4 beta 9) | 2026-12-17 | Windows Sandbox | Francisco | **pasa** | Abrir 100 páginas, seleccionar, traducir, formulario, PDF firmado, imprimir y ocultar sin cambios |
| Reabrir documento tras caída del motor (0.4 beta 9) | 2026-12-17 | Windows Sandbox | Francisco | **pasa** | Motor finalizado desde el Administrador de tareas; aviso y «Reabrir documento» en la misma página |
| Pruebas de integración del motor (0.4 rc 1) | 2026-12-17 | GitHub Actions (Windows) | CI | **pasa** | 24 de 24: cifrado, redacción irreversible, limpieza, 15 documentos hostiles. Encontró y se corrigió un hueco en la verificación de la redacción (línea con rótulo) |
| Cuenta sin privilegios de administrador (0.4 rc 1) | 2026-12-17 | Windows Sandbox, usuario estándar «prueba» | Francisco | **pasa** | ZIP descomprimido en la carpeta del usuario; THOR, autoprueba, OCR y traducción funcionan sin permisos de administrador |
| Cifrado en otro lector (0.4 rc 1) | 2026-12-17 | Windows | Francisco | **pasa** | |
| Regresión rápida (0.4 rc 1) | 2026-12-17 | Windows Sandbox | Francisco | **pasa** | Abrir, comentar, rellenar, imprimir y Guardar como |
| Sin conexiones de red de THOR (0.4 rc 1) | 2026-12-17 | Windows Sandbox | Francisco | **pasa** | Get-NetTCPConnection de ThorPdf y ThorPdf.Worker sin resultados con THOR en uso |
| Redacción de una línea completa con rótulo (0.4 rc 1) | 2026-12-17 | Windows Sandbox, usuario estándar | Francisco | **pasa** | «ATENCIÓN: ana rojas fuentes todavía aparece en la página 2»; línea tapada. Observación: texto del informe ilegible en tema oscuro (corregido en rc 2) |
| Funcionamiento sin red (0.4 rc 1) | 2026-12-17 | Windows Sandbox con Networking=Disable | Francisco | **pasa** | Abrir, OCR, traducir, exportar, proteger y limpiar sin conexión |
| Tema oscuro en el informe final (0.4 rc 2) | 2026-12-17 | Windows 11 (equipo real) | Francisco | **pasa** | Texto normal blanco y «ATENCIÓN» en rojo claro |
| Rendimiento en equipo real (0.4 rc 2) | 2026-12-17 | Windows 11 10.0.26300, 24 núcleos, 31,7 GB | Francisco | **medido** | Primer arranque 33 s y primera apertura 27 s (atribuido al análisis del antivirus de archivos sin firma en la primera ejecución; pendiente medir un segundo arranque); otros PDF 89–392 ms; interfaz 872 MB con 4 documentos; motor de un cartel muy grande 651 MB |
| Vista «Dos páginas» con cartel de 1 página (0.4 rc 2) | 2026-12-17 | Windows 11 (equipo real) | Francisco | **falla → corregido en 1.0 rc 1** | La página no cabía en la ventana; ahora «Una página» y «Dos páginas» encajan ancho y alto y se reencajan al cambiar el tamaño |
| Abrir 6 PDF a la vez, portable (1.0 rc 2) | 2026-12-17 | Windows 11 (equipo real, Control inteligente de aplicaciones activo) | Francisco | **falla → corregido en rc 3** | Inicio 943 ms (el primer arranque de 33 s era el análisis del antivirus); cada apertura ~27,5 s y la sexta falló con E_UNEXPECTED en CreateAppContainerProfile (llamadas simultáneas). Perfil creado una vez y serializado |
| Abrir 6 PDF a la vez, portable (1.0 rc 3) | 2026-12-17 | Windows 11 (equipo real, Control inteligente de aplicaciones activo) | Francisco | **pasa con limitación** | Los 6 abren sin error, pero lento: Windows avisa «no podemos confirmar quién publicó ThorPdf.Worker.dll». Causa: binarios sin firma; la versión de la Store (firmada por Microsoft) no lo tiene. Documentado en docs/requisitos.md |
| Séptimo PDF con 6 abiertos, portable (1.0 rc 3) | 2026-12-17 | Windows 11 (equipo real, Control inteligente de aplicaciones activo) | Francisco | **medido** | Seis aperturas simultáneas ~28,3 s cada una (motores con 0,4–0,7 s de CPU: la espera es previa al arranque); el séptimo abrió en 649 ms. La revisión de Windows ocurre una vez por sesión |
| MSIX: instalar y autoprueba (1.0 rc 1) | 2026-12-17 | Windows Sandbox 10.0.26100 | WDAGUtilityAccount | **falla → corregido en rc 2** | Instala con certificado de prueba y abre PDF con doble clic; 6 de 6, pero Tesseract no cargó (error 127): Windows tomaba las DLL MinGW de qpdf de la carpeta principal del paquete. qpdf pasa a su propia carpeta |
| MSIX: instalar, autoprueba y asociación .pdf (1.0 rc 2) | 2026-12-17 | Windows Sandbox 10.0.26100 | WDAGUtilityAccount | **pasa** | Add-AppxPackage sin errores; PDFium, qpdf, Tesseract y Bergamot cargados en el motor aislado; 6 de 6; carpeta instalada protegida, lectura vía ALL APPLICATION PACKAGES |
| MSIX: OCR en la versión instalada (1.0 rc 2) | 2026-12-17 | Windows Sandbox | WDAGUtilityAccount | **pasa** | Reconocer texto (OCR) funciona con Tesseract cargado desde su carpeta |
| MSIX: actualización (1.0 rc 2) | 2026-12-17 | Windows Sandbox | WDAGUtilityAccount | **pasa** | THORPDF.Pruebas 1.0.0.2 → 1.0.0.3, una sola instalación |
| MSIX: desinstalación (1.0 rc 2) | 2026-12-17 | Windows Sandbox | WDAGUtilityAccount | **pasa** | Desinstalar desde Inicio; Get-AppxPackage *THORPDF* sin resultados |
| Comentarios, respuestas y estados (1.3.1 beta 5) | 2026-12-24 | Windows 11 (equipo real) | Francisco | **pasa** | Aprobada para publicarse como 1.3.5 |
| Respuestas y estados abiertos en Adobe (1.3.1 beta 5) | 2026-12-24 | Windows 11 (equipo real) | Francisco | **pasa** | Sin detalle de la versión de Adobe |
| Pruebas automáticas (1.3.5) | 2026-12-24 | GitHub Actions (Windows) | CI | **pasa** | 432 de 432; Grype sin vulnerabilidades conocidas |
| G4 Enlaces del índice (alfa 9) | 2026-12-08 | Windows Sandbox | — | **pasa** | |
| Smart App Control (alfa 5) | 2026-12-08 | Windows 11, equipo real | Francisco | **bloqueado** | Binarios sin firma bloqueados. Decisión D4: firma con SignPath Foundation |
| B. Aislamiento | | | | no ejecutada | |
| C1–C13 Visor | | | | no ejecutada | |
| D. Privacidad | | | | no ejecutada | |
| E. Cuenta estándar | | | | no ejecutada | |
