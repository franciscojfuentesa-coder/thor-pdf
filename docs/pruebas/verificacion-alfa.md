# Verificación de la alfa 0.1.0-alpha.3 en Windows 11

Registre cada resultado en `registro-pruebas.md` con fecha, versión de Windows y resultado. Una prueba no ejecutada se marca como **no ejecutada**, nunca como superada.

## A. Compilación

1. Instalar el SDK: `winget install Microsoft.DotNet.SDK.10`.
2. En la carpeta del proyecto: `powershell -ExecutionPolicy Bypass -File .\build.ps1`.
3. Esperado: compilación sin errores, todas las pruebas superadas, `artifacts\THOR-PDF-0.1.0-alpha.3-win-x64-portable\ThorPdf.exe` creado.

## B. Aislamiento (historia E0-2)

1. Ejecutar `ThorPdf.exe`, pulsar **Seguridad** → **Ejecutar autoprueba del aislamiento**.
2. Esperado: 5 de 5 pruebas con `PASA` y la nota "AppContainer … sin capacidades".
3. Comprobación independiente con Process Explorer (Sysinternals): abrir un PDF, buscar `ThorPdf.Worker.exe`, pestaña Security. Esperado: integridad `AppContainer`, grupo `APPLICATION PACKAGE AUTHORITY\…`, sin capacidades de red.
4. Comprobar que no aparece ningún archivo `thorpdf-sandbox-probe-*.txt` en `C:\Users\Public`.

## C. Funciones del visor

| # | Acción | Esperado |
| --- | --- | --- |
| C1 | Abrir un PDF de texto con Ctrl+O | Se muestra ajustado al ancho; barra de estado con número de páginas |
| C2 | Abrir un PDF de más de 500 páginas | Abre en pocos segundos; desplazamiento sin bloqueos |
| C3 | Ctrl+rueda, Ctrl++, Ctrl+−, botones Ancho, Página, 100 % | El zoom cambia y las páginas se vuelven a dibujar nítidas |
| C4 | Escribir un número de página y Enter; Ctrl+Inicio; Ctrl+Fin | Salta a la página indicada |
| C5 | Abrir tres PDF | Tres pestañas; cerrar una con Ctrl+W no afecta a las otras |
| C6 | Abrir un PDF con contraseña; probar una incorrecta y luego la correcta | Pide de nuevo e indica que era incorrecta; luego abre |
| C7 | Ctrl+Mayús+C en una página con texto; pegar en el Bloc de notas | Aparece el texto de la página |
| C8 | Cambiar Windows a modo oscuro y reiniciar THOR PDF | La interfaz pasa a oscuro; las páginas siguen blancas |
| C9 | Mover la ventana entre monitores con distinta escala (si hay) | Páginas nítidas en ambos |
| C10 | F11 | Pantalla completa; F11 vuelve |
| C11 | Arrastrar un PDF a la ventana | Se abre |
| C12 | Abrir un archivo `.pdf` que en realidad es otra cosa (renombrar un .txt) | Mensaje de que no es un PDF; no se abre |
| C13 | Abrir un PDF truncado (copiar los primeros 2 KB de uno real) | Mensaje de archivo dañado o páginas en blanco; la aplicación no se cierra |

## D. Privacidad

1. Desconectar la red y repetir C1–C7: todo debe funcionar.
2. Con la red conectada, en el Monitor de recursos (pestaña Red) filtrar `ThorPdf.exe` y `ThorPdf.Worker.exe` durante C1–C7. Esperado: ninguna conexión.
3. Comprobar que no se crean archivos en `%APPDATA%` ni en `%LOCALAPPDATA%` salvo el perfil de AppContainer en `%LOCALAPPDATA%\Packages\thorpdf.worker.render`.

## E. Cuenta estándar

Repetir A3 (ejecutar el portable), B y C1 desde una cuenta de usuario estándar. No debe aparecer UAC.
