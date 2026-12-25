# Los 84 puntos: reparto y criterios de aceptación

Hoja de trabajo original de Francisco, del 24 de diciembre de 2026, sobre la 1.3.5. Se guarda tal como la entregó; solo cambia este encabezado.

| Parte | Estado |
|---|---|
| 1.3.6 | Publicada el 2026-12-25: [resultados](pruebas/resultados-1.3.6.md) |
| 1.3.7 | Programada; falta la validación manual de Francisco: [resultados](pruebas/resultados-1.3.7.md) |
| **1.3.8** | **Criterios aprobados por Francisco el 2026-12-25.** Inicio autorizado, sin fusionar ni publicar |
| 1.3.9 | Autorizada por Francisco el 2026-12-25, con sus cinco betas y ampliaciones en las conversiones. La beta.6 agrega lo observado en las pruebas manuales: [criterios y resultados](pruebas/resultados-1.3.9-beta6.md). Sin fusionar ni publicar |
| 1.4.0 en adelante | Propuesta. **No empezar ni analizar sin una autorización nueva** |

Los criterios no se ablandan: si uno no se puede cumplir, se anota el motivo y queda para que Francisco decida. Las pruebas con lectores comerciales, impresora o equipos reales
las hace él.

## Calendario propuesto

| Versión | Enfoque | Puntos |
|---|---|---:|
| 1.3.6 | Estabilidad y rendimiento | 16 |
| 1.3.7 | Lectura, pestañas y comentarios | 17 |
| 1.3.8 | Organización, imágenes, compresión e impresión | 20 |
| 1.3.9 | Texto, conversiones, OCR y consolidación | 14 |
| **1.4.0** | **Comparador inteligente** | Alcance propio |
| 1.4.1 | Productividad | 2 |
| 1.4.2 | Sesiones y recuperación persistente | 3 |
| 1.5 | Edición profesional y conservación de datos | 7 |
| 1.7 | OCR avanzado | 5 |
| **Total** | **67 antes del comparador y 17 posteriores** | **84** |

Las demás etapas del [plan general](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/main/docs/hoja-de-ruta.md) conservan su orden. El esfuerzo puede variar mucho entre dos puntos. Se pueden dividir los bloques en betas si una intervención exige validación adicional.

## Cómo trabajar con este documento

- Cada ID enlaza un archivo de referencia de la 1.3.5. Revisar la implementación vigente antes de modificarla. Este reparto parte de la revisión estática y no contiene nuevas pruebas ejecutadas.
- **Verificar** indica comportamiento ya observado en el código. **Medir** exige evidencia antes de optimizar. **Ampliar** parte de una función existente. **Candidata** requiere confirmar qué falta. **Limitación** recoge una restricción conocida.
- Registrar por ID el resultado inicial, el cambio, la prueba y las limitaciones. Si la función ya cumple, cerrar con evidencia. Si hay riesgo no resuelto, aplazar el ID con motivo y destino explícitos.
- Primera ronda en 1.3.6-beta.1 con cinco casos. Usar documentos ficticios, una carpeta de prueba y una unidad de capacidad limitada. En el caso de archivos grandes, trabajar con copias locales autorizadas y no subirlas al repositorio. Un fallo debe conservar tanto el original como los cambios recuperables.
- Mantener el aislamiento, procesamiento local, presupuesto cero, privacidad, compatibilidad en español e inglés y accesibilidad. Ejecutar pruebas específicas durante el trabajo y la batería completa antes de cerrar cada versión. Probar instalación y funcionamiento real en Windows cuando corresponda.
- Para rendimiento, alternar referencia y candidata en el mismo equipo durante nueve rondas como mínimo. Separar motor, ventana y consumo conjunto. Informar mediana, p95 y máximos de desplazamiento. Los ahorros de memoria, arranque y tamaño son hipótesis. Mantener ReadyToRun desactivado y el límite de 512 MB mientras no se apruebe una prueba aparte.
- Trabajar en ramas independientes, revisar antes de fusionar y solicitar autorización para publicar. Evitar cambios de versión en main que activen una publicación involuntaria.

## Maduración previa al comparador

### 1.3.6 · Estabilidad y rendimiento

**Criterio de cierre.** Cerrar sin pérdida las pruebas de guardado, recuperar cambios tras detener únicamente el motor y documentar resultados de memoria y apertura. Si una validación externa queda pendiente, indicar el riesgo.

