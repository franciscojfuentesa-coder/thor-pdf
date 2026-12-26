"""Mide las conversiones a texto plano y a PowerPoint contra lo que el PDF de verdad dice y muestra.

Uso: python3 evaluar_otros.py CARPETA_PDF... --texto CARPETA_TXT --laminas CARPETA_PPTX

Texto: palabras correctas, palabras de más, orden de lectura y texto oculto que no debía salir; al lado, lo que da pdftotext con el mismo
archivo. Láminas: una por página, proporción de la primera página, parecido de cada una (LibreOffice la dibuja) con su página y notas.
Requiere poppler, LibreOffice, python-pptx, Pillow y numpy.
"""
import argparse, collections, concurrent.futures, difflib, glob, json, os, re, subprocess, tempfile
import numpy as np
from PIL import Image


def words(text):
    return re.findall(r"\w+", text)


def truth_of(path):
    """Los párrafos, en orden, y aparte lo demás que la página muestra (tablas, encabezados, rótulos), del que el corpus no anota el lugar."""
    data = json.load(open(path, encoding="utf-8"))
    pages = data["pages"]
    prose = " ".join(t for p in pages for t in p.get("text", []))
    rest = " ".join([v for p in pages for t in p.get("tables", []) for r in t["rows"] for v in r if v] + [p.get("header", "") for p in pages]
                    + [t for p in pages for t in p.get("figure_text", [])])
    return prose, rest, data.get("hidden", [])


def measure(prose, rest, found):
    a, more, b = words(prose), collections.Counter(words(rest)), words(found)
    want = collections.Counter(a) + more
    total = sum(want.values())
    if not total:
        return None
    got = collections.Counter(b)
    order = sum(m.size for m in difflib.SequenceMatcher(None, a, b, autojunk=False).get_matching_blocks())
    return sum((want & got).values()) / total, sum((got - want).values()) / total, order / len(a) if a else 1


def text_row(pdf, folder):
    name = os.path.basename(pdf)[:-4]
    prose, rest, hidden = truth_of(pdf[:-4] + ".json")
    ours = open(os.path.join(folder, name + ".txt"), encoding="utf-8-sig").read()
    plain = re.sub(r"===== Página \d+ =====", "", ours)
    other = subprocess.run(["pdftotext", pdf, "-"], capture_output=True, text=True).stdout
    leaked = sum(1 for h in hidden if h in ours)
    return name, measure(prose, rest, plain), measure(prose, rest, other), f"{leaked} de {len(hidden)}", ours.count("===== Página")


def slides_row(pdf, folder):
    from pptx import Presentation
    name = os.path.basename(pdf)[:-4]
    path = os.path.join(folder, name + ".pptx")
    deck = Presentation(path)
    info = subprocess.run(["pdfinfo", "-l", "1", pdf], capture_output=True, text=True).stdout
    pages = int(re.search(r"Pages:\s+(\d+)", info)[1])
    with tempfile.TemporaryDirectory() as tmp:
        subprocess.run(["soffice", f"-env:UserInstallation=file://{tmp}/perfil", "--headless", "--convert-to", "pdf", "--outdir", tmp, path], capture_output=True)
        last = min(pages, 8)
        for source, stem in ((pdf, "a"), (os.path.join(tmp, name + ".pdf"), "b")):
            subprocess.run(["pdftoppm", "-r", "50", "-l", str(last), "-png", source, os.path.join(tmp, stem)], check=True)
        likeness = []
        for x, y in zip(sorted(glob.glob(tmp + "/a-*.png")), sorted(glob.glob(tmp + "/b-*.png"))):
            a, b = Image.open(x).convert("L"), Image.open(y).convert("L")
            # La página se pone en la lámina como debe quedar: entera y centrada.
            scale = min(b.width / a.width, b.height / a.height)
            fit = a.resize((max(1, round(a.width * scale)), max(1, round(a.height * scale))), Image.LANCZOS)
            whole = Image.new("L", b.size, 255)
            whole.paste(fit, ((b.width - fit.width) // 2, (b.height - fit.height) // 2))
            d = np.abs(np.asarray(whole, float) - np.asarray(b, float)).mean() / 255
            likeness.append(1 - d)
    notes = " ".join(s.notes_slide.notes_text_frame.text for s in deck.slides if s.has_notes_slide and s.notes_slide.notes_text_frame)
    prose, rest, hidden = truth_of(pdf[:-4] + ".json")
    found = measure(prose, rest, notes)
    leaked = sum(1 for h in hidden if h in notes)
    return name, pages, len(deck.slides), sum(likeness) / len(likeness), found, f"{leaked} de {len(hidden)}", os.path.getsize(path) // 1024


def main():
    p = argparse.ArgumentParser()
    p.add_argument("pdf", nargs="+")
    p.add_argument("--texto")
    p.add_argument("--laminas")
    a = p.parse_args()
    pdfs = [f for d in a.pdf for f in sorted(glob.glob(d + "/*.pdf"))]
    show = lambda m: "sin texto" if m is None else f"{m[0]:6.1%} de más {m[1]:5.1%} orden {m[2]:6.1%}"
    with concurrent.futures.ThreadPoolExecutor(6) as pool:
        if a.texto:
            for n, ours, other, leaked, pages in pool.map(lambda f: text_row(f, a.texto), pdfs):
                print(f"{n:20} THOR {show(ours):45} pdftotext {show(other):45} ocultos {leaked}")
        if a.laminas:
            for n, pages, slides, like, notes, leaked, size in pool.map(lambda f: slides_row(f, a.laminas), pdfs):
                print(f"{n:20} láminas {slides}/{pages} parecido {like:6.1%} notas {show(notes):45} ocultos {leaked} {size} KB")


if __name__ == "__main__":
    main()
