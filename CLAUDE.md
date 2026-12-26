# THOR PDF — guía para continuar el desarrollo

Lector y editor de PDF para Windows 11: seguro, privado y solo local. Autor y único responsable: Francisco Caudillo Fuentes. Apache-2.0.

Lea esto y [docs/estado-actual.md](docs/estado-actual.md) antes de tocar nada. Lo demás, cuando haga falta:

| Tema | Documento |
|---|---|
| Qué está hecho, probado y pendiente | [docs/estado-actual.md](docs/estado-actual.md) |
| Qué sigue, aprobado o propuesto | [docs/hoja-de-ruta.md](docs/hoja-de-ruta.md) |
| Los 84 puntos y sus criterios de aceptación | [docs/criterios-1.3.6-a-1.4.0.md](docs/criterios-1.3.6-a-1.4.0.md) |
| Herramientas, permisos y límites de una sesión de Claude | [docs/entorno-desarrollo.md](docs/entorno-desarrollo.md) |
| Publicar en GitHub y en la Store | [docs/publicacion.md](docs/publicacion.md) |
| Betas por el canal privado de la Store | [docs/distribucion-privada.md](docs/distribucion-privada.md) |
| Seguridad, riesgos y contraseñas | [SECURITY.md](SECURITY.md), [docs/riesgos.md](docs/riesgos.md), [docs/contrasenas.md](docs/contrasenas.md) |
| Dependencias y cómo actualizarlas | [docs/dependencias.md](docs/dependencias.md) |
| Android: arquitectura, paridad y pendientes | [docs/android/](docs/android/) |
| Fases de la compilación y orden de las pruebas | [docs/integracion-continua.md](docs/integracion-continua.md) |
| Decisiones de arquitectura | [docs/adr/](docs/adr/) |
| Mediciones y registros | [docs/pruebas/](docs/pruebas/) |

## Reglas que no se negocian

1. **No publicar sin autorización expresa de Francisco.** Un push a `main` con un número de versión nuevo **publica solo** (ver «Compilación»).
2. **No pasar a la siguiente etapa sin su visto bueno.** La 1.4 no se empieza, ni se analiza, hasta que lo indique. La 1.3.9 está autorizada con sus cinco betas (2026-12-25), sin fusionar ni
   publicar.
3. **Costo cero.** Sin servicios externos ni dependencias nuevas innecesarias. Una dependencia nueva exige licencia compatible (nada de GPL ni AGPL),
   versión y SHA-256 fijados, y registro en `docs/dependencias.md` antes de agregarla.
4. **La integridad del PDF va primero.** Si una operación no se puede hacer de forma segura, se avisa y no se guarda.
5. **Nada de red, telemetría ni cuentas** en el programa. Tampoco descargar ni instalar programas.
6. **No subir PDF ni datos personales.** Los archivos que envíe Francisco sirven solo para depurar. Pruebas y capturas, con PDF ficticios.
7. **Conservar** el aislamiento, las funciones existentes y la fluidez de lectura. No usar trucos que solo bajen la memoria que muestra el
   Administrador de tareas.
8. Las credenciales, Partner Center y la Store los maneja él.
9. **No regresión.** Lo que ya funciona no se empeora ni se retira para mejorar otra cosa. Cada optimización es individual, medible y reversible, y se conserva
   solo si demuestra un beneficio real y repetible; si algo ya está bien, se da por completado con su evidencia y no se toca. No se quitan, debilitan ni
   desactivan pruebas o protecciones, ni se fuerzan liberaciones artificiales de memoria.

**Prioridades cuando dos cosas chocan:** 1 integridad de los documentos · 2 seguridad y privacidad · 3 conservar las funciones · 4 estabilidad · 5 fluidez ·
6 rendimiento y recursos · 7 tamaño de la instalación.

## Cómo trabajar con Francisco

