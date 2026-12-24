"""Resume lo que midió comparar.ps1. Uso: python resumen.py resultados.csv

Por documento y medida: mediana, percentil 95 y máximo de cada versión, y la diferencia entre medianas. Con nueve rondas el percentil 95 es
casi el máximo, y no hay muestras para un percentil 99.
"""
import statistics
import sys
from collections import defaultdict

data = defaultdict(lambda: defaultdict(lambda: defaultdict(list)))
with open(sys.argv[1], encoding='utf-8-sig') as rows:
    next(rows)
    for row in rows:
        document, _, variant, values = row.strip().split(';', 3)
        for pair in values.split(';'):
            name, value = pair.split('=')
            data[document][name][variant].append(float(value))


def p95(values):
    values = sorted(values)
    at = (len(values) - 1) * 0.95
    low = int(at)
    return values[low] + (values[min(low + 1, len(values) - 1)] - values[low]) * (at - low)


sys.stdout.reconfigure(encoding='utf-8')
for document, measures in sorted(data.items(), key=lambda d: (d[0].split('-')[0], int(d[0].split('-')[1]))):
    rounds = {len(v) for m in measures.values() for v in m.values()}
    print(f'\n### {document} MB (rondas por versión: {", ".join(map(str, sorted(rounds)))})\n')
    print('| Medida | Referencia: mediana / p95 / máx. | Candidata: mediana / p95 / máx. | Diferencia |')
    print('|---|---|---|---|')
    for name, variants in measures.items():
        old, new = variants['referencia'], variants['candidata']
        a, b = statistics.median(old), statistics.median(new)
        change = f'{(b - a) / a * 100:+.1f} %' if a else 'n/a'
        cell = lambda v: f'{statistics.median(v):.0f} / {p95(v):.0f} / {max(v):.0f}'
        print(f'| {name} | {cell(old)} | {cell(new)} | {b - a:+.0f} ({change}) |')