**Bloque 1** · Primera beta propuesta

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T75](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Save.cs) | Ampliar | **Archivo modificado por otra aplicación** | Ya se comprueban longitud y fecha en algunas rutas. Ensayar sustitución externa y cambios del mismo tamaño antes de guardar. Ofrecer Guardar como sin sobrescribir. |
| [T76](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Save.cs) | Candidata | **Disco sin espacio y escritura interrumpida** | Simular falta de espacio al crear y al finalizar la copia. Mantener original y cambios pendientes, explicar el fallo y limpiar temporales. |
| [T77](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Save.cs) | Ampliar | **Integridad del resultado** | Verificar el archivo temporal antes del reemplazo cuando sea viable. Comprobar reapertura, número de páginas y campos esperados. Medir el coste en documentos grandes. |
| [T78](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Recovery.cs) | Verificar | **Recuperación ante fallo del motor** | Cerrar únicamente Worker. Verificar texto, notas, formularios y avisos de límites de 64 MB por PDF y 256 MB totales. Ensayar apagado cancelado en Windows aislado. |
| [T74](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Memory.cs) | Medir | **Archivos grandes y límite de 512 MB** | Medir primero 400–500 MB con comentarios. Evaluar lectura parcial y copias de memoria antes de estudiar 1 GB. Mantener límite y aislamiento durante la revisión. |

**Bloque 2**

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T09](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/ViewModels/DocumentViewModel.cs) | Medir | **Navegar por archivos extensos** | Medir primer contenido visible, saltos y desplazamiento rápido con texto, fotos y múltiples pestañas. |
| [T68](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Memory.cs) | Verificar | **Reposo de pestañas y caché adaptativa** | Ya se suspenden motores inactivos sin cambios y se ajusta la caché bajo presión. Probar 10 PDF, dos con cambios, alternar y reactivar sin perder estado. |
| [T70](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/ViewModels/DocumentViewModel.cs) | Verificar | **Prioridad y cancelación de renderizados** | La cola da prioridad a páginas visibles. Medir trabajo obsoleto al saltar de página y cambiar de zoom. Cancelar únicamente si se demuestra beneficio. |
| [T71](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Memory.cs) | Medir | **Pausas, memoria y liberación** | Registrar p50, p95, p99, máximo y memoria privada de todos los procesos. Medir en reposo antes y después del cierre. No forzar GC por una cifra visual. |
| [T72](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Memory.cs) | Medir | **Arranque en frío y ReadyToRun** | Separar primer inicio de aperturas calientes. ReadyToRun continúa desactivado. Experimentar solo con autorización, midiendo tamaño, memoria, bloqueo y arranque. |
| [T73](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Memory.cs) | Medir | **Tamaño instalado y ZIP** | Desglosar motores, recursos y paquetes. Comprobar OCR, traducción e instalación sin conexión tras cualquier reducción. |

**Bloque 3**

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T44](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Save.cs) | Ampliar | **Resumen de elementos que podrían perderse** | Ampliar avisos existentes por operación. Distinguir comentarios, formularios, contraseña, adjuntos, marcadores y firmas. Cancelar sin crear archivos. |
| [T46](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Convert.cs) | Verificar | **Verificar exportación sin Microsoft Office** | En Windows limpio exportar a DOCX, XLSX y PPTX. Corregir la contradicción del README si se confirma. Distinguir exportación de importación. |
| [T82](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.xaml.cs) | Ampliar | **Limpieza residual e informe de seguridad** | Ya hay informes de limpieza y aislamiento. Separar lo eliminado, lo que permanece y lo no analizado en lenguaje sencillo. No registrar datos del documento. |
| [T83](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.xaml.cs) | Medir | **Compatibilidad general tras guardar** | Reabrir las salidas en lectores independientes. Verificar selección, impresión, formularios, comentarios, contraseña y cambios posteriores a firmas con archivos de prueba. |
| [T84](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.xaml.cs) | Medir | **Validación de distribución y accesibilidad** | En Windows real comprobar actualización desde Store, preferencias, recientes y firma. Revisar teclado, lector de pantalla, 4K y dos escalados distintos. |

### 1.3.7 · Lectura, pestañas y comentarios

**Criterio de cierre.** Volver al punto de lectura en un PDF extenso, navegar sin mezclar pestañas y revisar comentarios en ambos idiomas con el teclado y el mouse.