- Responder **siempre en español de Chile, de «usted»**, breve y paso a paso. No programa hace años: explicar qué hacer y qué debería ver.
- Cuidar su cuota: agrupar cambios, evitar compilaciones de más y no repetir pruebas que ya pasaron.
- Decir con claridad lo que no se probó. Entregar capturas, resultados, mediciones y limitaciones al cerrar una beta.
- Prueba en su PC con Windows 11 y en Windows Sandbox. Los cambios se dan por validados cuando él lo dice.
- La interfaz nueva importante se le muestra como propuesta visual antes de programarla.

## Arquitectura

.NET 10 y WPF, C#, solo Windows x64. **Ningún paquete NuGet en el programa**; solo en las pruebas (xunit).

| Proyecto | Papel |
|---|---|
| `src/ThorPdf.App` | Interfaz y *broker*: el único proceso que toca archivos del usuario |
| `src/ThorPdf.Worker` | Motor: todo lo que interpreta un PDF. Un proceso por documento, más otros para OCR y traducción |
| `src/ThorPdf.Sandbox` | Lanza el motor en AppContainer sin capacidades y Job Object (1 proceso, 2 GiB) |
| `src/ThorPdf.Core` | Protocolo, límites, textos (`L`) y formato PDF puro (sin Windows): lo más reutilizable |
| `tests/` | `Core.Tests` (lógica), `Engine.Tests` (motor en el mismo proceso), `App.Tests` (ventana real con motores aislados) |

Motores nativos dentro del Worker: PDFium (sin V8 ni XFA), qpdf, Tesseract, Bergamot. Versiones en `native/*/*.lock.json`.

**Protocolo.** Tramas binarias por dos tuberías anónimas heredadas (`Core/Ipc/FrameIO.cs`, `Messages.cs`). Cada lado valida longitudes, rangos y bytes
sobrantes; los topes están en `Core/Limits.cs`. Mensaje nuevo: tipo en `MessageType`, registro y códec en `Messages.cs`, caso en `Worker/EngineLoop.cs`, método
en `App/Engine/RenderClient.cs` y prueba de ida y vuelta en `ProtocolTests`.

**Archivos.** El motor nunca abre rutas: el broker le duplica un *handle* de solo lectura. Así un PDF de cientos de MB no se copia en memoria.

**Cambios sin guardar.** Viven en el motor. El broker guarda en `Engine/ChangeLog` los mismos pedidos, solo en memoria, y los repite si el motor cae (64 MB por
documento, 256 MB en total). Si un cambio nuevo no pasa por ahí, se pierde en una caída.

**Guardar.** Se agrega al final (incremental) y el original queda intacto; se reescribe entero solo cuando hace falta. Siempre se escribe en un
temporal (`App/SafeFile`), el motor lo relee y lo compara (`PdfEngine.Verify`), se mira que nadie haya cambiado el destino (`FileStamp`) y se reemplaza de forma atómica.
Lo que PDFium agrega sin que haya cambiado se quita (`Core/Pdf/IncrementalTrim`); ante la duda, queda. Un cambio nuevo del motor debe anotar su página en `_changedPages`, o solo lo cubrirá la huella SHA-256 (`Seal`). Todo PDF que el motor entregue sale por `SendPdfAsync`, que la anota. Pasos posteriores a PDFium, en `Core/Pdf`: `XrefStreams`, `PdfAppendix`, `ReplyLinks`.

**Memoria.** `EngineMemoryPolicy` decide qué motores descansan o se reinician; `RenderCache` es una caché única con tope según la RAM. Una pestaña sin
cambios pierde su motor y lo recupera al volver.

**Dibujo.** De a una página por documento. `Engine/RenderTurns` da el turno a la más cercana a la que se lee, no a la que lo pidió antes; después van enlaces y miniaturas.

**Comentarios.** `Core/Pdf/CommentTree` arma las conversaciones y lo usan la ventana y el motor. Una respuesta es una nota con `/IRT`; un estado, una nota
oculta con `/State`. La marca verde o gris se pinta sobre los píxeles: no va al PDF ni se imprime.

