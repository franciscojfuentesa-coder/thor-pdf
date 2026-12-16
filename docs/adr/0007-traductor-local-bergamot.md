# ADR-0007: Traductor local con bergamot-translator (motor de Firefox Translations)

- Estado: aceptada (2026-12-16)
- Decisión del responsable: Francisco Caudillo Fuentes

## Contexto

La fase 4 incluye traducir texto inglés ↔ español sin conexión, dentro del motor aislado, con modelos verificados
y actualizables. Se compararon los modelos de Firefox Translations (proyecto Bergamot, MPL-2.0, ~20-35 MB por
dirección, muy rápidos en CPU) y OPUS-MT de la Universidad de Helsinki (CC-BY 4.0, ~61 MB por dirección en int8,
algo mejor calidad pero más lentos).

## Decisión

- Motor: bergamot-translator (mozilla/translations, carpeta `inference`, commit fijado en
  `native/bergamot/bergamot.lock.json`), compilado para Windows x64 como `thorbergamot.dll` con un puente en C
  propio (`native/bergamot/thor_bergamot.cpp`). Se compila con las fuentes «compatibles con WASM» (sin MKL ni hilos,
  multiplicación de matrices con intgemm/onnxjs) y pcre2 estático.
- Modelos: versión **base** (no «tiny») de Firefox Translations: en→es 2.1 y es→en 2.0, cada uno con modelo int8
  (intgemm con alfas), lista corta léxica y vocabulario; ~37 MB por dirección. Fijados por ubicación, tamaño y SHA-256.
- Carga bajo demanda: nada se carga hasta la primera traducción y solo la dirección usada. El motor aislado lee los
  archivos, verifica tamaño y SHA-256 en memoria contra `traductor/manifest.json` y entrega esos mismos bytes al
  motor (sin ventana entre verificación y uso). El motor de traducción no abre archivos ni usa red.
- Modularidad: los modelos y el manifiesto viven en la carpeta `traductor`; actualizar modelos es reemplazar esa
  carpeta (y el bloqueo del repositorio).

## Hallazgos

- Marian indexa la lista de nombres de vocabulario de la configuración al construir la capa de embeddings aunque los
  vocabularios lleguen en memoria; con la lista vacía lee fuera de rango. En WebAssembly no falla por casualidad
  (la dirección 0x18 es válida); en Windows provoca un acceso inválido. El puente agrega nombres ficticios.
- En compilaciones nativas no existen `registerSourceLanguage`/`registerTargetLanguage` (solo WASM).

## Consecuencias

- El ZIP crece ~80 MB (motor de 6,2 MB y modelos, que apenas se comprimen).
- La compilación del motor tarda ~20 minutos; en CI se guarda en caché mientras no cambien sus fuentes ni el bloqueo.
- Pendiente: medir calidad (COMET/chrF) sobre un corpus propio y evaluar modelos más nuevos cuando Mozilla los publique.
