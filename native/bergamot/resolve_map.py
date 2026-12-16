"""Traduce las direcciones (RVA) de la salida de la prueba a nombres de función usando el .map del enlazador."""
import bisect
import re
import subprocess
import sys

map_path, log_path = sys.argv[1], sys.argv[2]
entries = []
base = 0x180000000
with open(map_path, encoding="latin-1") as f:
    for line in f:
        m = re.match(r"^\s*[0-9a-f]{4}:[0-9a-f]{8}\s+(\S+)\s+([0-9a-f]{16})\s", line)
        if m:
            entries.append((int(m.group(2), 16) - base, m.group(1)))
entries.sort()
addrs = [e[0] for e in entries]
names = []
with open(log_path, encoding="utf-8", errors="replace") as f:
    for line in f:
        m = re.search(r"thorbergamot\.dll RVA 0x([0-9A-Fa-f]+)", line)
        if not m:
            continue
        rva = int(m.group(1), 16)
        i = bisect.bisect_right(addrs, rva) - 1
        names.append((rva, entries[i][1] if i >= 0 else "?", rva - (addrs[i] if i >= 0 else 0)))
try:
    out = subprocess.run(["undname"] + [n for _, n, _ in names], capture_output=True, text=True).stdout
except OSError:
    out = ""
for rva, name, off in names:
    print(f"0x{rva:X}  {name}+0x{off:X}")
print(out)