**Idiomas.** El texto en español es la clave: `L.T("…")`, `L.F($"…")` y, en XAML, `{local:T '…'}`. El inglés va en `App/Idiomas/en.json`. Un texto sin traducir hace
fallar la compilación, salvo los mensajes del motor, que se agregan a mano. Los plurales simples los arregla `L`.

## Android (experimental)

Windows es la plataforma principal. Android busca primero igualar a la 1.3.6 y después seguir a Windows; la versión pública es la 2.0. Mismo repositorio, compilaciones
independientes (`android.yml`) y nada de Android en `ThorPdf.slnx`, `build.ps1`, el portable ni los MSIX. Publicar en Google Play, solo con autorización expresa.

Por cada función nueva de Windows:

1. Decidir si corresponde a Android.
2. Separar la lógica que se puede compartir y ponerla en `ThorPdf.Core` o en el motor, sin Windows. No copiarla: dos versiones terminan distintas.
3. Hacer el equivalente móvil si ya existe lo necesario, pensado para los dedos y no como copia de la ventana.
4. Si no se hace ahora, anotarlo como pendiente.
5. Agregar pruebas automáticas.
6. Actualizar la [matriz de paridad](docs/android/paridad-funcional.md), con su evidencia. «Compilado» no es «verificado», y «verificado» no es «validado por Francisco».

La aplicación no pide **ningún** permiso, tampoco internet: el CI lo comprueba en el APK. El motor corre en un proceso aislado por documento.

## Diseño de la interfaz

- Colores solo por recursos `Thor.*` (`ThorTheme.cs`), nunca fijos: hay claro, oscuro, siete acentos y alto contraste de Windows. Contraste de
  4,5:1 o más, exigido por pruebas.
- Segoe UI Variable, Segoe Fluent Icons (vienen con Windows), cuadrícula de 4 px, sombra solo en lo que flota.
- Siete pestañas por tarea: Inicio, Editar, Comentar, Organizar, Proteger, Convertir y Herramientas. Una fila; lo que no cabe va a «Más».
- Las herramientas apagadas explican qué falta. Lo definitivo va separado y en color de peligro.
- Textos cortos y en lenguaje común, sin jerga. Todo se maneja también con teclado y lector de pantalla.
- Nada flotante tapa la barra de página ni el contenido que se está leyendo.

## Decisiones importantes y sus motivos

| Decisión | Motivo |
|---|---|
| PDFium y no MuPDF | MuPDF es AGPL: obligaría a cambiar la licencia o pagar (ADR-0002, 0004) |
| Un proceso aislado por documento | Un PDF malicioso o que falla no afecta a los demás (ADR-0003) |
| WPF y no WinUI | Menos complejidad y sin runtime aparte (ADR-0001) |
| Store en vez de firma propia | SignPath rechazó la postulación y un certificado cuesta; Microsoft firma gratis (ADR-0006) |
| Sin ReadyToRun | Precaución, no solución: sin firma, el Control inteligente de aplicaciones bloquea con o sin él. Su ventaja y su efecto en los bloqueos no se han medido (ADR-0005) |
| Bergamot para traducir | Modelos pequeños, locales y con licencia compatible (ADR-0007) |
| Redactar convierte la página en imagen | Es lo único que garantiza que el texto no quede. Un resaltado negro **no** es ocultación |
| Modo de lectura solo en pantalla | El PDF, la impresión y lo exportado no cambian |
| Autor de los comentarios opcional y vacío | Privacidad: queda escrito dentro del PDF |
| Firmado o certificado: agregar al final o preguntar | Reescribir rompe la firma |
| 1.3.1 salió como 1.3.5 | Creció mucho durante las betas; no existe una 1.3.1 publicada |

## Problemas ya resueltos: no repetirlos

