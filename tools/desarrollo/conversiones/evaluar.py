#!/usr/bin/env python3
"""Compara los DOCX que hace THOR PDF con lo que de verdad decía cada PDF del corpus (corpus.py).

Uso: evaluar.py <corpus> <carpeta con docx> [<otra carpeta>...]

Lee el DOCX con python-docx y lo dibuja con LibreOffice: dos programas ajenos a THOR. «Que abra» no basta: se mide el texto, su orden, los párrafos, las
tablas, los títulos, las listas, los vínculos, las imágenes, el parecido a la vista y que no aparezca nada de lo oculto.
"""
import collections, concurrent.futures, difflib, json, pathlib, re, subprocess, sys, tempfile, zipfile

import docx
from docx.oxml.ns import qn
from docx.table import Table
from docx.text.paragraph import Paragraph
from PIL import Image, ImageChops, ImageFilter, ImageStat

MARK = re.compile(r"^(?:[•▪◦·–-]|\d{1,3}[.)]|[a-z]\))\s+")
flat = lambda s: " ".join(s.split())


def text_of(p):
    """El texto a la vista de un párrafo, sin lo que haya en sus cuadros de texto."""
    out = []
    for e in p.iter(qn("w:t"), qn("w:tab"), qn("w:br")):
        if any(a.tag in (qn("w:txbxContent"), qn("w:instrText")) for a in e.iterancestors() if a is not p and p in a.iterancestors()):
            continue
        out.append(e.text or "" if e.tag == qn("w:t") else " ")
    return flat("".join(out))


def read(path):
    d = docx.Document(path)
    paragraphs, tables, headings, lists = [], [], [], []
    for p in d.element.body.iter(qn("w:p")):
        t = text_of(p)
        if not t:
            continue
        paragraphs.append(t)
        style = p.find(f"{qn('w:pPr')}/{qn('w:pStyle')}")
        if style is not None and re.match(r"(?i)heading|t[ií]tulo|title", style.get(qn("w:val"))):
            headings.append(t)
        if p.find(f"{qn('w:pPr')}/{qn('w:numPr')}") is not None:
            lists.append(t)
    for t in d.element.body.iter(qn("w:tbl")):
        tables.append([[flat(c.text) if new else "" for c, new in row_of(r)] for r in Table(t, d).rows])
    links = [r.target_ref for r in d.part.rels.values() if r.reltype.endswith("/hyperlink")]
    with zipfile.ZipFile(path) as z:
        raw = " ".join(z.read(n).decode("utf8", "replace") for n in z.namelist() if n.endswith((".xml", ".rels")))
    pictures = len(re.findall(r"<pic:pic[ >]", raw))
    edges = " ".join(text_of(p) for s in d.sections for part in (s.header, s.footer) for p in part._element.iter(qn("w:p")))
    return dict(paragraphs=paragraphs, tables=tables, headings=headings, lists=lists, links=links, pictures=pictures, raw=raw, edges=edges)


def row_of(row):
    seen, last = [], None
    for c in row.cells:
        origin = c._tc
        seen.append((c, origin is not last))
        last = origin
    return seen


def share(good, total):
    return None if total == 0 else good / total


def table_score(true, found):
    """Celdas que quedaron en su fila y su columna, con la mejor tabla encontrada."""
    want = [(r, c, v) for r, row in enumerate(true) for c, v in enumerate(row) if v]
    best = 0
    for t in found:
        for shift in range(max(1, len(t) - len(true) + 1)):
            best = max(best, sum(1 for r, c, v in want if r + shift < len(t) and c < len(t[r + shift]) and t[r + shift][c] == v))
    return best, len(want)


def draw(pdf, folder):
    subprocess.run(["pdftoppm", "-r", "40", "-gray", pdf, f"{folder}/p"], check=True, capture_output=True)
    return [Image.open(f).convert("L") for f in sorted(pathlib.Path(folder).glob("p*"))]


def likeness(a, b):
    """Parecido de dos páginas de 0 a 1, solo donde alguna tiene algo: el papel en blanco no cuenta."""
    if a.size != b.size:
        b = b.resize(a.size)
    a, b = (i.filter(ImageFilter.GaussianBlur(3)) for i in (a, b))
    ink = ImageChops.darker(a, b).point(lambda v: 255 if v < 250 else 0)
    if ink.getbbox() is None:
        return 1.0
    return max(0, 1 - ImageStat.Stat(ImageChops.difference(a, b), ink).mean[0] / max(20, 255 - ImageStat.Stat(ImageChops.darker(a, b), ink).mean[0]))


