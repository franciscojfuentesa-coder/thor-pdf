# Arquitectura de THOR PDF para Android

Estado: **experimental**, iniciado el 2026-12-25. No está publicado. Avance: [hoja de ruta](hoja-de-ruta.md) y [paridad](paridad-funcional.md); motivos: [decisiones técnicas](decisiones-tecnicas.md).

## Qué se comparte con Windows

| Pieza de Windows | En Android | Cómo |
|---|---|---|
| `ThorPdf.Core`: protocolo, límites, textos, formato PDF, conversiones | **Igual** | Referencia directa al proyecto. No tiene nada de Windows |
| Código del motor (`ThorPdf.Worker`) | **Igual**, salvo cuatro archivos | Los mismos archivos, enlazados y no copiados. Quedan fuera el arranque, las defensas y la autoprueba propias de Windows, y los códecs de imagen de Windows |
| PDFium | **Misma versión** (chromium/8206, sin V8 ni XFA) | Binario para ARM64 del mismo proyecto, fijado por SHA-256 en `native/pdfium/pdfium-android.lock.json`. La descarga falla si las dos versiones no coinciden |
| Aislamiento: AppContainer y Job Object | **Equivalente** | Servicio `isolatedProcess` de Android: ver abajo |
| Interfaz (WPF) | **Nueva** | WPF no existe en Android. Colores y textos sí se comparten |
| qpdf, Tesseract, Bergamot | **Pendientes** | Hay que compilarlos para ARM64. Son C++ y tienen licencia compatible |
| Word, Excel y PowerPoint sin Office | **Aprovechable** | Los escribe `ThorPdf.Core`, sin Office. Falta la ventana |

## Cómo funciona

```
Ventana (MainActivity, PagesView)                Motor (EngineService, un proceso aislado por documento)
  elige un documento con el selector del sistema
  recibe un descriptor de solo lectura  ───────►  lee solo ese descriptor, por partes
  EngineLink ──── dos tuberías, mismo protocolo ► EngineLoop + PdfEngine + PDFium
  valida todo lo que recibe, dibuja     ◄───────  páginas ya dibujadas
```

- **El motor no puede abrir archivos ni usar la red.** Android le da una identidad propia, sin permisos ni acceso a los archivos de THOR. Un documento malicioso que lo tome queda encerrado ahí.
- **La ventana no interpreta el PDF.** Valida cada respuesta con el mismo código de Windows.
- **Si el motor cae**, se arranca otro y se reabre el mismo archivo en la misma página. Tras tres caídas, el documento se cierra con un aviso.
- **Sin permisos.** Ni internet ni almacenamiento: Android entrega solo lo que la persona elige. El CI rechaza un APK que pida alguno.
- **Memoria.** Una sola página dibujada a la vez, las visibles más las vecinas en memoria, con un tope según la RAM (48 a 160 MB, la misma regla de Windows). En equipos con menos de 6 GB, cada
  imagen llega a 8 millones de puntos en vez de 16.
- **Varios documentos.** Solo el que se mira tiene motor. Los demás guardan su lugar y el archivo abierto, y al volver se abren de nuevo.
- **Recientes.** Nombre, lugar y modo, en la carpeta privada de THOR, sin respaldo en la nube. Se pueden borrar o apagar. Del contenido no se guarda nada.
- **Enlaces externos.** THOR muestra la dirección, pregunta y se la pasa a otra aplicación: él no tiene internet.
- **Gesto de atrás.** Cierra lo que esté encima (panel, selección, búsqueda), vuelve de un enlace y por último cierra el documento. `enableOnBackInvokedCallback` va en falso: si no, desde Android 16 el gesto no llegaría.
- **Batería.** En reposo no hay animaciones ni trabajo periódico.

## Archivos

| Archivo de `src/ThorPdf.Android` | Papel |
|---|---|
| `MainActivity.cs` | Bienvenida, visor, contraseña, menús, tema |
| `MainActivity.Documents.cs` | Documentos abiertos, recientes, atrás y adelante, imprimir |
| `MainActivity.Search.cs` | Buscar, texto elegido, enlaces y teclado |
| `MainActivity.Panel.cs` | Índice, miniaturas y resultados |
| `PagesView.cs` y `PagesView.Marks.cs` | Dibujo y gestos; lo encontrado y lo elegido |
| `SearchResults.cs` y `RecentPdfs.cs` | Solo datos, sin Android: se prueban en cualquier equipo |
| `PageStrip.cs` | Las cuentas del visor, sin Android: se prueban en cualquier equipo |
| `DocumentSource.cs` | Abrir lo que entrega el selector |
| `OpenedPdf.cs` y `EngineLink.cs` | Documento abierto y conexión con su motor |
| `EngineService.java` y `EngineBinder.cs` | El lado aislado |
| `EngineAndroid.cs` | Autoprueba del aislamiento y lo que el motor aún no puede hacer aquí |
| `Pruebas*.cs` | Pruebas en emulador. No van en el APK que se entrega |

## Compilar

`.github/workflows/android.yml` lo hace en cada pull request que toca Android, `Core` o el motor. Necesita el SDK de .NET 10, `dotnet workload install android`, JDK 21 y el SDK de Android:

```bash
native/fetch-pdfium-android.sh android-arm64
```

```bash
dotnet publish -c Release src/ThorPdf.Android
```

No está en `ThorPdf.slnx` ni en `build.ps1`: compilar Windows no necesita nada de esto, y el portable y los MSIX no llevan nada de Android.
