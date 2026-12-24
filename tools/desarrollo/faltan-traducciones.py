"""Textos de la interfaz sin traducción al inglés. Uso, desde la raíz del repositorio: python3 tools/desarrollo/faltan-traducciones.py

La prueba LocalizationTests.EveryInterfaceText_HasATranslation es la que manda; esto adelanta el resultado sin compilar. Falsos positivos
conocidos: textos con comillas o condiciones dentro de las llaves («Traducido {0} ({1}», «Windows {0}  ·  {1}», «Párrafo · {0}»,
«Texto nuevo · {0}», «{0}{1}», «THOR identificó…»). Los mensajes del motor no los ve ninguno de los dos: se agregan a mano a en.json.
"""
import re,json,glob
d=json.load(open('src/ThorPdf.App/Idiomas/en.json',encoding='utf-8-sig')); used=set()
for f in glob.glob('src/ThorPdf.App/**/*.cs',recursive=True):
    if '/obj/' in f: continue
    s=open(f,encoding='utf-8-sig').read()
    lit=r'\$?"((?:[^"\\]|\\.)*)"'
    for m in re.finditer(r'\b(?:L\.T|L\.F|new TExtension|new LiveChoice)\(\s*('+lit+r'(?:\s*\+\s*'+lit+')*)',s):
        k=''.join(re.findall(lit,m[1])).replace('\\n','\n').replace('\\"','"')
        if s[m.start():m.start()+3]=='L.F':
            out='';i=0;n=0
            while i<len(k):
                if k[i]=='{' :
                    dep=1;j=i+1
                    while dep and j<len(k): dep+= (k[j]=='{')-(k[j]=='}'); j+=1
                    out+='{%d}'%n;n+=1;i=j
                else: out+=k[i];i+=1
            k=out
        used.add(k)
        if k not in d: print('FALTA',f.split('/')[-1],repr(k))
for f in glob.glob('src/ThorPdf.App/**/*.xaml',recursive=True):
    for k in re.findall(r"\{local:T '((?:[^'\\]|\\.)*)'\}",open(f,encoding='utf-8-sig').read()):
        k=k.replace("\\'","'").replace('&#x0a;','\n'); 
        if k not in d: print('FALTA',f.split('/')[-1],repr(k))
        used.add(k)