**Bloque 1**

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T01](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Keyboard.cs) | Ampliar | **Recordar página, zoom y posición exacta** | Reabrir dos archivos distintos tras reiniciar. Restaurar el ancla de lectura incluso si cambió el ancho. Omitir rutas y posiciones si el historial está desactivado. Borrar ambos al limpiar recientes. |
| [T02](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/ViewModels/DocumentViewModel.cs) | Candidata | **Búsqueda opcional sin tildes** | «pagina» encuentra «página» sin alterar los rectángulos del resaltado. Distinguir ñ de n y permitir coincidencia exacta. |
| [T03](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/ViewModels/DocumentViewModel.cs) | Ampliar | **Panel de resultados con fragmentos** | Navegar por página y fragmento, ir a la coincidencia y cancelar al cambiar de consulta. Probar 2.000 páginas sin bloquear el teclado. |
| [T04](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Keyboard.cs) | Candidata | **Volver y avanzar por documento** | Desde la página 350 saltar a la 42 mediante enlace. Alt+← y Alt+→ o los botones laterales restauran posición y zoom sin mezclar pestañas. |
| [T05](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Keyboard.cs) | Candidata | **Desplazamiento suave opcional** | Comparar tiempos de cuadro con rueda y panel táctil. Respetar la reducción de animaciones de Windows. |

**Bloque 2**

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T06](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Tabs.cs) | Candidata | **Arrastrar pestañas** | Conservar el documento activo, los cambios y el orden al arrastrar. Esc cancela. |
| [T08](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Tabs.cs) | Candidata | **Reabrir pestaña cerrada** | Ctrl+Mayús+T abre la última ruta permitida. No prometer restaurar cambios descartados. Respetar privacidad y archivos eliminados. |
| [T24](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Notes.cs) | Candidata | **Cambiar color de notas existentes** | Modificar color desde la tarjeta. Conservar autor, respuestas y estados tras guardar y deshacer. |
| [T25](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Notes.cs) | Ampliar | **Tamaño de tarjeta y letra** | Ya se ajusta al espacio. Permitir cambio manual o ampliación de lectura sin modificar el formato de la anotación. |
| [T26](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Notes.cs) | Verificar | **Posición y botones accesibles** | Abrir notas largas en las cuatro esquinas con barra fija y flotante. Probar teclado, ambos idiomas y escalas de 100 a 200 %. Mantener accesibles Responder, Aplicar y Cancelar. |
| [T34](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Notes.cs) | Candidata | **Fechas regionales** | Validar es-CL y en-US, zona horaria y cambio de año. Usar las preferencias de Windows sin reescribir la fecha original. |

**Bloque 3**

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T27](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/ViewModels/DocumentViewModel.Comments.cs) | Ampliar | **Ordenar y filtrar por autor** | Añadir orden por fecha, página y autor al filtro de estados. Mantener las respuestas anidadas y soportar autor vacío. |
| [T28](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/ViewModels/DocumentViewModel.Comments.cs) | Ampliar | **Pendientes por página** | Contar hilos pendientes, sin contar dos veces las respuestas. Actualizar al cambiar estado y al deshacer. |
| [T30](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/ViewModels/DocumentViewModel.Comments.cs) | Candidata | **Multiselección y resolución en lote** | Mostrar cantidad afectada y notas bloqueadas. Deshacer como grupo y evitar modificaciones parciales silenciosas. |
| [T31](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/ViewModels/DocumentViewModel.Comments.cs) | Candidata | **Ocultar anotaciones en pantalla** | Alternar su visibilidad sin eliminarlas ni cambiar el archivo. Mantener formularios y ocultaciones definitivas. |
| [T33](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/ViewModels/DocumentViewModel.Comments.cs) | Ampliar | **Acciones dentro del panel lateral** | Responder, resolver y reabrir sin perder la página ni el borrador al cambiar de filtro. |
| [T35](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/ViewModels/DocumentViewModel.Comments.cs) | Medir | **Compatibilidad de comentarios** | Crear, responder, cambiar estado y reabrir sucesivamente en THOR, Acrobat, Foxit y PDF-XChange. Registrar versión y diferencias de cada lector. |

### 1.3.8 · Organización, imágenes, compresión e impresión

**Criterio de cierre.** Organizar documentos de prueba y comprobar el resultado después de guardarlo. Mantener el original intacto si se cancela o falla la operación. Revisar calidad y tamaño de la copia.

