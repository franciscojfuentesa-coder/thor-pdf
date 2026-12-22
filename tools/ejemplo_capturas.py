"""Genera docs/store/ejemplo-capturas.pdf y, en inglés, sample-screenshots.pdf: documento ficticio, sin datos personales ni marcas de terceros,
para las capturas de pantalla de la ficha de la Microsoft Store.

Uso: python3 tools/ejemplo_capturas.py
"""
import re
from pathlib import Path

from reportlab.lib import colors
from reportlab.lib.pagesizes import A4
from reportlab.lib.units import cm
from reportlab.pdfgen import canvas

DIR = Path(__file__).resolve().parent.parent / "docs" / "store"
W, H = A4
AZUL = colors.HexColor("#1F4E79")
GRIS = colors.HexColor("#5A5A5A")
CLARO = colors.HexColor("#EAF1F8")


EN = {
    "Cooperativa Huerto Andino (ejemplo ficticio)": "Andean Garden Cooperative (fictional example)",
    "Informe anual 2026": "Annual report 2026",
    "Cooperativa Huerto Andino": "Andean Garden Cooperative",
    "Producción, ventas y proyectos de la temporada": "Production, sales and projects of the season",
    "Documento ficticio de demostración. Nombres y cifras inventados.": "Fictional demo document. Names and figures are made up.",
    "1. Resumen de la temporada": "1. Season summary",
    "La temporada 2026 cerró con una cosecha un 12 % mayor que la del año anterior, gracias al nuevo sistema de "
    "riego por goteo instalado en los invernaderos del sector norte y a un invierno con lluvias regulares.":
        "The 2026 season closed with a harvest 12% larger than the previous year, thanks to the new drip irrigation "
        "system installed in the northern greenhouses and a winter with steady rainfall.",
    "Las ventas a almacenes de barrio crecieron de forma sostenida y la feria de los sábados se consolidó como el "
    "principal punto de encuentro con los vecinos. El huerto escolar recibió a 340 estudiantes en visitas guiadas.":
        "Sales to neighborhood stores grew steadily, and the Saturday market became the main meeting point with the "
        "community. The school garden welcomed 340 students on guided visits.",
    "Para 2027 la cooperativa propone ampliar la compostera comunitaria, sumar dos variedades de tomate de "
    "temporada larga y ofrecer talleres abiertos de conservación de semillas.":
        "For 2027 the cooperative plans to expand the community compost site, add two long-season tomato varieties "
        "and offer open workshops on seed saving.",
    "Producción por cultivo (kg)": "Production by crop (kg)",
    "Tomate": "Tomato", "Lechuga": "Lettuce", "Zapallo": "Squash", "Acelga": "Chard", "Poroto verde": "Green beans",
    "2. Ventas por trimestre": "2. Sales by quarter",
    "Montos en pesos chilenos, sin impuestos. Las cifras son de ejemplo.": "Amounts in Chilean pesos, before tax. Sample figures.",
    "Trimestre": "Quarter", "Feria": "Market", "Almacenes": "Stores", "Canastas": "Baskets",
    "Enero–marzo": "January–March", "Abril–junio": "April–June", "Julio–septiembre": "July–September",
    "Octubre–diciembre": "October–December",
    "3. Proyectos para 2027": "3. Projects for 2027",
    "•  Ampliar la compostera comunitaria a 12 metros cúbicos y sumar un punto de reciclaje de envases.":
        "•  Expand the community compost site to 12 cubic meters and add a container recycling point.",
    "•  Probar dos variedades de tomate de temporada larga en el invernadero del sector sur.":
        "•  Try two long-season tomato varieties in the southern greenhouse.",
    "•  Talleres abiertos de conservación de semillas, un sábado al mes.": "•  Open seed-saving workshops, one Saturday a month.",
    "•  Nueva ruta de reparto en bicicleta de carga para las canastas semanales.":
        "•  New cargo-bike delivery route for the weekly baskets.",
    "4. Inscripción a talleres": "4. Workshop registration",
    "Complete el formulario y entréguelo en la feria de los sábados. Este formulario es de ejemplo.":
        "Fill in the form and hand it in at the Saturday market. This is a sample form.",
    "Nombre": "Name", "Correo": "Email", "Taller de interés": "Workshop of interest", "Horario preferido": "Preferred time",
    "Mañana": "Morning", "Tarde": "Afternoon", "Quiero recibir avisos de nuevos talleres": "Notify me about new workshops",
    "nombre": "name", "correo": "email", "taller": "workshop", "horario": "time", "avisos": "news",
    "Informe anual 2026 (ejemplo)": "Annual report 2026 (sample)",
    "THOR PDF (documento de demostración)": "THOR PDF (demo document)",
    "Documento ficticio para capturas de pantalla": "Fictional document for screenshots",
}
english = False