def judge(truth_file, path):
    truth = json.loads(truth_file.read_text())
    pages, got = truth["pages"], read(path)
    texts = [MARK.sub("", flat(t)) for p in pages for t in p["text"]]
    true_tables = [t["rows"] for p in pages for t in p["tables"]]
    words = " ".join(texts + [v for t in true_tables for r in t for v in r]).split()
    body = [MARK.sub("", t) for t in got["paragraphs"]]
    mine = " ".join(body).split()
    allowed = collections.Counter(" ".join([got["edges"]] + [p.get("header", "") for p in pages] + [t for p in pages for t in p.get("figure_text", [])]).split())
    a, b = collections.Counter(words), collections.Counter(mine)
    kept = sum((a & b).values())
    extra = sum((b - a - allowed).values())
    prose = " ".join(texts).split()  # el corpus anota las tablas aparte, sin decir entre qué párrafos van
    in_order = sum(m.size for m in difflib.SequenceMatcher(None, prose, mine, autojunk=False).get_matching_blocks())
    whole = collections.Counter(body)
    cells = [table_score(t, got["tables"]) for t in true_tables]
    heads = {MARK.sub("", flat(h)) for p in pages for h in p["headings"]}
    lists = [flat(t) for p in pages for t in p["lists"]]
    found_lists = collections.Counter(MARK.sub("", t) for t in got["lists"])
    links = {u for p in pages for u in p["links"]}
    result = {
        "texto": share(kept, len(words)), "sobra": share(extra, max(1, len(mine))), "orden": share(in_order, len(prose)),
        "parrafos": share(sum(1 for t in texts if whole[t] > 0), len(texts)),
        "tablas": share(sum(c[0] for c in cells), sum(c[1] for c in cells)),
        "titulos": share(sum(1 for h in heads if h in {MARK.sub("", x) for x in got["headings"]}), len(heads)),
        "listas": share(sum(1 for t in lists if found_lists[t] > 0), len(lists)),
        "vinculos": share(len(links & set(got["links"])), len(links)),
        "imagenes": f"{got['pictures']}/{sum(p['images'] for p in pages)}",
        "ocultos": sum(1 for h in truth["hidden"] if h in got["raw"]) if truth["hidden"] else None,
        "KB": path.stat().st_size // 1024,
    }
    with tempfile.TemporaryDirectory() as tmp:
        subprocess.run(["soffice", f"-env:UserInstallation=file://{tmp}/perfil", "--headless", "--convert-to", "pdf", "--outdir", tmp, str(path)], check=True, capture_output=True, timeout=120)
        (pathlib.Path(tmp) / "a").mkdir(); (pathlib.Path(tmp) / "b").mkdir()
        original, mine = draw(str(truth_file.with_suffix(".pdf")), f"{tmp}/a"), draw(f"{tmp}/{path.stem}.pdf", f"{tmp}/b")
        result["paginas"] = f"{len(mine)}/{len(original)}"
        result["parecido"] = sum(likeness(x, y) for x, y in zip(original, mine)) / max(len(original), len(mine))
    return result


def main():
    corpus = pathlib.Path(sys.argv[1])
    jobs = [(folder, t, pathlib.Path(folder) / f"{t.stem}.docx") for folder in sys.argv[2:] for t in sorted(corpus.glob("*.json"))]
    jobs = [j for j in jobs if j[2].exists()]
    with concurrent.futures.ProcessPoolExecutor(4) as pool:
        results = list(pool.map(judge, [j[1] for j in jobs], [j[2] for j in jobs]))
    shown = lambda v: "–" if v is None else f"{v:.1%}" if isinstance(v, float) else str(v)
    for folder in sys.argv[2:]:
        mine = [(j[1].stem, r) for j, r in zip(jobs, results) if j[0] == folder]
        print(f"\n### {pathlib.Path(folder).name}\n\n| Documento | " + " | ".join(mine[0][1]) + " |\n|" + "---|" * (len(mine[0][1]) + 1))
        for name, r in mine:
            print(f"| {name} | " + " | ".join(shown(v) for v in r.values()) + " |")
        average = {k: [r[k] for _, r in mine if isinstance(r[k], float)] for k in mine[0][1]}
        print("| **Promedio** | " + " | ".join(shown(sum(v) / len(v)) if v else "" for v in average.values()) + " |")


if __name__ == "__main__":
    main()