**Bloque 1**

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T36](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OrganizerWindow.cs) | Candidata | **Páginas en blanco y duplicadas** | Insertar antes o después, copiar tamaño u ofrecer formato. Duplicar sin vincular accidentalmente campos o anotaciones. |
| [T37](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OrganizerWindow.cs) | Ampliar | **Copiar páginas entre pestañas** | Ya se puede insertar un PDF. Añadir selección parcial entre dos documentos y validar páginas giradas y restricciones. |
| [T38](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OrganizerWindow.cs) | Verificar | **Multiselección y deshacer** | Ctrl y Mayús seleccionan varias miniaturas. Probar mover, eliminar, girar e insertar y luego Ctrl+Z antes de guardar. |
| [T39](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OrganizerWindow.cs) | Candidata | **Recorte y tamaño de página** | Separar recorte visual de redimensionado a A4, carta y oficio. Definir dimensiones exactas de oficio. No presentar recorte como eliminación de datos. |
| [T40](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.Core/PageRanges.cs) | Candidata | **Extraer pares e impares** | Probar 1, 2 y 11 páginas, con selección dentro de un intervalo y sin alterar el orden. |
| [T41](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OrganizerWindow.cs) | Candidata | **Dividir por tamaño máximo** | Comprobar el tamaño real de cada salida. Avisar si una página por sí sola supera el límite. |
| [T42](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OrganizerWindow.cs) | Candidata | **Dividir según marcadores** | Seleccionar nivel de índice. Resolver destinos repetidos, portada sin marcador y secciones vacías. |
| [T43](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OrganizerWindow.cs) | Candidata | **Intercalar dos documentos** | Alternar anversos y reversos, invertir el segundo conjunto si corresponde y conservar páginas sobrantes. |

**Bloque 2**

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T17](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Images.cs) | Verificar | **Proporciones al redimensionar** | Mantener proporciones por defecto y permitir tamaño libre con Mayús, incluso en páginas giradas. |
| [T18](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Images.cs) | Candidata | **Recorte individual** | Recortar sin desplazar otros objetos. Indicar si el recorte solo cambia lo visible. |
| [T19](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Images.cs) | Candidata | **Giro y transparencia** | Rotar una sola imagen y variar opacidad. Comprobar posición, transparencia y deshacer tras guardar una copia. |
| [T20](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Images.cs) | Candidata | **Precisión con teclado y medidas** | Mover con flechas y fijar ancho y alto en unidades físicas con bloqueo de proporciones. |
| [T21](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Images.cs) | Candidata | **Alineación y guías inteligentes** | Alinear centros y bordes con otros objetos. Permitir desactivar el ajuste y comprobarlo a distintos niveles de zoom. |
| [T22](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Images.cs) | Candidata | **Duplicar y copiar entre PDF** | Copiar una imagen entre documentos permitidos sin referencias rotas ni alterar el original. Respetar restricciones. |
| [T32](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.xaml.cs) | Candidata | **Imprimir con o sin anotaciones** | Distinguir impresión de visibilidad en pantalla. Comparar la vista previa y el PDF impreso con y sin comentarios. |

**Bloque 3**

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T23](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/CompressDialog.cs) | Ampliar | **Optimizar imágenes al guardar** | Ofrecer optimización explícita mediante el motor de compresión. Evitar recomprimir por defecto con cada guardado. |
| [T64](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/CompressDialog.cs) | Verificar | **Perfiles y resultado actual** | Verificar alta calidad, equilibrada y máxima reducción. Ya muestra tamaño final y porcentaje antes de guardar. Conservar texto y vectores. |
| [T65](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/CompressDialog.cs) | Candidata | **Tamaño objetivo y límite de calidad** | Probar reducir 18 MB a 5 MB con intentos acotados. Informar tamaño exacto si no cabe. No convertir páginas completas en fotos para cumplir la meta. |
| [T66](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/CompressDialog.cs) | Candidata | **Control personalizado** | Configurar resolución y calidad JPEG, con estimación identificada como tal y validación de valores extremos. |
| [T67](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/CompressDialog.cs) | Candidata | **Vista previa visual** | Comparar una página representativa antes y después a igual escala. Advertir de pérdida de detalle y permitir cancelar. |

### 1.3.9 · Texto, conversiones, OCR y consolidación