**PDFium**
- No escribe referencias entre objetos ni quita claves: por eso existe `ReplyLinks` (marca del mismo largo que se cambia por el enlace en el archivo ya generado).
- Una anotación nueva queda *dentro* de la página hasta que se dibuja o se llama a `FORM_OnAfterLoadPage`. Así no se la puede enlazar y MuPDF no la ve.
- `FPDFAnnot_GetColor` deja de funcionar cuando la anotación tiene dibujo, y PDFium pinta toda nota de amarillo. `DrawNotes` va **antes** de `FORM_OnAfterLoadPage`.
- Con tabla de referencias en un flujo (PDF 1.5+) el guardado incremental sale mal formado. Lo corrige `XrefStreams`. Edge y Chrome no lo delatan; qpdf sí.
- `FPDFAnnot_GetLinkedAnnot` ignora anotaciones sin `/Type` (pypdf no lo escribe).
- Al cambiar texto carga todos los objetos y el guardado incremental los agrega otra vez: el archivo se duplicaba. `IncrementalLimit` lo corta y
  se reescribe entero, salvo con firma o contraseña.
- El guardado incremental vuelve a escribir **todo objeto que se haya leído**, no solo lo cambiado: ver veinte páginas con fotos y poner una nota sumaba 14 MB. Lo
  corrige `IncrementalTrim`.
- Un dibujo de anotación con su `/BBox` lejos del origen no se ve en páginas giradas con MuPDF (SumatraPDF). THOR lo dibuja desde el origen (`DrawNote`).
- Al incrustar una fuente anota un solo código por dibujo, el último: con Arial, los espacios quedaban como U+00A0 y los guiones como U+00AD. Lo evita `FontCodes`.
- `FPDFText_GetFontSize` da el tamaño declarado, no el que se ve: hay que multiplicarlo por la escala de `FPDFText_GetMatrix`. Sin eso, las conversiones partían palabras.
- Guardar purga lo eliminado y cambia la numeración de las anotaciones: no conservar índices después.
- `FPDFPageObj_SetMatrix` no marca una imagen como cambiada: al deshacer volvía su recuadro, pero no ella. Después hay que llamar a `FPDFPageObj_Transform` sin mover nada.
- Escribe cada transparencia una sola vez y la borra al quitar un objeto que la usaba: otro con la misma quedaba opaco. Lo evita `RenewTransparency`.
- Reemplazar los datos de una imagen le quita su máscara. `HasMask` lo averigua dibujándola, porque no hay cómo preguntarlo.

**Aislamiento y empaquetado**
- El motor es `WinExe`: uno de consola necesita `conhost.exe` y el Job Object lo impide (0xC0000142).
- Ninguna DLL de MinGW en la carpeta principal: qpdf y Tesseract traen las mismas con otras versiones, y en MSIX Windows busca primero ahí (error 127).
- .NET admite **un solo** buscador de DLL por programa (`SetDllImportResolver`): con qpdf y Tesseract en el mismo motor, el segundo fallaba. Todos se registran en `NativeModules`.
- La Store exige que el cuarto número sea 0 y que suba alguno de los tres primeros. Cada paquete que se envía toma el siguiente número interno de `packaging/msix/versiones-store.json`, que no es la versión visible. Versión nueva sin su línea
  ahí: la compilación se detiene al comienzo.

