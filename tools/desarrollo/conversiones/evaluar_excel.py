#!/usr/bin/env python3
"""Compara los libros de Excel que hace THOR PDF con lo que decía cada PDF. Uso: evaluar_excel.py <corpus> <carpeta con xlsx en modalidad «tablas»>

Lee cada libro con openpyxl (valores y tipos) y con LibreOffice (lo que se ve en pantalla): dos programas ajenos a THOR.
  celdas: las que están en su fila y columna con el texto del PDF, según LibreOffice · tipos: las que tienen el tipo y el valor exactos, donde la verdad los dice
  unidas: celdas combinadas en su lugar · fórmulas y vínculos: deben ser 0
"""
import concurrent.futures, datetime, html.parser, json, pathlib, re, subprocess, sys, tempfile

import openpyxl

EPOCH = datetime.datetime(1899, 12, 30)
flat = lambda s: ' '.join(str(s).split())


class Shown(html.parser.HTMLParser):
    """Las tablas del HTML que exporta LibreOffice, con el texto tal como se ve en cada celda."""
    def __init__(self): super().__init__(); self.sheets = []; self.text = None
    def handle_starttag(self, tag, attrs):
        a = dict(attrs)
        if tag == 'table': self.sheets.append([]); self.taken = set()
        elif tag == 'tr' and self.sheets: self.sheets[-1].append({}); self.column = 0
        elif tag == 'td':
            r = len(self.sheets[-1]) - 1
            while (r, self.column) in self.taken: self.column += 1
            self.taken |= {(r + i, self.column + j) for i in range(int(a.get('rowspan', 1))) for j in range(int(a.get('colspan', 1)))}
            self.text = ''
    def handle_endtag(self, tag):
        if tag == 'td': self.sheets[-1][-1][self.column] = self.text; self.text = None
    def handle_data(self, data):
        if self.text is not None: self.text += data


def shown(path):
    with tempfile.TemporaryDirectory() as tmp:
        subprocess.run(['soffice', f'-env:UserInstallation=file://{tmp}/perfil', '--headless', '--convert-to', 'html', '--outdir', tmp + '/out', str(path)], check=True, capture_output=True, timeout=120)
        page = Shown(); page.feed(open(f'{tmp}/out/{path.stem}.html', encoding='utf-8').read())
        return page.sheets


def same(cell, kind, value):
    v = cell.value
    if kind == 't': return (v is None and value == '') or (isinstance(v, str) and flat(v) == flat(value))
    if isinstance(v, (datetime.datetime, datetime.time)) and kind in 'dh': return (v.strftime('%Y-%m-%d') if kind == 'd' else v.strftime('%H:%M')) == value
    if isinstance(v, bool) or not isinstance(v, (int, float)) or kind in 'dh' or abs(v - value) > 1e-9: return False
    fmt = cell.number_format
    return {'p': '%' in fmt, 'm': '"' in fmt, 'n': '%' not in fmt and '"' not in fmt}[kind]


def rate(a, b): return f'{100 * a / b:.1f}%' if b else '–'


corpus, folder = map(pathlib.Path, sys.argv[1:3])
print('| Documento | tablas | celdas | tipos | unidas | fórmulas | vínculos | KB |\n|---|---|---|---|---|---|---|---|')
with concurrent.futures.ThreadPoolExecutor(4) as pool: files = sorted(folder.glob('*.xlsx')); files = [f for f in files if (corpus / (f.stem + '.json')).exists()]; views = dict(zip(files, pool.map(shown, files)))
totals = [0] * 4; problems = []
for truth in sorted(corpus.glob('*.json')):
    wanted = [t for p in json.loads(truth.read_text(encoding='utf-8'))['pages'] for t in p['tables']]
    path = folder / (truth.stem + '.xlsx')
    if not wanted or not path.exists(): continue
    book = openpyxl.load_workbook(path); view = views[path]; ok = n = typed = tn = spans = sn = 0
    for i, table in enumerate(wanted):
        if i >= len(book.worksheets): n += sum(len(r) for r in table['rows']); problems.append(f'{truth.stem}: falta la tabla {i + 1}'); continue
        sheet, seen = book.worksheets[i], view[i]
        for r, row in enumerate(table['rows']):
            for c, text in enumerate(row):
                n += 1; got = seen[r].get(c, '') if r < len(seen) else ''
                clean = lambda s: re.sub(r'(?<=\d)[.,](?=\d)', '¤', flat(s or '')).lower()  # el signo decimal que se ve depende de la región de quien mira
                if clean(got) == clean(text): ok += 1
                elif len(problems) < 25: problems.append(f'{truth.stem} tabla {i + 1} fila {r + 1} columna {c + 1}: se ve «{got}», decía «{text}»')
                if 'typed' in table:
                    tn += 1; kind, value = table['typed'][r][c]
                    if same(sheet.cell(r + 1, c + 1), kind, value): typed += 1
                    elif len(problems) < 25: problems.append(f'{truth.stem} tabla {i + 1} fila {r + 1} columna {c + 1}: {sheet.cell(r + 1, c + 1).value!r} {sheet.cell(r + 1, c + 1).number_format}, debía ser {kind} {value!r}')
        merged = {(m.min_row - 1, m.min_col - 1, m.max_row - m.min_row + 1, m.max_col - m.min_col + 1) for m in sheet.merged_cells.ranges}
        sn += len(table['spans']); spans += sum(tuple(s) in merged for s in table['spans'])
    formulas = sum(c.data_type == 'f' for s in book for r in s.iter_rows() for c in r); links = sum(c.hyperlink is not None for s in book for r in s.iter_rows() for c in r)
    totals = [a + b for a, b in zip(totals, (ok, n, typed, tn))]
    print(f'| {truth.stem} | {len(book.worksheets)}/{len(wanted)} | {rate(ok, n)} | {rate(typed, tn)} | {spans}/{sn} | {formulas} | {links} | {path.stat().st_size // 1024} |')
print(f'| **Total** | | {rate(*totals[:2])} | {rate(*totals[2:])} | | | | |')
print('\n'.join(problems))