**Criterio de cierre.** Reabrir textos editados, contrastar las exportaciones con documentos de referencia y comprobar que cancelar OCR no altera el PDF. Repetir las regresiones críticas de la serie.

**Bloque 1**

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T10](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.TextEdit.cs) | Limitación | **Editar un cuadro de texto ya colocado** | Crear, guardar, reabrir y editar con doble clic. Preservar posición, autor y aspecto. Ctrl+Z restaura el texto anterior. |
| [T11](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.Worker/PdfEngine.TextEdit.cs) | Ampliar | **Conservar fuente y avisar de sustituciones** | Ya hay sustitución y aviso. Anticipar la sustitución cuando falten caracteres y comparar apariencia al guardar. Probar acentos, símbolos y fuentes parciales. |
| [T16](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Tabs.cs) | Candidata | **Rehacer con Ctrl+Y** | Distinguir texto en edición de historial del PDF. Volver a aplicar en orden, invalidar tras una nueva edición y respetar límites de memoria. |

**Bloque 2**

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T47](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Convert.cs) | Ampliar | **Fidelidad de Word** | Medir párrafos, saltos, fuentes, tablas, imágenes y orden de columnas con referencia conocida. Informar qué no pudo reconstruirse. |
| [T48](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Convert.cs) | Ampliar | **Excel y tipos de datos** | Reconstruir columnas y encabezados. Distinguir moneda chilena, coma decimal, fechas, códigos y ceros iniciales. Evitar fórmulas ejecutables procedentes del PDF. |
| [T50](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Convert.cs) | Ampliar | **Texto plano en orden lógico** | Probar dos columnas, encabezados y notas al pie. Evitar mezclar líneas y conservar Unicode. |
| [T51](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/ExportImagesDialog.cs) | Ampliar | **PDF a imágenes** | Ya hay rangos, PNG, JPEG y 72, 150 o 300 ppp. Evaluar control de calidad JPEG y resolución personalizada con límite de memoria. |
| [T52](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/ImagesToPdfWindow.cs) | Ampliar | **Imágenes a PDF** | Ya hay orden, A4, carta, tamaño de imagen y margen fijo. Añadir orientación y margen personalizable con vista previa. |
| [T53](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Convert.cs) | Ampliar | **Office a PDF con LibreOffice** | Comprobar detección, aviso de programa externo, cancelación, ausencia de procesos huérfanos y alternativa si Office no está disponible. |

**Bloque 3**

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T54](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OcrWindow.cs) | Verificar | **Detectar y omitir páginas con texto** | El modo ya existe. Probar documentos mixtos y páginas con una foto y un número de página. Documentar cuándo omitirlas deja texto sin reconocer. |
| [T55](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OcrWindow.cs) | Verificar | **Progreso y cancelación** | Cancelar durante una página. Al terminar esa página debe detenerse sin sustituir el documento ni dejar cambios incompletos. |
| [T56](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OcrWindow.cs) | Candidata | **OCR por rangos** | Reutilizar el selector de páginas. Probar 1,3,8-10, páginas omitidas y un índice inválido. Proteger el resto del documento. |
| [T62](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OcrWindow.cs) | Candidata | **Tamaño tras OCR** | Mostrar tamaño inicial, resultado y cantidad de páginas tratadas u omitidas antes de guardar. Evitar duplicar imágenes. |
| [T63](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.xaml.cs) | Medir | **Control de calidad de traducción local** | Probar español e inglés sin conexión. Revisar saltos, números, nombres propios y símbolos en texto seleccionado. No adelantar traducción integral. |

## 1.4.0 · Comparador inteligente

Reservado para dos PDF en paralelo, navegación sincronizada, lista de cambios y distinción de texto agregado, eliminado y modificado. Acordar por separado comparación visual, diferencias numéricas, páginas reordenadas e informes. Los 84 puntos no incluyen su implementación. Antes de iniciar, revisar resultados de la 1.3.9 y confirmar el alcance con Francisco.

## Mejoras conservadas para después del comparador

### 1.4.1 · Productividad

**Criterio de cierre.** Validar nuevas ventanas y exportación de revisiones por separado.

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T07](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Tabs.cs) | Candidata | **Separar una pestaña en otra ventana** | Probar dos pantallas con distinto escalado. Mantener una sola sesión de edición, sin duplicar motores ni perder borradores. |
| [T29](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/ViewModels/DocumentViewModel.Comments.cs) | Candidata | **Exportar comentarios** | PDF, CSV y XLSX con página, autor, fecha, respuestas y estado. Conservar acentos y tratar el texto como datos al abrir en hojas de cálculo. |

