"""Documentos ficticios para medir las conversiones, con lo que cada uno debería dar. Uso: python3 corpus.py <carpeta>

Nada proviene de documentos reales: nombres, montos y empresas son inventados. Junto a cada PDF queda un .json con el texto por párrafos en orden de
lectura, las tablas, las imágenes y lo que NO debe aparecer (tapado, recortado o fuera de la página)."""
import io, json, math, random, sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
from reportlab.lib.colors import HexColor, black, white
from reportlab.lib.pagesizes import A4, A5, landscape, letter
from reportlab.lib.utils import ImageReader, simpleSplit
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.pdfgen import canvas

FONTS = {}
def fonts():
    base = Path('/usr/share/fonts/truetype')
    for name, pattern in {'Sans': 'LiberationSans-Regular', 'Sans-B': 'LiberationSans-Bold', 'Sans-I': 'LiberationSans-Italic', 'Serif': 'LiberationSerif-Regular',
                          'Serif-B': 'LiberationSerif-Bold', 'Serif-I': 'LiberationSerif-Italic', 'Cal': 'Carlito-Regular', 'Cal-B': 'Carlito-Bold', 'Deja': 'DejaVuSans'}.items():
        path = next(base.rglob(pattern + '.ttf')); FONTS[name] = str(path); pdfmetrics.registerFont(TTFont(name, str(path)))

random.seed(139)
WORDS = ('el servicio de transporte entrega cada informe con una revisión previa según la norma vigente y el equipo registra los cambios durante la mañana para que '
         'cualquier persona pueda consultar después la información completa sin depender de otra área aunque el plazo original haya terminado').split()
def prose(n, seed):
    r = random.Random(seed); out = []
    while len(out) < n:
        k = min(r.randint(8, 16), n - len(out)); s = [r.choice(WORDS) for _ in range(max(k, 3))]; s[0] = s[0].capitalize(); s[-1] += '.'; out += s
    return ' '.join(out)

