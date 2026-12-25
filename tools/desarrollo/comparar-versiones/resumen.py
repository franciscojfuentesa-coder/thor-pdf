"""Resume lo que midieron comparar.ps1 y arranque.ps1. Uso: python resumen.py resultados.csv

Por documento y medida: mediana y máximo de cada versión, y la diferencia de la mediana con la primera. Con nueve rondas no hay muestras para los
percentiles 95 y 99 entre rondas; los que aparecen (p95, p99) se calculan dentro de cada ronda, con cientos de muestras.
"""
import statistics
import sys
from collections import defaultdict

data = defaultdict(lambda: defaultdict(lambda: defaultdict(list)))
variants = []
with open(sys.argv[1], encoding='utf-8-sig') as rows:
    next(rows)
    for row in rows:
        document, _, variant, values = row.strip().split(';', 3)
        if variant not in variants:
            variants.append(variant)
        for pair in values.split(';'):
            name, value = pair.split('=')
            data[document][name][variant].append(float(value))
if len(sys.argv) > 2:
    variants = sys.argv[2].split(',')

sys.stdout.reconfigure(encoding='utf-8')


def number(value):
    return f'{value:.0f}' if abs(value) >= 20 else f'{value:.1f}'


for document, measures in data.items():
    rounds = {len(v) for m in measures.values() for v in m.values()}
    print(f'\n### {document} (rondas por versión: {", ".join(map(str, sorted(rounds)))}): mediana (máx.)\n')
    print('| Medida | ' + ' | '.join(variants) + ' |')
    print('|---|' + '---|' * len(variants))
    for name, by in measures.items():
        base = statistics.median(by[variants[0]]) if by.get(variants[0]) else 0
        cells = []
        for variant in variants:
            values = by.get(variant)
            if not values:
                cells.append('–')
                continue
            middle = statistics.median(values)
            change = f' {(middle - base) / base * 100:+.0f} %' if base and variant != variants[0] else ''
            cells.append(f'{number(middle)} ({number(max(values))}){change}')
        print(f'| {name} | ' + ' | '.join(cells) + ' |')