**WPF**
- Tomar o soltar el ratón (`CaptureMouse`, `ReleaseMouseCapture`) entrega **en el acto** un `MouseMove` con la posición real, antes de volver. Al terminar un arrastre: primero olvidar sus campos, después quitar la figura y al final soltar el ratón (`MainWindow.Gestures`). Si no, el arrastre empieza de nuevo y su figura queda sin dueño.
- Asignar una lista nueva en cada cambio deja miles de elementos vivos en las vistas de WPF. Usar una sola colección y avisar `Reset` (`CommentList`).
- `Measure` con las mismas medidas devuelve un tamaño viejo si solo cambió un hijo. Recolocar en `SizeChanged`.
- Durante un apagado, WPF ignora «Cancelar»: se atiende `WM_QUERYENDSESSION`.
- Lo que se pide con una tecla mientras el motor está ocupado se puede pedir dos veces. Deshacer y rehacer van por `InTurnAsync`, y un cambio nuevo del documento debe abrir `Changing()`: si no, Ctrl+Z puede pasar de largo.
- El visor es uno solo para todas las pestañas, y al volver de Inicio se arma de nuevo: anotar el lugar **antes** de cambiar y restaurarlo cuando esté listo (`ShowLastPlace`).
- La página actual se busca por la posición de las filas (`PageInView`), no por las páginas que avisaron `Loaded`: ese aviso llega después de moverse la vista.
- Cambiar entre claro y oscuro devuelve la vista al comienzo, con el mismo visor y el mismo panel. Se detecta con un pincel del tema (`WatchTheme`) y se repone el lugar.
- Escribir un texto de la ventana dentro de `ScrollChanged` obliga a distribuirla otra vez: las pausas al arrastrar la barra casi se duplicaban. Se escribe una vez, con prioridad `Background`.
- `VirtualizingStackPanel` deja un momento las filas que ya no se ven colocadas a continuación de las visibles: su posición no sirve (`ShownRow`).
- Un elemento con `Margin.Left` queda recortado si crece y no cabe: medir lo que piden sus hijos (`PlacePageBar`).
- Las imágenes viven fuera de la memoria de .NET: sin una recolección explícita, cerrar pestañas no la devuelve.

**Office**
- No basta con conocer los tipos de ventana de Office para saber si pregunta algo: `OfficeWatch` cuenta cualquiera que quede esperando, y siempre hay un botón para mostrarla. En GitHub no hay Office: lo que dependa de él lo valida Francisco.

**Archivos**
- Si se generan varios intentos y se guarda uno que no es el último, la comprobación debe conocerlo: el motor recuerda las últimas copias (`_recentCopies`).
- En FAT32 un archivo borrado conserva su nombre mientras alguien lo tenga abierto; en NTFS no.
- Windows deja cambiar de nombre un archivo de solo lectura: hay que mirar el atributo antes de reemplazar.
- Agrandar un búfer nativo de cientos de MB exige el viejo y el nuevo a la vez: pedir el tamaño final desde el principio.

**Motor y conversiones**
- Cancelar un pedido de `RenderClient` a mitad deja ese motor detenido. Con el del documento abierto se termina el pedido y se mira la cancelación **entre páginas** (`ClientPages`); cortar de inmediato, solo en motores propios y
  temporales (OCR, traducción, imágenes a PDF).
- Dos `PdfEngine` abiertos a la vez en un mismo proceso hacen caer a PDFium: en las pruebas, de a uno.
- Lo que una conversión entrega sale de `GetPageContent`, que descarta lo tapado, invisible, apagado o fuera de la hoja (`InkMap`). No convertir desde `GetPageLayout`, que lo trae todo.
- Bergamot traduce cada renglón por separado: hay que darle párrafos enteros (`TranslationText`).
- El conversor se mide con `tools/desarrollo/conversiones/`. Que el archivo abra no prueba nada: mirar validez, parecido y edición por separado.

**Pruebas**
- Un clic simulado con `RaiseEvent` no cierra los botones `IsCancel`: llamar a `OnClick` (`ConversionWindow.Click`).
- Un diálogo que nadie cierra cuelga la prueba y arruina las siguientes. `WpfThread` dice cuál era y lo cierra.
- Mover el cursor real (`SetCursorPos`), no eventos simulados, y esperar a que el clic llegue antes de moverlo otra vez. Para el foco entre programas y las teclas, `RealInput`.
- Probar también con una página que tarde en dibujarse: con una liviana no se ven los problemas de orden.
- Una ventana cerrada sigue viva y trabajando si dejó un `DispatcherTimer` en marcha o quedó suscrita a un evento estático: detenerlo y soltarlo en `Closed`. Las pruebas abren cientos de `MainWindow`, y se volvían cada vez más lentas.
- Una prueba «intermitente» puede ser una que siempre tarda casi lo mismo que su límite: mirar cuánto demora cuando pasa (`--logger "console;verbosity=normal"`).
- La memoria privada del proceso de pruebas depende de lo que corrió antes: medir después de una recolección agresiva.
- Validar los PDF guardados con **otros** programas, no solo con THOR y PDFium.
- Conservar una mejora de rendimiento solo si la medición lo demuestra. Varias ideas razonables se descartaron así (`docs/pruebas/`).

