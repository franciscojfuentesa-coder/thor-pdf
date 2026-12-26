"""Los mismos tipos de documento, pero hechos por otros programas: Chrome (desde HTML), LibreOffice Writer y LibreOffice Calc.

Cada uno escribe el PDF a su manera (orden de las letras, espacios, bordes, fondos), y un lector afinado con un solo programa falla con los demás.
Uso: python3 corpus_programas.py <carpeta>. Necesita Chromium y LibreOffice. Todo el contenido es inventado."""
import base64, io, json, subprocess, sys, tempfile
from pathlib import Path

import docx
from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_BREAK
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Cm, Pt, RGBColor
from openpyxl import Workbook
from openpyxl.styles import Alignment, Border, Font, PatternFill, Side

import corpus
from corpus import photo, prose

CHROME = next((str(p) for p in Path('/opt/pw-browsers').glob('chromium-*/chrome-linux*/chrome')), 'chromium')


def png(im):
    b = io.BytesIO(); im.save(b, 'PNG'); return b.getvalue()


def save(folder, name, pages, hidden=()):
    base = dict(text=[], tables=[], images=0, headings=[], lists=[], links=[])
    (folder / f'{name}.json').write_text(json.dumps(dict(pages=[base | p for p in pages], hidden=list(hidden)), ensure_ascii=False, indent=1))


def web(folder):
    t = [prose(60, 2000 + i) for i in range(8)]; li = [prose(9, 2100 + i) for i in range(7)]
    sales = [['Sucursal', 'Unidades', 'Ingreso', 'Variación'], ['Arica', '120', '$1.250.000', '12,5 %'], ['Temuco', '87', '$980.400', '-3,2 %'], ['Puerto Montt', '45', '$512.900', '0,0 %'], ['Total', '252', '$2.743.300', '4,1 %']]
    spans = [['Turno', 'Personas', '', 'Observaciones'], ['', 'Día', 'Noche', ''], ['Lunes', '4', '2', 'Sin novedad'], ['Martes', '5', '3', prose(12, 2200)]]
    row = lambda r, tag='td': '<tr>' + ''.join(f'<{tag}>{c}</{tag}>' for c in r) + '</tr>'
    html = f'''<!doctype html><meta charset=utf8><style>@page{{size:A4;margin:20mm}}body{{font:11pt/1.5 "Liberation Sans";color:#222}}h1{{font-size:24pt;color:#0b3d91;margin:0 0 4pt}}
    h2{{font-size:15pt;border-bottom:1.5pt solid #0b3d91;padding-bottom:2pt;break-after:avoid}}h3{{font-size:12.5pt;color:#555;break-after:avoid}}p,li,table,blockquote{{break-inside:avoid}}
    .z{{border-collapse:collapse;width:100%}}.z th{{background:#0b3d91;color:#fff;text-align:left;padding:5pt 7pt}}.z td{{padding:5pt 7pt}}.z tr:nth-child(odd) td{{background:#eef2fa}}.z td:nth-child(n+2),.z th:nth-child(n+2){{text-align:right}}
    .b{{border-collapse:collapse}}.b td,.b th{{border:.75pt solid #888;padding:4pt 6pt;vertical-align:middle}}blockquote{{margin:0;padding:8pt 12pt;background:#fff6d6;border-left:3pt solid #e0a800}}
    .c{{columns:2;column-gap:10mm;text-align:justify}}.c p{{margin:0 0 6pt}}code{{font-family:"DejaVu Sans Mono";font-size:9pt}}</style>
    <h1>Informe trimestral inventado</h1><p>{t[0]} Lea <a href="https://ejemplo.invalid/informe">el informe completo</a> antes de la <b>reunión general</b>.</p>
    <h2>Resultados por sucursal</h2><p>{t[1]}</p><table class=z>{row(sales[0], 'th')}{''.join(map(row, sales[1:]))}</table>
    <h3>Pendientes</h3><ul><li>{li[0]}<li>{li[1]}<ul><li>{li[2]}<li>{li[3]}</ul><li>{li[4]}</ul><blockquote>{t[2]}</blockquote>
    <h2 style="break-before:page">Turnos</h2><p>{t[3]}</p><table class=b><tr><th rowspan=2>Turno<th colspan=2>Personas<th rowspan=2>Observaciones</tr><tr><th>Día<th>Noche</tr>{row(spans[2])}{row(spans[3])}</table>
    <p><img src="data:image/png;base64,{base64.b64encode(png(photo(420, 200, 77))).decode()}" width=420 height=200></p><ol><li>{li[5]}<li>{li[6]}</ol>
    <h2>Opinión</h2><div class=c><p>{t[4]}</p><p>{t[5]}</p><p>{t[6]}</p></div>'''
    with tempfile.TemporaryDirectory() as tmp:
        (Path(tmp) / 'a.html').write_text(html)
        subprocess.run([CHROME, '--headless', '--no-sandbox', '--disable-gpu', '--no-pdf-header-footer', f'--user-data-dir={tmp}/perfil', f'--print-to-pdf={folder}/navegador.pdf', f'{tmp}/a.html'], check=True, capture_output=True, timeout=60)
    save(folder, 'navegador', [
        dict(text=['Informe trimestral inventado', f'{t[0]} Lea el informe completo antes de la reunión general.', 'Resultados por sucursal', t[1], 'Pendientes', *('• ' + x for x in li[:5]), t[2]], tables=[dict(rows=sales, spans=[], borders=False)],
             headings=['Informe trimestral inventado', 'Resultados por sucursal', 'Pendientes'], lists=li[:5], links=['https://ejemplo.invalid/informe']),
        dict(text=['Turnos', t[3], '1. ' + li[5], '2. ' + li[6], 'Opinión', *t[4:7]], tables=[dict(rows=spans, spans=[], borders=True)], images=1, headings=['Turnos', 'Opinión'], lists=li[5:7])])