def t(text):
    """El texto en el idioma del documento que se está generando. Un texto sin traducir detiene la generación."""
    if not english or text in ("Total",) or text in EN.values():
        return text
    if re.fullmatch(r"[\d.]+", text):
        return text.replace(".", ",")
    if m := re.fullmatch(r"Página (\d) · .*", text):
        return f"Page {m[1]} · Demo document generated for THOR PDF"
    return EN[text]


class Lienzo(canvas.Canvas):
    def drawString(self, x, y, text, *a, **k):
        super().drawString(x, y, text if getattr(self, "listo", False) else t(text), *a, **k)

    def drawRightString(self, x, y, text, *a, **k):
        super().drawRightString(x, y, t(text), *a, **k)

    def drawCentredString(self, x, y, text, *a, **k):
        super().drawCentredString(x, y, t(text), *a, **k)


def wrap(c, text, x, y, width, font="Helvetica", size=10.5, leading=15):
    words, line = t(text).replace("•  ", "•\u00a0 ").split(" "), ""
    c.listo = True  # las líneas ya van traducidas
    c.setFont(font, size)
    for w in words:
        test = (line + " " + w).strip()
        if c.stringWidth(test, font, size) > width:
            c.drawString(x, y, line)
            y -= leading
            line = w
        else:
            line = test
    if line:
        c.drawString(x, y, line)
        y -= leading
    c.listo = False
    return y - 6


def header(c, n):
    c.setFillColor(AZUL)
    c.rect(0, H - 1.6 * cm, W, 1.6 * cm, fill=1, stroke=0)
    c.setFillColor(colors.white)
    c.setFont("Helvetica-Bold", 11)
    c.drawString(2 * cm, H - 1.05 * cm, "Cooperativa Huerto Andino (ejemplo ficticio)")
    c.setFont("Helvetica", 9)
    c.drawRightString(W - 2 * cm, H - 1.05 * cm, "Informe anual 2026")
    c.setFillColor(GRIS)
    c.setFont("Helvetica", 8.5)
    c.drawCentredString(W / 2, 1.2 * cm, f"Página {n} · Documento de demostración generado para THOR PDF")
    c.setFillColor(colors.black)


def portada(c):
    c.setFillColor(AZUL)
    c.rect(0, 0, W, H, fill=1, stroke=0)
    c.setFillColor(colors.white)
    c.setFont("Helvetica-Bold", 34)
    c.drawString(2.5 * cm, H - 9 * cm, "Informe anual 2026")
    c.setFont("Helvetica", 16)
    c.drawString(2.5 * cm, H - 10.3 * cm, "Cooperativa Huerto Andino")
    c.setStrokeColor(colors.white)
    c.setLineWidth(2)
    c.line(2.5 * cm, H - 11 * cm, 10 * cm, H - 11 * cm)
    c.setFont("Helvetica", 11)
    c.drawString(2.5 * cm, H - 12.2 * cm, "Producción, ventas y proyectos de la temporada")
    c.setFont("Helvetica-Oblique", 9)
    c.drawString(2.5 * cm, 2.5 * cm, "Documento ficticio de demostración. Nombres y cifras inventados.")


def resumen(c):
    header(c, 2)
    y = H - 3.2 * cm
    c.setFont("Helvetica-Bold", 18)
    c.setFillColor(AZUL)
    c.drawString(2 * cm, y, "1. Resumen de la temporada")
    c.setFillColor(colors.black)
    y -= 1 * cm
    texto = [
        "La temporada 2026 cerró con una cosecha un 12 % mayor que la del año anterior, gracias al nuevo sistema de "
        "riego por goteo instalado en los invernaderos del sector norte y a un invierno con lluvias regulares.",
        "Las ventas a almacenes de barrio crecieron de forma sostenida y la feria de los sábados se consolidó como el "
        "principal punto de encuentro con los vecinos. El huerto escolar recibió a 340 estudiantes en visitas guiadas.",
        "Para 2027 la cooperativa propone ampliar la compostera comunitaria, sumar dos variedades de tomate de "
        "temporada larga y ofrecer talleres abiertos de conservación de semillas.",
    ]
    for p in texto:
        y = wrap(c, p, 2 * cm, y, W - 4 * cm)
    y -= 0.4 * cm
    c.setFont("Helvetica-Bold", 13)
    c.setFillColor(AZUL)
    c.drawString(2 * cm, y, "Producción por cultivo (kg)")
    c.setFillColor(colors.black)
    y -= 0.8 * cm
    datos = [("Tomate", 4200), ("Lechuga", 2650), ("Zapallo", 3100), ("Acelga", 1500), ("Poroto verde", 1900)]
    maximo = max(v for _, v in datos)
    for nombre, valor in datos:
        c.setFont("Helvetica", 10)
        c.drawString(2 * cm, y, nombre)
        largo = (W - 9 * cm) * valor / maximo
        c.setFillColor(AZUL)
        c.rect(5 * cm, y - 2, largo, 11, fill=1, stroke=0)
        c.setFillColor(colors.black)
        c.drawString(5 * cm + largo + 6, y, f"{valor:,}".replace(",", "."))
        y -= 0.75 * cm