### 1.4.2 · Sesiones y recuperación persistente

**Criterio de cierre.** Acordar las reglas de privacidad antes de almacenar borradores. Validar cierres completos con datos ficticios.

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T69](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Memory.cs) | Ampliar | **Carga bajo demanda** | Restaurar primero la pestaña activa. Abrir las demás al seleccionarlas, validar la identidad del archivo y pedir credenciales cuando corresponda. |
| [T79](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Recovery.cs) | Limitación | **Recuperación tras cierre total o corte de luz** | Proponer borradores cifrados y opcionales por usuario. Reiniciar en una máquina de prueba, restaurar la última copia válida e indicar cuánto trabajo puede faltar. |
| [T80](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Recovery.cs) | Candidata | **Privacidad y ciclo de borradores** | Distinguir recientes de borradores. Definir cuota y caducidad, borrar al descartar o guardar y rechazar borradores dañados o de otra versión del archivo. |

### 1.5 · Edición profesional y conservación de datos

**Criterio de cierre.** Probar maquetación compleja, preservación de formularios y ocultación segura antes de sustituir las vías actuales.

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T12](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.Worker/PdfEngine.TextEdit.cs) | Candidata | **Formato de una selección** | Aplicar tamaño, color, negrita y cursiva a una palabra sin modificar el resto. Mantener el formato al reabrir. |
| [T13](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.Worker/PdfEngine.TextEdit.cs) | Candidata | **Alineación y espaciado** | Alinear, justificar, variar espacio entre párrafos e interlineado. Detectar desbordamiento antes de guardar. |
| [T14](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.Worker/PdfEngine.TextEdit.cs) | Ampliar | **Columnas, imágenes y solapamientos** | El desplazamiento vertical existente debe respetar tablas, pies y columnas. Rodear imágenes o pedir intervención si no cabe. |
| [T15](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.Worker/PdfEngine.TextEdit.cs) | Candidata | **Vista previa de cambios de diseño** | Previsualizar las zonas desplazadas. Cancelar deja el documento idéntico. |
| [T45](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Save.cs) | Limitación | **Preservar elementos compatibles al reorganizar** | Probar nombres de campo repetidos, remapeo de destinos y cifrado de salida. Nunca presentar una firma del original como válida sobre páginas alteradas. |
| [T49](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.Convert.cs) | Ampliar | **PowerPoint editable** | Conservar modo de imagen y texto en notas. Añadir opción con objetos editables y avisar de diferencias de maquetación. |
| [T81](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/MainWindow.xaml.cs) | Limitación | **Ocultar conservando texto no afectado** | Hoy se rasteriza la página afectada. Conservar texto externo solo si la eliminación se verifica en objetos, capas e imágenes. Mantener la vía conservadora si no se puede garantizar. |

### 1.7 · OCR avanzado

**Criterio de cierre.** Comparar contra transcripciones verificadas y medir errores por palabra, cifra y celda.

| ID y código de referencia | Estado inicial | Trabajo | Prueba o resultado esperado |
|---|---|---|---|
| [T57](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OcrWindow.cs) | Candidata | **Orientación y enderezado** | Probar escaneos a 90, 180 y 270 grados y desviaciones pequeñas. Alinear la capa de texto con la imagen original. |
| [T58](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OcrWindow.cs) | Candidata | **Ruido y contraste** | Probar preprocesamiento sobre una copia temporal. No borrar sellos ni firmas ni degradar el original. |
| [T59](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OcrWindow.cs) | Candidata | **Palabras de baja confianza** | Marcar candidatos a revisión, especialmente fechas e importes. Medir falsos positivos antes de elegir umbral. |
| [T60](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OcrWindow.cs) | Candidata | **Tablas escaneadas** | Evaluar columnas, filas, subtotales y separadores decimales con comparación celda por celda. |
| [T61](https://github.com/franciscojfuentesa-coder/thor-pdf/blob/v1.3.5/src/ThorPdf.App/OcrWindow.cs) | Candidata | **Perfiles rápido, equilibrado y preciso** | Comparar tiempo, memoria y errores con el mismo conjunto español e inglés. Mantener solo perfiles con diferencias útiles. |


