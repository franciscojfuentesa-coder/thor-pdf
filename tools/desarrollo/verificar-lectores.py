"""Abre PDF guardados por THOR con otros programas. Uso: python3 tools/desarrollo/verificar-lectores.py <archivo.pdf>... [--clave abrir]

Requiere qpdf y poppler (pdftoppm) en el sistema, y: pip install pymupdf pypdf pyHanko
Comprueba: qpdf --check sin avisos, MuPDF y pypdf leen los mismos comentarios, los enlaces de las respuestas (/IRT) apuntan a algo de la misma
página, Poppler dibuja la primera página y, si hay firma, que lo firmado siga íntegro (la cadena de confianza no se valida).
"""
import argparse, io, logging, subprocess
import pymupdf
from pypdf import PdfReader
from pyhanko.pdf_utils.reader import PdfFileReader
from pyhanko.sign.validation import validate_pdf_signature

logging.disable(50)
p = argparse.ArgumentParser(); p.add_argument("archivos", nargs="+"); p.add_argument("--clave"); o = p.parse_args()
for f in o.archivos:
    datos = open(f, "rb").read()
    q = subprocess.run(["qpdf", "--check"] + ([f"--password={o.clave}"] if o.clave else []) + ["--", f], capture_output=True, text=True)
    m = pymupdf.open(stream=datos, filetype="pdf"); r = PdfReader(io.BytesIO(datos))
    if o.clave: m.authenticate(o.clave); r.decrypt(o.clave)
    iguales, sueltas, respuestas = True, 0, 0
    for n, pagina in enumerate(r.pages):
        refs = list(pagina.get("/Annots") or []); anots = [a.get_object() for a in refs]
        textos = sorted(str(a.get("/Contents")) for a in anots if a["/Subtype"] == "/Text")
        iguales &= textos == sorted(a.info["content"] for a in m[n].annots() if a.type[0] == 0)
        ids = {getattr(a, "idnum", None) for a in refs}
        for a in anots:
            if "/IRT" in a: respuestas += 1; sueltas += getattr(a.raw_get("/IRT"), "idnum", -1) not in ids
    d = subprocess.run(["pdftoppm", "-r", "40", "-l", "1", "-png"] + (["-upw", o.clave] if o.clave else []) + [f], capture_output=True)
    print(f, "| qpdf", "bien" if q.returncode == 0 else q.stderr.strip()[:200], "| MuPDF = pypdf", iguales, "| respuestas", respuestas, "sin su comentario", sueltas,
          "| Poppler", "bien" if d.returncode == 0 else d.stderr[:120])
    if not o.clave:
        for firma in PdfFileReader(io.BytesIO(datos)).embedded_signatures:
            v = validate_pdf_signature(firma); print("   firma", firma.field_name, "íntegra", v.intact, "válida", v.valid, "cambios posteriores", v.modification_level)
