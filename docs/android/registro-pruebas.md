# Registro de pruebas de Android

Lo que se ejecutó de verdad, con su resultado. Lo que no está aquí no se probó.

## 0.1.0-experimental.2 (2026-12-25)

**La vigente**, con el motor y la lógica común de la 1.3.9-beta.6: [compilación](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51860125501), commit `3f76515`. 42 de 42 pruebas unitarias y 26 de 26 en Android 16, 15 y 10, sin permisos. APK de 10.259.309 bytes, SHA-256
`5ea2dab9ef8db8e675bb9918c1cbd3dc5bbf1be11d4109271b4b4b10cfca9f75`. No agrega funciones de Android; los tiempos quedaron dentro de la variación de siempre. Lo que sigue es de la primera compilación de esta versión, con la beta.5:

[Compilación](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51817710955), commit `b821c0d`, con el motor y la lógica común de la 1.3.9-beta.5: **todo aprobado**.

| Qué | Resultado |
|---|---|
| APK para teléfonos y tabletas (ARM64) | 10,21 MB (la anterior, 9,05 MB). Permisos: ninguno. Alineado a 16 KB. SHA-256 `bec8eb09642bb90efa1e2869a0242c80fca2c24b59cd4c77ba9c8bcf3e4e8983` |
| Pruebas unitarias | 42 de 42 |
| Emuladores con Android 16, 15 y 10 (API 36, 35 y 29) | 26 de 26 en cada uno |
| Aislamiento del motor | Comprobado en los tres |

Lo nuevo que se recorrió: lista de resultados sin tildes, índice, miniaturas, enlaces, atrás y adelante, elegir y copiar texto, modo oscuro de lectura, varios documentos, recientes con su lugar
(y borrarlos), abrir desde otra aplicación, volver con lo abierto cuando Android rehace la ventana y el panel al lado de la lectura en una tableta.

| Medición (emulador x64, no un teléfono) | Android 16 | Android 15 | Android 10 |
|---|---|---|---|
| Abrir 2.000 páginas | 725 ms | 698 ms | 1.158 ms |
| Primera página y siguiente, nítidas | 1.451 ms | 1.586 ms | 1.939 ms |
| Ir a la página 1.500 | 373 ms | 493 ms | 393 ms |
| Buscar en 500 páginas (2.500 coincidencias) | 2.881 ms | 3.341 ms | 4.049 ms |
| Volver a dibujar tras una caída del motor | 1.430 ms | 755 ms | 1.199 ms |
| Memoria tras 100 saltos: ventana y motor | 186 → 177 MB y 36 → 39 MB | 185 → 176 MB y 36 → 39 MB | No se pudo medir |
| 8 documentos abiertos: ventana y motor | 95 y 33 MB | 87 y 33 MB | No se pudo medir |

Con el mismo código de lectura, estos tiempos variaron más del doble entre compilaciones. No demuestran que esta versión sea más rápida ni más lenta que la primera.

### Defectos que encontraron estas pruebas, ya corregidos

- Al girar, la página actual podía pasar a la anterior.
- Al cambiar de documento mientras el otro se dibujaba, el nuevo podía quedar en blanco hasta mover la página.
- Si Android rehacía la ventana mientras THOR reabría los documentos, se perdían los que faltaban.

En las compilaciones previas también fallaron pruebas por la forma de probar: seguían mirando la ventana anterior y, una vez en Android 16, el segundo doble toque no alejó la página. Desde entonces la prueba
mide el tiempo entre toques y solo repite si llegaron demasiado separados. La causa de esa única falla no quedó demostrada: conviene probar el doble toque en un equipo real.

**No se probó:** ningún teléfono ni tableta real, archivos de cientos de MB, 4 GB de memoria con otras aplicaciones abiertas, DeX, S Pen, TalkBack ni el selector de archivos.

## 0.1.0-experimental.1 (2026-12-25)

[Compilación](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51747941909), commit `a8a81f2`, con el cierre de la 1.3.7: **todo aprobado**.

