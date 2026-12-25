# Registro de pruebas de Android

Lo que se ejecutó de verdad, con su resultado. Lo que no está aquí no se probó.

## 0.1.0-experimental.1 (2026-12-25)

[Compilación](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51741277428), commit `9e4605e`: **todo aprobado**.

| Qué | Resultado |
|---|---|
| APK para teléfonos y tabletas (ARM64) | 9,05 MB. Permisos: ninguno. Alineado a 16 KB. SHA-256 `424a6f8bd9b1358019ddad034b178ed4147a05d0e571cfe74a5a49e40df67e82` |
| Pruebas unitarias | 22 de 22 |
| Emulador con Android 15 (API 35) | 16 de 16 |
| Emulador con Android 10 (API 29) | 16 de 16 |
| Aislamiento del motor | 5 de 5 en los dos: identidad aislada, archivos de THOR, almacenamiento, escritura y red |

Las pruebas usan la aplicación entera: abren un PDF ficticio de 2.000 páginas, lo recorren con el dedo, acercan con dos dedos y con doble toque, giran la pantalla, cambian de tema, piden la
contraseña, abren un archivo dañado y hacen caer el motor a propósito.

| Medición (emulador x64, no un teléfono) | Android 15 | Android 10 |
|---|---|---|
| Abrir 2.000 páginas | 832 ms | 362 ms |
| Primera página y siguiente, nítidas | 1.715 ms | 618 ms |
| Ir a la página 1.500 | 416 ms | 283 ms |
| Volver a dibujar tras una caída del motor | 1.013 ms | 494 ms |
| Memoria tras 100 saltos: ventana y motor | 182 → 173 MB y 34 → 37 MB | No se pudo medir |

### Un defecto que encontraron estas pruebas

Al acercar mucho, el motor se caía una vez y THOR lo reiniciaba solo: apenas se notaba. El .NET de Android no admite una opción de memoria que en Windows sí existe (compactar los objetos
grandes) y lanzaba una excepción. Quedó corregido, y una prueba exige que el motor no se caiga en todo el recorrido.

**No se probó:** ningún teléfono ni tableta real, archivos de cientos de MB, 4 GB de memoria con otras aplicaciones abiertas, DeX, S Pen, TalkBack ni el selector de archivos.

## Para Francisco

Instalar el APK del artefacto `thor-pdf-android-apk`. Va firmado con una clave de prueba: Android avisará que viene de fuera de Google Play. Una versión siguiente puede pedir desinstalar esta antes, porque
la clave cambia en cada compilación. No guarda nada, así que no se pierde nada.

| # | Dónde | Qué hacer | Qué debería ver |
|---|---|---|---|
| 1 | Los dos | Instalar y mirar los permisos en Ajustes | Ninguno, tampoco internet |
| 2 | Los dos | Abrir un PDF desde el botón y otro desde «Mis archivos» | La primera página nítida |
| 3 | Los dos | Recorrer un documento largo, acercar con dos dedos y con doble toque | Movimiento fluido. La página se ve borrosa un instante y luego nítida |
| 4 | Los dos | Girar el equipo a mitad del documento | Sigue en la misma página |
| 5 | Los dos | Pasar a otra aplicación, volver | El documento sigue ahí. Si Android cerró THOR, hay que abrirlo otra vez: es una limitación conocida |
| 6 | Tab A11 | Abrir el PDF más pesado que use | Que no se cierre. Anotar cuánto tarda |
| 7 | Los dos | Menú, prueba de aislamiento | Todo bloqueado |
| 8 | S23 Ultra | Usarlo con TalkBack y, si puede, en DeX | Dice el nombre de los botones. Responde al teclado y al mouse |
