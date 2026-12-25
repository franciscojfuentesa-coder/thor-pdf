# Entorno de desarrollo

Qué necesita una sesión de Claude, o una persona, para continuar THOR PDF. Sin credenciales: las conexiones las autoriza Francisco en su cuenta.

## Lo que hay que conectar

| Qué | Para qué | Cómo |
|---|---|---|
| GitHub, con acceso de escritura a `franciscojfuentesa-coder/thor-pdf` | Leer, subir ramas, abrir y fusionar pull requests, ver compilaciones | Conector de GitHub en Claude, con el repositorio habilitado. En cada sesión se agrega con permiso para subir cambios |
| Entorno de trabajo en la nube | Editar, revisar C# y validar PDF en Linux | Incluido en Claude |
| Búsqueda web | Versiones, avisos de seguridad, normas | Incluida |
| Artefactos (Diseño y Documentos) | Propuestas visuales y documentos | Incluidos. Los existentes están al final |

**No hace falta:** acceso a su computador, a su navegador ni a Partner Center. Tampoco secretos: el CI usa el permiso automático de GitHub.

## Configuración que ya existe en GitHub

- **Variables del repositorio** (no son secretos; van dentro del paquete): `MSIX_IDENTITY_NAME`, `MSIX_PUBLISHER`, `MSIX_PUBLISHER_DISPLAY_NAME`.
- **Permisos del CI:** solo lectura. Únicamente el trabajo `release` escribe, y firma la procedencia.
- **Acciones** fijadas por hash. Dependabot propone actualizaciones cada semana.
- `main` **no está protegida**: la única barrera contra una publicación accidental es no subir ahí sin autorización.

## Límites de una sesión de Claude, comprobados en este proyecto

| Límite | Qué hacer |
|---|---|
| No hay Windows: la ventana y el aislamiento no se prueban localmente | Compilar en Linux, probar ahí `Core` y el motor, y luego el CI |
| nuget.org estuvo bloqueado hasta el 2026-12-24 | Si vuelve a estarlo, usar `revisar-csharp` |
| La API GraphQL de GitHub está bloqueada: fallan `gh pr …` y `gh release …` | API REST: `gh api repos/franciscojfuentesa-coder/thor-pdf/…` |
| Marcar un pull request como listo | `POST …/pulls/<n>/ccr/ready_for_review` |
| Los artefactos de una compilación no se pueden descargar | Imprimir en el registro lo que haga falta ver. Francisco sí puede bajarlos |
| Las variables de Actions no se pueden leer | El registro muestra la identidad usada: «MSIX para la Store…» |
| La página de la Store no es accesible | Francisco confirma el estado |
| Los archivos temporales se pierden al terminar | Lo reutilizable, en `tools/desarrollo/` |

## Compilar y probar en Linux

Comprobado el 2026-12-24. Detecta casi todo antes de gastar una compilación en GitHub:

```bash
dotnet build ThorPdf.slnx -c Release -p:EnableWindowsTargeting=true   # toda la solución, también la ventana
dotnet test tests/ThorPdf.Core.Tests -c Release                       # 5 fallos conocidos: esperan saltos de línea de Windows
tools/desarrollo/motor-en-linux/probar.sh                             # 1 fallo conocido: falta arial.ttf
```

## Herramientas locales

SDK de .NET 10, `gh`, Python 3, `qpdf` y `poppler-utils`; en Python: `pip install pikepdf pymupdf pypdf pyHanko pypdfium2`.

| En `tools/desarrollo/` | Uso |
|---|---|
| `revisar-csharp/` | Errores de nombres y tipos en todo el C#, en segundos y sin Windows |
| `motor-en-linux/` | Pruebas del motor en segundos, con PDFium y qpdf de Linux |
| `comparar-versiones/` | Mide dos o más versiones alternando rondas en la misma máquina Windows: archivos de 100 a 500 MB, navegación, varias pestañas, ciclos repetidos (`comparar.ps1`) y arranque en frío y en caliente (`arranque.ps1`) |
| `faltan-traducciones.py` | Textos sin inglés |
| `esperar-ci.sh` | Espera la compilación del último commit subido y muestra fallos, mediciones e imágenes |
| `vistas-en-el-registro.ps1` | Bloque temporal para ver capturas de la interfaz desde el registro |
| `verificar-lectores.py` | Abre PDF guardados por THOR con qpdf, MuPDF, pypdf, Poppler y pyHanko |

**Android:** el APK se compila en GitHub, porque su SDK se descarga de `dl.google.com`, que esta sesión puede tener bloqueado. Las pruebas unitarias
(`dotnet test tests/ThorPdf.Android.Tests`) corren en cualquier equipo. Ver [docs/android](android/arquitectura.md).

No forman parte del programa, de la solución ni de la compilación.

La revisión de C# necesita las DLL de cualquier versión portable (sirve el ZIP de la última publicada):

```bash
mkdir -p /tmp/thor-dll && cd /tmp/thor-dll
curl -LO https://github.com/franciscojfuentesa-coder/thor-pdf/releases/download/v1.3.5/THOR-PDF-1.3.5-win-x64-portable.zip
unzip -q THOR-PDF-*.zip && cd - 
dotnet build tools/desarrollo/revisar-csharp -c Release -o /tmp/revisar
dotnet /tmp/revisar/revisar-csharp.dll . /tmp/thor-dll/THOR-PDF-1.3.5-win-x64-portable
```

Falsos errores conocidos, todos en pruebas: `TheoryData`, `ThrowsAny`, `NotSame` y ambigüedades de `Assert.Equal` con `float` y `double`.

## Autoría de los commits

El contenedor trae a Claude como autor de git. Al empezar cada sesión, antes del primer commit:

```bash
git config user.name "Francisco Caudillo Fuentes" && git config user.email "thor-pdf@localhost"
```

La contribución de Claude queda en la línea `Co-Authored-By`. Comprobar con `git log -1 --format=%an`.

## Ver la interfaz

Las pruebas dibujan ventanas reales y las guardan con `LookTests.Save`. Para verlas: pegar el bloque de `vistas-en-el-registro.ps1` en `build.ps1`, subir, ejecutar
`esperar-ci.sh`, mirar las imágenes y **quitar el bloque** antes del commit final.

## En el equipo de Francisco

Windows 11 con el Control inteligente de aplicaciones activo, 24 núcleos y 32 GB. Prueba la versión portable y usa Windows Sandbox para lo que no conviene instalar. Las betas las
descarga de la página de la compilación: «Artifacts» › `thor-pdf-portable`.

## Documentos fuera del repositorio (privados, en su cuenta de Claude)

- [Propuesta visual y sistema de diseño](https://claude.ai/artifact/CEFv7aA3W8e2huzpHqubX8)
- [Análisis inicial y arquitectura](https://claude.ai/artifact/QQPLi1MSvT1MTrrzqJUMan) (2026-12-07; histórico)
- [Auditoría del Plan Maestro](https://claude.ai/artifact/TM9gCp9JEowaUhMVbe41jR) (0.4.0-beta.3; histórico)
