# Plan de pruebas — 0.3.0-beta.1

Objetivo: confirmar que la fase 3 funciona completa y que nada de las fases 1 y 2 se rompió. Todas las pruebas se hacen
en **Windows Sandbox** con el zip «portable» (clic derecho → Propiedades → **Desbloquear** antes de extraer).
Use PDF **sin datos personales** (por ejemplo, el formulario de ejemplo).

Anote cada prueba como **pasa** o **falla** (con captura si falla).

## A. Lo nuevo de la beta: limpieza sin restos

1. Abra el formulario de ejemplo. Ponga una **nota** con el texto `PRUEBA-SECRETA` y guarde con Ctrl+S como copia.
2. Abra esa copia. Herramientas → **Limpiar datos ocultos…** → marque «Quitar comentarios» → guarde como «- limpio».
3. Abra «- limpio» con el **Bloc de notas** (clic derecho → Abrir con → Bloc de notas).
4. Ctrl+F en el Bloc de notas y busque `PRUEBA-SECRETA`. **Pasa** si no lo encuentra.
   (En la 0.3.0-alpha.26 y anteriores el texto seguía dentro del archivo aunque no se viera.)

## B. Repaso rápido de la fase 3 (lo ya probado, una pasada)

1. **Comentar**: resalte, subraye y tache texto; quite un resaltado; ponga una nota, un dibujo, un rectángulo, un sello,
   una firma y un cuadro de texto. Mueva dos de ellos. Ctrl+Z una vez. Guarde con Ctrl+S y abra el resultado en Edge.
2. **Formulario**: rellene con clic en la página (Tab para avanzar), marque casillas, elija opción y lista. Guarde y
   ábralo en Edge.
3. **Proteger**: solo contraseña para abrir → Edge la pide. Solo restricciones (casillas por defecto) → Edge abre sin
   pedir nada y no deja rellenar ni dibujar. En THOR, «Quitar contraseña» pide la de permisos.
4. **Ocultar información**: marque una zona sobre un campo relleno, aplique, abra el resultado y busque (Ctrl+F) el
   texto ocultado en THOR y en Edge: no debe aparecer.

## C. Fases 1 y 2 (que no se haya roto nada)

1. Abra un PDF largo (p. ej. un manual): desplácese, zoom con Ctrl+rueda, Ctrl+F, miniaturas e índice.
2. Herramientas → Organizar: extraiga dos páginas, gire una y combine con otro PDF.
3. Comprima un PDF con imágenes y compare tamaños.
4. Abra un PDF con contraseña para abrir.

## D. Si algo falla

Copie el detalle con el botón «Copiar detalle» de la ventana de error (o haga una captura) y envíelo junto con el paso
en el que ocurrió.
