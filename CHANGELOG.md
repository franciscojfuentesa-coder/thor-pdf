# Registro de cambios

Formato basado en [Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/); versionado semántico.

## [0.1.0-alpha.1] — 2026-12-07

### Añadido

- Estructura del repositorio, compilación reproducible con `build.ps1`, CI en Windows.
- Protocolo IPC binario con límites y validación estricta (`ThorPdf.Core`), con 30 casos de prueba automatizados.
- Motor de render con PDFium (sin V8) en proceso separado.
- Aislamiento del motor: AppContainer sin capacidades, Job Object, sin procesos hijo, mitigaciones de proceso.
- Autoprueba del aislamiento en el panel Seguridad.
- Visor WPF con tema Fluent claro/oscuro: pestañas, desplazamiento continuo, zoom, ajustes, navegación por página, pantalla completa, PDF con contraseña, copiar texto de página, arrastrar y soltar.
- Versión portable en ZIP con hash SHA-256.

### Pendiente de verificar

- Compilación y todas las pruebas en Windows 11 (no ejecutadas aún).
