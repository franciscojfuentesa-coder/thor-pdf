#!/usr/bin/env bash
# Descarga PDFium para Android y lo verifica por SHA-256. Uso: native/fetch-pdfium-android.sh android-arm64 [android-x64]
set -euo pipefail
cd "$(dirname "$0")/pdfium"
lock() { python3 -I -c 'import json,sys; d=json.load(open(sys.argv[1]))
for k in sys.argv[2:]: d=d[k]
print(d)' pdfium-android.lock.json "$@"; }
[ "$(lock tag)" = "$(python3 -I -c 'import json; print(json.load(open("pdfium.lock.json"))["tag"])')" ] || { echo "PDFium de Android y de Windows deben ser la misma versión." >&2; exit 1; }
for target in "$@"; do
  mkdir -p "$target"
  if ! echo "$(lock "$target" librarySha256)  $target/libpdfium.so" | sha256sum -c --quiet 2>/dev/null; then
    curl -fsSL --retry 3 -o "$target/pdfium.tgz" "$(lock source)/releases/download/$(lock tag | sed 's#/#%2F#')/pdfium-$target.tgz"
    echo "$(lock "$target" archiveSha256)  $target/pdfium.tgz" | sha256sum -c --quiet
    tar -xzf "$target/pdfium.tgz" -C "$target" --strip-components=1 lib/libpdfium.so
    tar -xzf "$target/pdfium.tgz" -C "$target" LICENSE licenses # se entregan con el APK
    rm "$target/pdfium.tgz"
    echo "$(lock "$target" librarySha256)  $target/libpdfium.so" | sha256sum -c --quiet
  fi
  echo "PDFium $(lock pdfiumVersion) $target: verificado."
done