| Qué | Resultado |
|---|---|
| APK para teléfonos y tabletas (ARM64) | 9,05 MB. Permisos: ninguno. Alineado a 16 KB. SHA-256 `1dcfea213423969f46f988a82a0e966be391cd50243b32d984a6e0ca8a0d3fc0` |
| Pruebas unitarias | 22 de 22 |
| Emulador con Android 15 (API 35) | 16 de 16 |
| Emulador con Android 10 (API 29) | 16 de 16 |
| Aislamiento del motor | 5 de 5 en los dos: identidad aislada, archivos de THOR, almacenamiento, escritura y red |

Las pruebas usan la aplicación entera: abren un PDF ficticio de 2.000 páginas, lo recorren con el dedo, acercan con dos dedos y con doble toque, giran la pantalla, cambian de tema, piden la
contraseña, abren un archivo dañado y hacen caer el motor a propósito.

| Medición (emulador x64, no un teléfono) | Android 15 | Android 10 |
|---|---|---|
| Abrir 2.000 páginas | 572 ms | 1.177 ms |
| Primera página y siguiente, nítidas | 1.343 ms | 1.775 ms |
| Ir a la página 1.500 | 431 ms | 473 ms |
| Volver a dibujar tras una caída del motor | 837 ms | 1.283 ms |
| Memoria tras 100 saltos: ventana y motor | 182 → 173 MB y 33 → 36 MB | No se pudo medir |

Los tiempos de un emulador compartido cambian mucho: en la compilación anterior, con el mismo código de Android, los de Android 10 fueron entre dos y cuatro veces menores. No sirven para comparar
versiones ni para saber cuánto tardará un teléfono.

### Un defecto que encontraron estas pruebas

Al acercar mucho, el motor se caía una vez y THOR lo reiniciaba solo: apenas se notaba. El .NET de Android no admite una opción de memoria que en Windows sí existe (compactar los objetos
grandes) y lanzaba una excepción. Quedó corregido, y una prueba exige que el motor no se caiga en todo el recorrido.

**No se probó:** ningún teléfono ni tableta real, archivos de cientos de MB, 4 GB de memoria con otras aplicaciones abiertas, DeX, S Pen, TalkBack ni el selector de archivos.

## Para Francisco

Instalar el APK del artefacto `thor-pdf-android-apk`. Va firmado con una clave de prueba: Android avisará que viene de fuera de Google Play. Una versión siguiente puede pedir desinstalar esta antes, porque
la clave cambia en cada compilación. Al desinstalar se pierde solo la lista de recientes; sus PDF no se tocan.

| # | Dónde | Qué hacer | Qué debería ver |
|---|---|---|---|
| 1 | Los dos | Instalar y mirar los permisos en Ajustes | Ninguno, tampoco internet |
| 2 | Los dos | Abrir un PDF desde el botón y otro desde «Mis archivos» | La primera página nítida |
| 3 | Los dos | Recorrer un documento largo, acercar con dos dedos y con doble toque | Movimiento fluido. La página se ve borrosa un instante y luego nítida |
| 4 | Los dos | Girar el equipo a mitad del documento | Sigue en la misma página |
| 5 | Los dos | Abrir dos documentos, pasar a otra aplicación y volver | Los dos siguen ahí, cada uno en su página. Si alguno pide abrirse otra vez, anotar cómo se abrió |
| 6 | Tab A11 | Abrir el PDF más pesado que use | Que no se cierre. Anotar cuánto tarda |
| 7 | Los dos | Menú, prueba de aislamiento | Todo bloqueado |
| 8 | S23 Ultra | Usarlo con TalkBack y, si puede, en DeX | Dice el nombre de los botones. Responde al teclado y al mouse |
| 9 | Los dos | Buscar una palabra con tilde escribiéndola sin tilde y tocar un resultado | La lista muestra cada frase y lleva a su página |
| 10 | Los dos | Mantener el dedo sobre una palabra, mover las marcas y copiar | El texto elegido se pega bien en otra aplicación |
| 11 | Tab A11 | Abrir el índice o las miniaturas con la tableta horizontal | El panel queda al lado de la página, sin taparla |
