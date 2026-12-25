# Decisiones técnicas de Android

Tomadas el 2026-12-25 para la versión experimental. Las tres primeras son las que más costaría cambiar.

| Decisión | Alternativas | Motivo |
|---|---|---|
| **.NET para Android, sin MAUI** | MAUI; Kotlin; Flutter | MAUI agrega una capa y decenas de paquetes para una pantalla que de todos modos hay que dibujar a mano. Kotlin o Flutter obligarían a reescribir el motor y el protocolo, y a mantener dos versiones. Así se usa el mismo C# y no entra **ningún** paquete NuGet |
| **PDFium, el mismo de Windows** | `PdfRenderer` de Android; MuPDF | El de Android solo dibuja: no comenta, no edita y cambia según el equipo. MuPDF es AGPL. Con el mismo motor, un PDF se ve igual en las dos plataformas |
| **Proceso aislado por documento** | Todo en un proceso | Es la regla de THOR: un PDF malicioso o que falla no alcanza a los demás ni a los archivos. Exige **Android 10 o posterior** |
| Servicio de arranque en Java | Solo C# | Android no arranca .NET por sí solo en un proceso aislado. Es un archivo pequeño que lo pide y entrega el control a C# |
| Selector de archivos del sistema | Permiso de almacenamiento | No hace falta ningún permiso, y THOR ve solo lo elegido |
| Interfaz sin AndroidX ni Material | Bibliotecas de Google | Menos dependencias y un APK más liviano. Se revisará si la edición lo necesita |
| Solo ARM64 | También ARM de 32 bits | Los equipos de Francisco y casi todos los actuales son de 64 bits. x64 se usa solo en el emulador |
| APK firmado con una clave de prueba | Clave propia | No se guardan claves en el repositorio. Cada compilación firma con una distinta: **para instalar otra versión hay que desinstalar la anterior** |

## Por decidir con Francisco

- **Identificador definitivo** de la aplicación (hoy `cl.thorpdf.experimental`). Después de publicar no se puede cambiar.
- **Clave de firma** y quién la guarda, antes de publicar. Google Play cobra un pago único por la cuenta de desarrollador: no se ha contratado nada.
- Si la versión pública admitirá equipos con Android 9 o anterior. Hoy no.

## Riesgos

| Riesgo | Qué se hace |
|---|---|
| Arrancar .NET en un proceso aislado no es un uso documentado por Microsoft | Una prueba en Android 10 y 15 lo comprueba en cada compilación. Si una versión nueva lo impide, el motor podría pasar a código nativo sin cambiar el protocolo |
| Cada documento usa la memoria de un proceso .NET | Hoy hay un documento abierto a la vez. Falta medir en un equipo real de 4 GB |
| El emulador no es un teléfono | Rendimiento, gestos y batería reales los valida Francisco |