def field(p, code):
    for kind in ('begin', None, 'end'):
        r = p.add_run()._r
        if kind: e = OxmlElement('w:fldChar'); e.set(qn('w:fldCharType'), kind)
        else: e = OxmlElement('w:instrText'); e.text = code
        r.append(e)


def writer(folder):
    d = docx.Document(); s = d.sections[0]; s.page_width, s.page_height = Cm(21.59), Cm(27.94); s.left_margin = s.right_margin = Cm(2.5); s.top_margin = s.bottom_margin = Cm(2.5)
    d.styles['Normal'].font.name = 'Carlito'; d.styles['Normal'].font.size = Pt(11)
    s.header.paragraphs[0].text = 'Procedimiento interno ficticio'; f = s.footer.paragraphs[0]; f.alignment = WD_ALIGN_PARAGRAPH.CENTER; f.add_run('Página '); field(f, 'PAGE')
    pages, header = [], 'Procedimiento interno ficticio'
    for n in range(1, 4):
        p = dict(text=[], tables=[], images=0, headings=[], lists=[], links=[], header=header); pages.append(p)
        def add(text, style=None, align=None):
            q = d.add_paragraph(text, style); q.alignment = align; q.paragraph_format.widow_control = False; p['text'].append(text); return q
        q = d.add_heading(f'Etapa {n}: ' + prose(3, 3000 + n).rstrip('.'), 1); p['text'].append(q.text); p['headings'].append(q.text)
        if n > 1: q.paragraph_format.page_break_before = True
        add(prose(75, 3100 + n), align=WD_ALIGN_PARAGRAPH.JUSTIFY); q = d.add_heading('Requisitos', 2); p['text'].append(q.text); p['headings'].append(q.text)
        for i in range(3):
            t = prose(8 + 9 * i, 3200 + 10 * n + i); d.add_paragraph(t, 'List Bullet' if n != 2 else 'List Number'); p['text'].append('• ' + t); p['lists'].append(t)
        rows = [['Ítem', 'Responsable', 'Vence', 'Monto']] + [[f'{n}{i}0{i}', ('Área de compras', 'Bodega central', 'Persona de Prueba')[i % 3], f'{10 + i}/0{n}/2031', f'{(i + 2) * n * 13450:,}'.replace(',', '.')] for i in range(1, 6)]
        t = d.add_table(len(rows), 4, 'Table Grid' if n < 3 else None); p['tables'].append(dict(rows=rows, spans=[], borders=n < 3))
        for r, row in enumerate(rows):
            for c, v in enumerate(row):
                q = t.cell(r, c).paragraphs[0]; q.add_run(v).bold = r == 0
                if c == 3: q.alignment = WD_ALIGN_PARAGRAPH.RIGHT
        add(''); p['text'].pop(); add(prose(45, 3300 + n)); d.add_picture(io.BytesIO(png(photo(400, 220, 3400 + n))), Cm(9)); d.paragraphs[-1].alignment = WD_ALIGN_PARAGRAPH.CENTER; p['images'] = 1
        q = add(f'Figura {n}. ' + prose(5, 3500 + n), align=WD_ALIGN_PARAGRAPH.CENTER); q.runs[0].italic = True; q.runs[0].font.size = Pt(9); q.runs[0].font.color.rgb = RGBColor(90, 90, 90); add(prose(30, 3600 + n))
    convert(folder, 'procesador', d); save(folder, 'procesador', pages)