def photo(w=480, h=320, seed=1, label=None):
    r = random.Random(seed); im = Image.new('RGB', (w, h)); px = im.load(); a, b, c = r.random() * 3, r.random() * 3, r.random() * 3
    for y in range(h):
        for x in range(w):
            px[x, y] = (int(128 + 90 * math.sin(x / 61 + a) + 20 * math.sin(y / 9)), int(128 + 90 * math.sin(y / 47 + b)), int(128 + 90 * math.sin((x + y) / 83 + c)))
    d = ImageDraw.Draw(im)
    for _ in range(5):
        x, y, s = r.randint(0, w), r.randint(0, h), r.randint(20, 90); d.ellipse([x - s, y - s, x + s, y + s], fill=tuple(r.randint(0, 255) for _ in range(3)))
    if label: d.text((20, 20), label, fill='white', font=ImageFont.truetype(FONTS['Sans-B'], h // 8))
    return im
def logo():
    im = Image.new('RGBA', (300, 300), (0, 0, 0, 0)); d = ImageDraw.Draw(im); d.ellipse([10, 10, 290, 290], fill=(20, 90, 170, 255)); d.ellipse([90, 90, 210, 210], fill=(0, 0, 0, 0)); return im
def reader(im, fmt='PNG'):
    b = io.BytesIO(); im.save(b, fmt, quality=88); b.seek(0); return ImageReader(b)

class Doc:
    def __init__(self, folder, name, size=A4):
        self.name, self.folder = name, folder; self.c = canvas.Canvas(str(folder / f'{name}.pdf'), pagesize=size, invariant=1); self.c.setTitle(''); self.size = size
        self.truth = dict(pages=[], hidden=[]); self.page()
    def page(self): self.p = dict(text=[], tables=[], images=0, headings=[], lists=[], links=[]); self.truth['pages'].append(self.p)
    def next(self, size=None):
        self.c.showPage(); self.size = size or self.size; self.c.setPageSize(self.size); self.page()
    @property
    def W(self): return self.size[0]
    @property
    def H(self): return self.size[1]
    def line(self, x, top, text, font='Sans', size=11, color=black, keep=True, align='left'):
        self.c.setFont(font, size); self.c.setFillColor(color); y = self.H - top - size
        {'left': self.c.drawString, 'right': self.c.drawRightString, 'center': self.c.drawCentredString}[align](x, y, text)
        if keep: self.p['text'].append(text)
    def heading(self, x, top, text, size, font='Sans-B', color=black, align='left'):
        self.line(x, top, text, font, size, color, align=align); self.p['headings'].append(text)
    def para(self, x, top, width, text, font='Sans', size=11, lead=None, align='left', keep=True, first=0, color=black):
        lead = lead or size * 1.25; lines = simpleSplit(text, font, size, width - first); self.c.setFillColor(color)
        for i, s in enumerate(lines):
            y = self.H - top - size - i * lead; o = self.c.beginText(x + (first if i == 0 else 0), y); o.setFont(font, size)
            if align == 'justify' and i < len(lines) - 1 and ' ' in s:
                room = width - (first if i == 0 else 0) - pdfmetrics.stringWidth(s, font, size)
                # Con fuentes TrueType reportlab no aplica Tw: se coloca palabra por palabra, como hacen muchos programas.
                xx = x + (first if i == 0 else 0); gap = room / s.count(' ') + pdfmetrics.stringWidth(' ', font, size); self.c.setFont(font, size)
                for w in s.split(' '): self.c.drawString(xx, y, w); xx += pdfmetrics.stringWidth(w, font, size) + gap
                continue
            if align == 'center': o.setTextOrigin(x + (width - pdfmetrics.stringWidth(s, font, size)) / 2, y)
            if align == 'right': o.setTextOrigin(x + width - pdfmetrics.stringWidth(s, font, size), y)
            o.textLine(s); self.c.drawText(o)
        if keep: self.p['text'].append(text)
        return top + len(lines) * lead
    def image(self, im, x, top, w, h, fmt='PNG', count=True, mask='auto'):
        self.c.drawImage(reader(im, fmt), x, self.H - top - h, w, h, mask=mask); self.p['images'] += count
    def table(self, x, top, widths, rows, height=20, size=10, borders=True, head=True, spans=(), align=None, font='Sans', fill='#DCE6F5'):
        c = self.c; xs = [x]; [xs.append(xs[-1] + w) for w in widths]; covered = {}
        for (r, k, rs, ks) in spans:
            for a in range(r, r + rs):
                for b in range(k, k + ks):
                    if (a, b) != (r, k): covered[a, b] = (r, k)
        for r, row in enumerate(rows):
            for k, value in enumerate(row):
                if (r, k) in covered: continue
                rs, ks = next(((s[2], s[3]) for s in spans if s[:2] == (r, k)), (1, 1)); x0, x1 = xs[k], xs[k + ks]; y1 = self.H - top - r * height; y0 = y1 - rs * height
                if head and r == 0 and borders: c.setFillColor(HexColor(fill)); c.rect(x0, y0, x1 - x0, y1 - y0, stroke=0, fill=1)
                if borders: c.setStrokeColor(black); c.setLineWidth(.7); c.rect(x0, y0, x1 - x0, y1 - y0, stroke=1, fill=0)
                if value is None: continue
                c.setFillColor(black); c.setFont(font + '-B' if head and r == 0 else font, size); y = (y0 + y1) / 2 - size * .35; a = (align or ['left'] * len(row))[k]
                if ks > 1: a = 'center'
                {'left': lambda: c.drawString(x0 + 4, y, value), 'right': lambda: c.drawRightString(x1 - 4, y, value), 'center': lambda: c.drawCentredString((x0 + x1) / 2, y, value)}[a]()
        self.p['tables'].append(dict(rows=[[v or '' for v in row] for row in rows], spans=[list(s) for s in spans], borders=borders)); return top + len(rows) * height
    def save(self): self.c.save(); (self.folder / f'{self.name}.json').write_text(json.dumps(self.truth, ensure_ascii=False, indent=1), encoding='utf-8')

def contrato(f):
    d = Doc(f, 'contrato'); titles = ['PRIMERO: Objeto', 'SEGUNDO: Plazo', 'TERCERO: Precio', 'CUARTO: Confidencialidad', 'QUINTO: Término', 'SEXTO: Domicilio']
    for n in range(3):
        if n: d.next()
        d.line(72, 34, 'Contrato de prestación de servicios · Empresa Ficticia SpA', 'Serif-I', 9, HexColor('#555555'), keep=False); d.line(d.W / 2, d.H - 50, f'Página {n + 1} de 3', 'Serif', 9, keep=False, align='center')
        d.p['header'] = 'Contrato de prestación de servicios · Empresa Ficticia SpA'; y = 80
        if n == 0:
            d.heading(d.W / 2, y, 'CONTRATO DE PRESTACIÓN DE SERVICIOS', 16, 'Serif-B', align='center'); y = d.para(72, y + 36, d.W - 144, 'En Santiago, a 3 de marzo de 2031, entre Empresa Ficticia SpA y Persona Inventada, se acuerda lo siguiente. ' + prose(40, 5), 'Serif', 11.5, 16, 'justify') + 12
        for k in range(2):
            d.heading(72, y, titles[n * 2 + k], 12.5, 'Serif-B'); y += 24
            y = d.para(72, y, d.W - 144, prose(85, n * 10 + k), 'Serif', 11.5, 16, 'justify') + 10
            for j, t in enumerate(['Entregar los informes en la fecha acordada.', 'Guardar reserva de los antecedentes recibidos.', 'Avisar por escrito cualquier cambio de plazo, con ' + prose(16, 77 + n + k)]):
                d.line(90, y, f'{"abc"[j]})', 'Serif', 11.5, keep=False); y = d.para(110, y, d.W - 182, t, 'Serif', 11.5, 16, keep=False); d.p['text'].append(f'{"abc"[j]}) {t}'); d.p['lists'].append(t)
            y += 12
    d.save()

def manual(f):
    d = Doc(f, 'manual-imagenes', letter); blue = HexColor('#1F4E9E')
    d.image(logo(), 72, 60, 60, 60); d.heading(150, 72, 'Manual de uso del equipo', 24, 'Cal-B', blue); d.line(150, 104, 'Edición de prueba', 'Cal', 13, HexColor('#777777'))
    y = 150; d.heading(72, y, '1. Antes de empezar', 17, 'Cal-B', blue); y = d.para(72, y + 28, 468, prose(60, 21), 'Cal', 11, 14.5) + 10
    for t in ['Revise que el equipo esté apagado.', 'Conecte el cable a la toma; ' + prose(20, 3), 'Espere la luz verde.']:
        d.line(80, y, '•', 'Cal', 11, keep=False); y = d.para(96, y, 440, t, 'Cal', 11, 14.5, keep=False) + 2; d.p['text'].append('• ' + t); d.p['lists'].append(t)
    y += 10; d.image(photo(600, 400, 2), 156, y, 300, 200, 'JPEG'); y = d.para(72, y + 206, 468, 'Figura 1. Vista general del equipo.', 'Cal', 9.5, align='center') + 14
    d.heading(72, y, '1.1 Partes', 13, 'Cal-B', blue); d.para(72, y + 20, 468, prose(45, 23), 'Cal', 11, 14.5)
    d.next(); y = 72; d.heading(72, y, '2. Puesta en marcha', 17, 'Cal-B', blue); y += 30
    for k, t in enumerate(['Abra la tapa superior.', 'Coloque la batería con el signo + hacia arriba.', 'Cierre la tapa y presione el botón durante tres segundos.', 'Compruebe el resultado.']):
        d.line(76, y, f'{k + 1}.', 'Cal', 11, keep=False); y = d.para(96, y, 440, t, 'Cal', 11, 14.5, keep=False) + 2; d.p['text'].append(f'{k + 1}. {t}'); d.p['lists'].append(t)
    y += 12; d.image(photo(400, 400, 5), 72, y, 170, 170, 'JPEG'); d.para(256, y, 284, prose(75, 31), 'Cal', 11, 14.5); y += 190
    c = d.c; c.saveState(); c.translate(200, d.H - y - 90); c.rotate(20); c.drawImage(reader(photo(300, 200, 9), 'JPEG'), 0, 0, 150, 100); c.restoreState(); d.p['images'] += 1; y += 170
    d.line(72, y, 'Más información en ', 'Cal', 11, keep=False); x = 72 + pdfmetrics.stringWidth('Más información en ', 'Cal', 11); d.line(x, y, 'https://ejemplo.invalid/manual', 'Cal', 11, HexColor('#0563C1'), keep=False)
    w = pdfmetrics.stringWidth('https://ejemplo.invalid/manual', 'Cal', 11); c.setStrokeColor(HexColor('#0563C1')); c.setLineWidth(.6); c.line(x, d.H - y - 12.8, x + w, d.H - y - 12.8); c.linkURL('https://ejemplo.invalid/manual', (x, d.H - y - 14, x + w, d.H - y), relative=0)
    d.p['text'].append('Más información en https://ejemplo.invalid/manual'); d.p['links'].append('https://ejemplo.invalid/manual'); y += 30
    # Un diagrama dibujado con líneas, con rótulos.
    c.setStrokeColor(blue); c.setFillColor(HexColor('#E8F0FB')); c.setLineWidth(1.2)
    for k, t in enumerate(['Entrada', 'Proceso', 'Salida']):
        bx = 90 + k * 150; c.setFillColor(HexColor('#E8F0FB')); c.roundRect(bx, d.H - y - 50, 100, 50, 8, stroke=1, fill=1); c.setFillColor(black); c.setFont('Cal', 11); c.drawCentredString(bx + 50, d.H - y - 29, t)
        if k: p = c.beginPath(); p.moveTo(bx - 50, d.H - y - 25); p.lineTo(bx - 4, d.H - y - 25); p.moveTo(bx - 12, d.H - y - 20); p.lineTo(bx - 4, d.H - y - 25); p.lineTo(bx - 12, d.H - y - 30); c.drawPath(p)
    d.p['images'] += 1; d.p['figure_text'] = ['Entrada', 'Proceso', 'Salida']; d.save()

def columnas(f):
    d = Doc(f, 'dos-columnas'); d.heading(56, 50, 'Boletín del barrio imaginario', 26, 'Serif-B'); d.line(56, 84, 'Número 12 · Otoño', 'Serif-I', 11); w = (d.W - 112 - 24) / 2
    y1 = d.para(56, 116, w, prose(130, 41), 'Serif', 10.5, 13.5, 'justify', first=12) + 6; y1 = d.para(56, y1, w, prose(110, 42), 'Serif', 10.5, 13.5, 'justify', first=12)
    d.image(photo(500, 300, 12), 56, y1 + 10, w, w * .6, 'JPEG'); x2 = 56 + w + 24
    d.heading(x2, 116, 'La plaza nueva', 14, 'Serif-B'); y = d.para(x2, 138, w, prose(150, 43), 'Serif', 10.5, 13.5, 'justify', first=12) + 6; y = d.para(x2, y, w, prose(140, 44), 'Serif', 10.5, 13.5, 'justify', first=12)
    d.para(56, 756, d.W - 112, 'Este párrafo cruza las dos columnas al final de la página. ' + prose(30, 45), 'Serif', 10.5, 13.5); d.save()

def tablas(f):
    d = Doc(f, 'tablas'); d.heading(56, 50, 'Ventas por región', 18); y = d.para(56, 80, d.W - 112, prose(35, 51)) + 12
    y = d.table(56, y, [120, 90, 90, 90, 90], [['Región', 'Enero', 'Febrero', 'Marzo', 'Total'], ['Norte', '1.250.000', '980.500', '1.100.000', '3.330.500'], ['Centro', '2.400.000', '2.150.000', '2.600.000', '7.150.000'], ['Sur', '640.300', '702.100', '655.000', '1.997.400']], align=['left'] + ['right'] * 4) + 24
    d.line(56, y, 'La siguiente tabla une celdas:', keep=True); y += 24
    y = d.table(56, y, [100, 80, 80, 80, 80], [['Producto', 'Primer semestre', None, 'Segundo semestre', None], [None, 'Unidades', 'Valor', 'Unidades', 'Valor'], ['Mesa', '12', '$ 480.000', '15', '$ 600.000'], ['Silla', '40', '$ 520.000', '38', '$ 494.000']], spans=[(0, 0, 2, 1), (0, 1, 1, 2), (0, 3, 1, 2)], align=['left'] + ['right'] * 4) + 24
    d.line(56, y, 'Y esta no tiene bordes:', keep=True); y += 24
    y = d.table(56, y, [140, 90, 90, 90], [['Fecha', 'Código', 'Cantidad', 'Avance'], ['25/12/2030', '001234', '-35.900', '12,5 %'], ['26/12/2030', '001235', '1.200', '100 %'], ['27/12/2030', '000077', '48,75', '7,25 %']], borders=False, align=['left', 'left', 'right', 'right']) + 20
    d.para(56, y, d.W - 112, prose(50, 52)); d.save()

def factura(f):
    d = Doc(f, 'factura', letter); d.image(logo(), 56, 40, 48, 48); d.heading(116, 46, 'Comercial Inventada Ltda.', 16); d.line(116, 68, 'Calle Falsa 123, Ciudad Ejemplo', size=9)
    d.c.setStrokeColor(HexColor('#C02020')); d.c.setLineWidth(1.5); d.c.rect(390, d.H - 96, 166, 56); d.line(473, 48, 'FACTURA N.º 000451', 'Sans-B', 12, HexColor('#C02020'), align='center'); d.line(473, 68, 'RUT 12.345.678-9', size=10, color=HexColor('#C02020'), align='center')
    d.line(56, 120, 'Cliente: Persona de Prueba'); d.line(56, 136, 'Fecha: 14/02/2031')
    y = d.table(56, 170, [60, 230, 60, 75, 75], [['Código', 'Descripción', 'Cant.', 'Precio', 'Total'], ['A-001', 'Resma de papel tamaño carta', '10', '3.990', '39.900'], ['A-117', 'Tinta negra', '2', '12.500', '25.000'], ['B-020', 'Servicio de instalación', '1', '45.000', '45.000']], height=22, align=['left', 'left', 'right', 'right', 'right'])
    y = d.table(406, y + 10, [75, 75], [['Neto', '$ 109.900'], ['IVA 19 %', '$ 20.881'], ['Total', '$ 130.781']], height=20, borders=False, head=False, align=['left', 'right'])
    d.para(56, y + 30, 500, 'Gracias por su preferencia. ' + prose(25, 61), size=9); d.save()

def cartola(f):
    d = Doc(f, 'estado-de-cuenta'); r = random.Random(9); balance = 1_500_000
    for n in range(3):
        if n: d.next()
        d.line(50, 30, 'Banco Imaginario · Estado de cuenta ficticio', 'Sans-I', 9, keep=False); d.line(d.W - 50, d.H - 40, f'{n + 1} / 3', size=9, keep=False, align='right'); d.p['header'] = 'Banco Imaginario · Estado de cuenta ficticio'
        rows = [['Fecha', 'Detalle', 'Cargo', 'Abono', 'Saldo']]
        for k in range(28):
            v = r.randint(1, 400) * 1000 + r.randint(0, 999); plus = r.random() < .3; balance += v if plus else -v; fmt = lambda x: f'{x:,}'.replace(',', '.')
            rows.append([f'{k % 28 + 1:02}/0{n + 1}/2031', r.choice(['Compra en tienda ficticia', 'Transferencia a tercero', 'Pago de servicio básico', 'Depósito']), '' if plus else fmt(v), fmt(v) if plus else '', fmt(balance)])
        d.table(50, 60, [75, 200, 75, 75, 75], rows, height=22, size=9.5, borders=False, align=['left', 'left', 'right', 'right', 'right'])
    d.save()

def mixto(f):
    d = Doc(f, 'paginas-mixtas'); d.c.drawImage(reader(photo(620, 877, 71, 'PORTADA'), 'JPEG'), 0, 0, d.W, d.H); d.p['images'] = 1; d.p['picture_only'] = True
    d.next(); d.heading(72, 72, 'Página vertical', 18); d.para(72, 104, d.W - 144, prose(120, 72))
    d.next(landscape(A4)); d.heading(72, 72, 'Página horizontal', 18); y = d.para(72, 104, d.W - 144, prose(90, 73)); d.image(photo(600, 300, 74), 72, y + 16, 400, 200, 'JPEG')
    d.next(A5); d.heading(40, 40, 'Página pequeña', 16); d.para(40, 70, d.W - 80, prose(70, 75), size=10)
    d.next(A4); d.p['blank'] = True
    d.next(A4); d.c.setFillColor(HexColor('#0B2447')); d.c.rect(0, 0, d.W, d.H, stroke=0, fill=1); d.c.drawImage(reader(photo(600, 300, 76), 'JPEG'), 0, d.H - 420, d.W, 300); d.p['images'] = 1
    d.heading(72, 480, 'Capítulo dos', 30, color=white); d.para(72, 530, 400, 'Texto claro sobre un fondo oscuro. ' + prose(30, 77), color=white, size=12)
    d.next(); d.heading(72, 72, 'Cierre', 18); d.para(72, 104, d.W - 144, prose(60, 78)); d.save()

def escaneado(f):
    def scan(texts, seed):
        im = Image.new('L', (1240, 1754), 250); dr = ImageDraw.Draw(im); ft = ImageFont.truetype(FONTS['Serif'], 34); y = 150; boxes = []
        for t in texts:
            for s in simpleSplit(t, 'Serif', 34, 980): dr.text((130, y), s, fill=30, font=ft); boxes.append((s, 130, y)); y += 46
            y += 30
        return im.convert('RGB'), boxes
    d = Doc(f, 'escaneado')
    for n in range(2):
        if n: d.next()
        texts = [prose(70, 80 + n), prose(50, 90 + n)]; im, _ = scan(texts, n); d.c.drawImage(reader(im, 'JPEG'), 0, 0, d.W, d.H); d.p['images'] = 1; d.p['picture_only'] = True; d.p['scanned'] = texts
    d.save(); d = Doc(f, 'escaneado-con-ocr'); texts = [prose(70, 80), prose(50, 90)]; im, boxes = scan(texts, 0); d.c.drawImage(reader(im, 'JPEG'), 0, 0, d.W, d.H); k = d.W / 1240
    for s, x, y in boxes: o = d.c.beginText(x * k, d.H - (y + 30) * k); o.setFont('Serif', 34 * k); o.setTextRenderMode(3); o.textLine(s); d.c.drawText(o)
    d.p['text'] = texts; d.p['ocr'] = True; d.save()

def ocultos(f):
    d = Doc(f, 'ocultos'); d.heading(72, 60, 'Lo que no se ve no debe pasar', 18); y = d.para(72, 92, d.W - 144, prose(40, 101)) + 10
    d.line(72, y, 'Cuenta: SECRETOTAPADO 998877', keep=False); d.c.setFillColor(black); d.c.rect(110, d.H - y - 14, 200, 16, stroke=0, fill=1); d.p['text'].append('Cuenta:'); y += 30
    d.line(-400, y, 'SECRETOFUERA de la página', keep=False)
    # Una foto recortada: la parte roja queda fuera del recorte.
    im = photo(400, 300, 102); ImageDraw.Draw(im).rectangle([200, 0, 400, 300], fill=(255, 0, 0)); c = d.c; c.saveState(); p = c.beginPath(); p.rect(72, d.H - y - 180, 119, 180); c.clipPath(p, stroke=0, fill=0); c.drawImage(reader(im), 72, d.H - y - 180, 240, 180); c.restoreState(); d.p['images'] += 1
    # Otra tapada en parte por un rectángulo blanco.
    im = photo(400, 300, 103); ImageDraw.Draw(im).rectangle([200, 0, 400, 300], fill=(255, 0, 0)); c.drawImage(reader(im), 330, d.H - y - 150, 200, 150); c.setFillColor(white); c.rect(429, d.H - y - 151, 103, 153, stroke=0, fill=1); d.p['images'] += 1; y += 200
    # Una foto que no se ve, y texto dentro de un recorte vacío.
    c.saveState(); p = c.beginPath(); p.rect(72, d.H - y - 20, 1, 1); c.clipPath(p, stroke=0, fill=0); c.setFont('Sans', 11); c.drawString(200, d.H - y - 12, 'SECRETORECORTADO'); c.restoreState(); d.para(72, y, d.W - 144, prose(40, 104))
    d.truth['hidden'] = ['SECRETOTAPADO', '998877', 'SECRETOFUERA', 'SECRETORECORTADO']; d.save()

def estilos(f):
    d = Doc(f, 'estilos'); d.heading(72, 60, 'Estilos y caracteres', 20, 'Sans-B', HexColor('#7A1FA2')); y = 100; c = d.c
    x = 72
    for t, font, col in [('Texto normal, ', 'Sans', black), ('negrita, ', 'Sans-B', black), ('cursiva ', 'Sans-I', black), ('y rojo.', 'Sans', HexColor('#D42020'))]: d.line(x, y, t, font, 12, col, keep=False); x += pdfmetrics.stringWidth(t, font, 12)
    d.p['text'].append('Texto normal, negrita, cursiva y rojo.'); y += 28
    d.line(72, y, 'Subrayado completo', size=12); w = pdfmetrics.stringWidth('Subrayado completo', 'Sans', 12); c.setStrokeColor(black); c.setLineWidth(.8); c.line(72, d.H - y - 13.8, 72 + w, d.H - y - 13.8); y += 28
    c.setFillColor(HexColor('#FFF29A')); c.rect(70, d.H - y - 15, 160, 18, stroke=0, fill=1); d.line(72, y, 'Con fondo amarillo', size=12); y += 28
    d.line(72, y, 'Símbolos: ñ Ñ á é í ó ú ü ¿? ¡! « » – — … € £ ° ½ ± × ÷', size=12); y += 20; d.line(72, y, 'Matemáticas: α + β ≤ γ, ∑ x² ≠ ∞, √2 ≈ 1,414 → Ω', 'Deja', 12); y += 28
    d.para(72, y, d.W - 144, 'Centrado: ' + prose(14, 111), align='center'); y += 40; d.para(72, y, d.W - 144, 'A la derecha: ' + prose(24, 112), align='right'); y += 48
    d.para(110, y, d.W - 220, 'Con sangría a los dos lados. ' + prose(40, 113), align='justify'); y += 80; d.para(72, y, d.W - 144, 'Interlineado amplio. ' + prose(40, 114), lead=22)
    c.saveState(); c.translate(40, 200); c.rotate(90); c.setFont('Sans', 9); c.setFillColor(HexColor('#888888')); c.drawString(0, 0, 'TEXTO VERTICAL AL MARGEN'); c.restoreState(); d.p['vertical'] = 'TEXTO VERTICAL AL MARGEN'; d.save()

def largo(f):
    """Parecido al documento de estudio de referencia: 46 páginas, seis solo con imagen, texto y unas cien fotos."""
    d = Doc(f, 'estudio-46', letter); pictures = {1, 5, 12, 17, 26, 45}; col = HexColor('#A03010')
    for n in range(1, 47):
        if n > 1: d.next()
        if n in pictures: d.c.drawImage(reader(photo(850, 1100, 200 + n, f'LAMINA {n}'), 'JPEG'), 0, 0, d.W, d.H); d.p.update(images=1, picture_only=True); continue
        d.line(60, 28, 'Material de estudio ficticio', 'Sans-I', 9, keep=False); d.line(d.W - 60, d.H - 40, str(n), size=9, keep=False, align='right'); d.p['header'] = 'Material de estudio ficticio'
        d.heading(60, 60, f'Tema {n}: ' + prose(4, 300 + n).rstrip('.'), 18, 'Cal-B', col); y = d.para(60, 92, d.W - 120, prose(70, 400 + n), 'Cal', 11.5, 15) + 8
        for t in range(3):
            s = prose(12, 500 + n * 5 + t); d.line(68, y, '•', 'Cal', 11.5, keep=False); y = d.para(84, y, d.W - 150, s, 'Cal', 11.5, 15, keep=False) + 3; d.p['text'].append('• ' + s); d.p['lists'].append(s)
        y += 8
        if n % 3 == 0: d.image(photo(400, 260, 600 + n), 60, y, 230, 150, 'JPEG'); d.image(photo(400, 260, 700 + n), d.W - 290, y, 230, 150, 'JPEG'); y += 164
        elif n % 3 == 1: d.image(photo(300, 300, 800 + n), d.W - 220, y, 160, 160, 'JPEG'); d.para(60, y, d.W - 300, prose(60, 900 + n), 'Cal', 11.5, 15); y += 172; d.image(logo(), 60, y, 50, 50); y += 60
        else: d.image(photo(600, 220, 1000 + n), 100, y, d.W - 200, 150, 'JPEG'); y += 164; d.image(photo(200, 200, 1100 + n), 60, y, 90, 90, 'JPEG'); d.image(photo(200, 200, 1200 + n), 170, y, 90, 90, 'JPEG'); y += 100
        d.para(60, y, d.W - 120, prose(50, 1300 + n), 'Cal', 11.5, 15)
    d.save()

if __name__ == '__main__':
    folder = Path(sys.argv[1]); folder.mkdir(parents=True, exist_ok=True); fonts()
    for make in [contrato, manual, columnas, tablas, factura, cartola, mixto, escaneado, ocultos, estilos, largo]: make(folder)
    print(len(list(folder.glob('*.pdf'))), 'documentos en', folder)