## Seguridad en el código

- Una prueba prohíbe en `src/`: `File.AppendAllText`, `Console.Write`, `Debug.Write`, `Trace.Write`, `EventLog`, `ILogger`. No hay registros.
- Las contraseñas no van a registros, temporales, argumentos ni mensajes de error.
- Toda entrada del motor y del PDF se considera hostil: límite, validación y prueba con datos dañados.
- `THORPDF_UNSAFE_NO_APPCONTAINER` y `THORPDF_LPAC` son solo para diagnóstico.

## Metodología

1. Rama propia desde `main` y pull request en borrador.
2. Si algo es incierto, primero una prueba de viabilidad pequeña, con su resultado, antes de programar.
3. Ciclo `beta` → `rc` → final. El número está en `Directory.Build.props`; el detalle, en `CHANGELOG.md`.
4. Cada cambio lleva pruebas, textos en los dos idiomas, y manual en español e inglés si se nota al usar el programa.
5. Mensajes de commit en español, breves. Autor: `Francisco Caudillo Fuentes <thor-pdf@localhost>`.
6. Al cerrar: resultados en `docs/pruebas/`, `docs/estado-actual.md` al día y herramientas temporales fuera.

Código: comentarios y resúmenes en español que digan el **porqué**; clases parciales por tema (`PdfEngine.*`, `MainWindow.*`); nombres en inglés. Algunos archivos tienen
BOM o CRLF: conservarlos.

## Compilación, pruebas y GitHub Actions

`build.ps1` hace todo: descarga y verifica los motores, compila, prueba, publica el ZIP, la SBOM y los MSIX. La ventana y el motor **solo se compilan y prueban en
Windows**: en la práctica, en GitHub. Antes de subir, usar las revisiones locales de `tools/desarrollo/` (ver [entorno](docs/entorno-desarrollo.md)).

| Evento | Qué ocurre |
|---|---|
| Push a una rama cualquiera sin pull request | Nada |
| Pull request (abrir o actualizar) | `ci.yml`: compila, prueba y analiza. **No publica** |
| Push a `main` o etiqueta `v*` | Lo mismo y, si la versión de `Directory.Build.props` no existe como *release*, **la publica** |
| `[skip ci]` en el último commit | No se compila. Útil para documentación |
| Pull request que toca Android, el motor o `Core` | `android.yml`: APK de prueba, permisos y emulador. Aparte: no detiene a Windows |
| Lunes | `vigilancia.yml`: vulnerabilidades y versiones nuevas de los motores |

**Fases, estándar permanente también para la 1.4 y las siguientes** ([detalle](docs/integracion-continua.md)). Cada una empieza solo si la anterior terminó bien:

1. **Inicial:** versiones, motores, dependencias y compilación.
2. **Prioritarias:** las que fallaron la última vez, las nuevas, las de errores recientes, las que a veces fallan y las relacionadas con lo que cambió. Se eligen solas; se detiene en la primera que falle.
3. **Regresión:** la suite completa, siempre entera. Pasar la fase 2 no la reemplaza.
4. **Seguridad y paquetes:** SBOM, vulnerabilidades, ZIP, MSIX y su comprobación.

No se repite una prueba para que pase, ni se entregan paquetes si algo falló. El artefacto `diagnostico` y el resumen con los tiempos quedan siempre. `build.ps1 -Fase <nombre>` ejecuta una sola.

Dura entre 20 y 30 minutos, según la máquina que toque. Las pruebas escriben mediciones en el registro (`[MEDICION]`).
