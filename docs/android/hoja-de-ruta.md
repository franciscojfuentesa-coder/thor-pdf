# Hoja de ruta de Android

Regla general: Windows va primero. La **versión pública es la 2.0**; antes solo hay APK de prueba. Cada etapa se cierra con la [matriz de paridad](paridad-funcional.md) al día.

| Etapa | Qué incluye | Estado |
|---|---|---|
| **A1. Leer** | Motor aislado, abrir, desplazar, acercar, ir a una página, contraseña, modos de lectura, tema, tabletas | **Programada y verificada en emulador.** Falta la prueba en equipos reales |
| A2. Encontrar | Buscar, índice, enlaces, miniaturas, atrás y adelante, recientes y lugar de lectura | Pendiente |
| A3. Comentar y guardar | Notas, resaltados, dibujo con el S Pen, respuestas y estados. Guardado comprobado: hay que diseñarlo para el selector de Android | Pendiente |
| A4. Organizar y firmar | Páginas, formularios, firma manuscrita, imágenes a PDF, compresión | Pendiente |
| A5. Proteger | qpdf para ARM64: contraseñas, limpieza y ocultación | Pendiente |
| A6. Convertir, OCR y traducir | Conversor sin Office, Tesseract y Bergamot para ARM64 | Pendiente |
| A7. Preparar la 2.0 | Accesibilidad, batería, equipos reales, DeX, biometría y cámara si se autorizan | Pendiente |

## Pendientes de la etapa A1

- [ ] Francisco la prueba en el Galaxy S23 Ultra y la Galaxy Tab A11: [lista](registro-pruebas.md#para-francisco).
- [ ] Conservar el documento abierto si Android cierra THOR en segundo plano.
- [ ] Medir con archivos de cientos de MB y en un equipo de 4 GB.
- [ ] Quitar el código del motor que el APK no usa, para bajar su tamaño.

## Para retomar

1. Rama `claude/android-experimental`, pull request en borrador #19, sobre la rama de la 1.3.7. Al fusionarse la 1.3.7, el pull request debe pasar a apuntar a `main`.
2. Leer [arquitectura](arquitectura.md) y [decisiones técnicas](decisiones-tecnicas.md).
3. El APK sale en cada ejecución del flujo «Android», en el artefacto `thor-pdf-android-apk`.