def calc(folder):
    b = Workbook(); w = b.active; w.title = 'Presupuesto'; thin = Side(style='thin', color='999999'); rows = [['Código', 'Concepto', 'Cantidad', 'Unitario', 'Total', 'Avance', 'Fecha']]
    for i in range(1, 31):
        q, u = (i * 7) % 23 + 1, 1250 * (i % 9 + 1); rows.append([f'{i:06d}', prose(3 + i % 3, 4000 + i).rstrip('.'), q, u, q * u * (-1 if i % 7 == 0 else 1), (i * 13 % 101) / 100, f'{i % 28 + 1:02d}/0{i % 9 + 1}/2031'])
    w.append(['Presupuesto ficticio de obras']); w['A1'].font = Font(bold=True, size=14); w.append([])
    shown = []
    for r, row in enumerate(rows):
        w.append(row); cells = w[r + 3]
        for c, x in enumerate(cells):
            x.border = Border(thin, thin, thin, thin); x.font = Font(bold=r == 0)
            if r == 0: x.fill = PatternFill('solid', fgColor='DDE6F0'); x.alignment = Alignment(horizontal='center')
            elif c in (3, 4): x.number_format = '"$"#,##0'
            elif c == 5: x.number_format = '0%'
        money = lambda v: ('-' if v < 0 else '') + '$' + f'{abs(v):,}'.replace(',', '.')
        shown.append(row if r == 0 else [row[0], row[1], str(row[2]), money(row[3]), money(row[4]), f'{row[5]:.0%}'.replace('%', ' %'), row[6]])
    for c, width in zip('ABCDEFG', (9, 34, 10, 11, 13, 9, 12)): w.column_dimensions[c].width = width
    w.page_setup.orientation = 'landscape'; w.page_setup.paperSize = 9
    convert(folder, 'planilla', b); save(folder, 'planilla', [dict(text=['Presupuesto ficticio de obras'], tables=[dict(rows=shown, spans=[], borders=True)], headings=['Presupuesto ficticio de obras'])])


def convert(folder, name, document):
    ext = 'xlsx' if isinstance(document, Workbook) else 'docx'
    with tempfile.TemporaryDirectory() as tmp:
        document.save(f'{tmp}/{name}.{ext}')
        subprocess.run(['soffice', f'-env:UserInstallation=file://{tmp}/perfil', '--headless', '--convert-to', 'pdf', '--outdir', str(folder), f'{tmp}/{name}.{ext}'], check=True, capture_output=True, timeout=90, env={'LANG': 'es_CL.UTF-8', 'PATH': '/usr/bin:/bin', 'HOME': tmp})


if __name__ == '__main__':
    out = Path(sys.argv[1]); out.mkdir(parents=True, exist_ok=True); corpus.fonts()
    for make in (web, writer, calc): make(out)
    print('3 documentos en', out)
