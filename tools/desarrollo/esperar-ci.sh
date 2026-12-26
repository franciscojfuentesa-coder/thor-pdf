#!/usr/bin/env bash
# Espera la compilación del último commit ya subido y resume el resultado. Uso: tools/desarrollo/esperar-ci.sh [registro]
# Solo lee (API REST). La compilación no siempre empieza: requiere un pull request, main o una etiqueta v*.
set -u
log=${1:-/tmp/ci.log}; repo=repos/franciscojfuentesa-coder/thor-pdf
sha=$(git rev-parse HEAD); id=
for _ in $(seq 20); do
  id=$(gh api "$repo/actions/runs?head_sha=$sha" -q '[.workflow_runs[]|select(.name=="CI")][0].id // empty'); [ -n "$id" ] && break; sleep 6
done
[ -n "$id" ] || { echo "No hay ninguna compilación para $sha."; exit 1; }
until [ "$(gh api "$repo/actions/runs/$id" -q .status)" = completed ]; do sleep 20; done
gh api "$repo/actions/runs/$id" -q '.conclusion+" "+.html_url'
job=$(gh api "$repo/actions/runs/$id/jobs" -q '.jobs[]|select(.name=="build").id')
gh api "$repo/actions/jobs/$job/logs" > "$log"
grep -a -E "error [A-Z]+[0-9]+|\[FAIL\]|Passed!|Failed!|Test Run Aborted|test run was aborted" "$log" | sed 's/^.\{29\}//' | sort -u | cut -c1-400 | head -40
grep -a -n "Error Message" -A9 "$log" | sed 's/^[0-9]*.\{29\}//' | cut -c1-230 | head -50
grep -a -E "\[(RESUMEN|FALLO|STORE|PAQUETE)\]" "$log" | cut -c30-330
grep -a "\[MEDICION\]" "$log" | cut -c30-260
# Imágenes de la interfaz, si build.ps1 lleva el bloque temporal de vistas-en-el-registro.ps1.
python3 -I - "$log" <<'P'
import re, sys, base64, collections, pathlib
vistas = collections.OrderedDict()
for linea in open(sys.argv[1], errors='ignore'):
    if m := re.search(r'\[VISTA\] ([\w.-]+) (\S+)', linea): vistas.setdefault(m[1], []).append(m[2])
destino = pathlib.Path(sys.argv[1]).with_suffix('.vistas')
for nombre, partes in vistas.items():
    destino.mkdir(exist_ok=True); (destino / nombre).write_bytes(base64.b64decode(''.join(partes))); print(destino / nombre)
P
