# Contraseñas: dónde pasan y dónde no

Revisión del código de THOR PDF sobre el manejo de las contraseñas de los documentos (para abrir, de permisos y las que
se ponen al proteger). Primera revisión: 0.3.0-alpha.26. **Revalidada en 0.4.0-beta.5** (2026-12-16), sin regresiones.

## Cómo se revisó (0.4.0-beta.5)

| Búsqueda en `src/` | Resultado |
|---|---|
| Registros: `File.AppendAllText`, `Console.Write`, `Debug.Write`, `Trace.Write`, `EventLog`, `ILogger` | Ninguno. Lo comprueba en cada compilación la prueba automática `SourceGuardTests.NoLoggingApis`. |
| Archivos escritos: `File.WriteAll*` | Solo el PDF de salida (escritura atómica), las firmas manuscritas guardadas (DPAPI) y, para «Guardar como Word» con Word instalado, un PDF temporal del documento **sin cifrar**, que se borra al terminar. Los documentos protegidos nunca pasan por ese temporal: van a la conversión integrada. |
| Línea de comandos del motor | Solo `--in`, `--out` (identificadores de tuberías) y `--probe` (carpeta de la autoprueba). Lo comprueba `SourceGuardTests.WorkerCommandLine_OnlyCarriesPipeHandlesAndProbe`. |
| Variables de entorno | Solo se leen interruptores de diagnóstico (`THORPDF_UNSAFE_NO_APPCONTAINER`, `THORPDF_LPAC`); no se escribe ninguna. |
| Configuración y registro de Windows | No se guardan contraseñas. |
| Mensajes de error del motor | Textos fijos («La contraseña no es correcta.»); nunca incluyen la contraseña. Los errores de qpdf describen el archivo, no las contraseñas. |
| Aviso de contraseña débil | Los textos del aviso nunca repiten la contraseña (prueba `SecurityTests.Message_NeverContainsThePassword`). La fortaleza se evalúa al salir de la caja, no en cada tecla, para no dejar una copia en memoria por pulsación. |

## Garantías

| Dónde | Estado |
|---|---|
| Registros (logs) | THOR PDF no tiene registros: no escribe archivos de log, ni en el Visor de eventos, ni en la consola. |
| Archivos temporales | Ninguno. Los documentos se procesan en memoria; el único archivo que se escribe es el PDF de salida (de forma atómica, junto al destino) y nunca contiene contraseñas en claro. |
| Argumentos de procesos | El motor aislado se inicia solo con los identificadores de sus dos tuberías (`--in`, `--out`). Las contraseñas viajan por esas tuberías anónimas, que solo heredan el programa y su motor; no aparecen en la línea de comandos ni en variables de entorno. |
| Configuración y recientes | No se guardan contraseñas en ningún sitio (ni configuración, ni lista de recientes, ni registro de Windows). Las firmas guardadas (DPAPI) no tienen relación con contraseñas. |
| Mensajes de error | Los textos de error nunca incluyen la contraseña. |
| Portapapeles | Las cajas de contraseña de Windows no permiten copiar su contenido. |

## Copias en memoria (mientras el programa está abierto)

Desde la 0.3.0-alpha.26 se borran (se llenan de ceros) en cuanto dejan de hacer falta:

- la trama que lleva la contraseña al motor, en el programa (tras enviarla) y en el motor (tras leerla);
- los búferes intermedios al armar esa trama y la copia UTF-8 temporal al leerla;
- la copia que se entrega a PDFium para abrir el documento y las que se entregan a qpdf al proteger;
- las cajas de contraseña de la ventana «Proteger» al cerrarla.

Límite conocido: .NET guarda el texto de la contraseña en cadenas que no se pueden borrar a voluntad; quedan en la
memoria del proceso hasta que el recolector la reutiliza. Un programa con permisos para leer la memoria de THOR PDF (lo
que en Windows puede hacer cualquier programa del mismo usuario o un administrador) o un volcado de memoria completo
(desactivado por defecto en Windows) podría encontrarlas. Esto es así en cualquier lector de PDF; la protección contra
ese escenario es la seguridad de la propia cuenta de Windows.