def tabla(c):
    header(c, 3)
    y = H - 3.2 * cm
    c.setFont("Helvetica-Bold", 18)
    c.setFillColor(AZUL)
    c.drawString(2 * cm, y, "2. Ventas por trimestre")
    c.setFillColor(colors.black)
    y -= 0.9 * cm
    y = wrap(c, "Montos en pesos chilenos, sin impuestos. Las cifras son de ejemplo.", 2 * cm, y, W - 4 * cm)
    filas = [("Trimestre", "Feria", "Almacenes", "Canastas", "Total"),
             ("Enero–marzo", "1.240.000", "860.000", "410.000", "2.510.000"),
             ("Abril–junio", "980.000", "720.000", "390.000", "2.090.000"),
             ("Julio–septiembre", "1.110.000", "905.000", "455.000", "2.470.000"),
             ("Octubre–diciembre", "1.530.000", "1.040.000", "520.000", "3.090.000"),
             ("Total", "4.860.000", "3.525.000", "1.775.000", "10.160.000")]
    cols = [2 * cm, 6.6 * cm, 9.6 * cm, 12.6 * cm, 15.6 * cm]
    alto = 0.8 * cm
    for i, fila in enumerate(filas):
        if i == 0 or i == len(filas) - 1:
            c.setFillColor(AZUL if i == 0 else CLARO)
            c.rect(2 * cm, y - 0.25 * cm, W - 4 * cm, alto, fill=1, stroke=0)
        c.setFillColor(colors.white if i == 0 else colors.black)
        c.setFont("Helvetica-Bold" if i in (0, len(filas) - 1) else "Helvetica", 10)
        for j, valor in enumerate(fila):
            if j == 0:
                c.drawString(cols[j] + 0.2 * cm, y, valor)
            else:
                c.drawRightString(cols[j] + 2.7 * cm, y, valor)
        y -= alto
    c.setFillColor(colors.black)
    y -= 0.8 * cm
    c.setFont("Helvetica-Bold", 13)
    c.setFillColor(AZUL)
    c.drawString(2 * cm, y, "3. Proyectos para 2027")
    c.setFillColor(colors.black)
    y -= 0.8 * cm
    for p in ["Ampliar la compostera comunitaria a 12 metros cúbicos y sumar un punto de reciclaje de envases.",
              "Probar dos variedades de tomate de temporada larga en el invernadero del sector sur.",
              "Talleres abiertos de conservación de semillas, un sábado al mes.",
              "Nueva ruta de reparto en bicicleta de carga para las canastas semanales."]:
        y = wrap(c, "•  " + p, 2.2 * cm, y, W - 4.4 * cm)


def formulario(c):
    header(c, 4)
    y = H - 3.2 * cm
    c.setFont("Helvetica-Bold", 18)
    c.setFillColor(AZUL)
    c.drawString(2 * cm, y, "4. Inscripción a talleres")
    c.setFillColor(colors.black)
    y -= 0.9 * cm
    y = wrap(c, "Complete el formulario y entréguelo en la feria de los sábados. Este formulario es de ejemplo.",
             2 * cm, y, W - 4 * cm)
    form = c.acroForm
    for etiqueta, nombre in [("Nombre", "nombre"), ("Correo", "correo"), ("Taller de interés", "taller")]:
        c.setFont("Helvetica", 10.5)
        c.drawString(2 * cm, y, etiqueta)
        form.textfield(name=t(nombre), x=6 * cm, y=y - 0.2 * cm, width=W - 8 * cm, height=0.75 * cm,
                       borderColor=GRIS, fillColor=colors.white, textColor=colors.black, forceBorder=True)
        y -= 1.3 * cm
    c.drawString(2 * cm, y, "Horario preferido")
    for i, op in enumerate(["Mañana", "Tarde"]):
        form.radio(name=t("horario"), value=t(op), x=6 * cm + i * 3.5 * cm, y=y - 0.1 * cm, size=12,
                   borderColor=GRIS, fillColor=colors.white, selected=(i == 0))
        c.drawString(6.7 * cm + i * 3.5 * cm, y, op)
    y -= 1.2 * cm
    form.checkbox(name=t("avisos"), x=2 * cm, y=y - 0.1 * cm, size=12, borderColor=GRIS, fillColor=colors.white)
    c.drawString(2.7 * cm, y, "Quiero recibir avisos de nuevos talleres")


def generar(nombre, en):
    global english
    english = en
    out = DIR / nombre
    c = Lienzo(str(out), pagesize=A4, invariant=1)
    c.setTitle(t("Informe anual 2026 (ejemplo)"))
    c.setAuthor(t("THOR PDF (documento de demostración)"))
    c.setSubject(t("Documento ficticio para capturas de pantalla"))
    for page in (portada, resumen, tabla, formulario):
        page(c)
        c.showPage()
    c.save()
    print(out)


def main():
    DIR.mkdir(parents=True, exist_ok=True)
    generar("ejemplo-capturas.pdf", False)
    generar("sample-screenshots.pdf", True)


if __name__ == "__main__":
    main()
