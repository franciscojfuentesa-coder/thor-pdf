# Publicar una versión

Francisco autoriza cada publicación. Costo: $0.

| Canal | Paquete | Firma |
|---|---|---|
| Microsoft Store ([9PCGN08WX336](https://apps.microsoft.com/detail/9PCGN08WX336)) | `THOR-PDF-<versión>-store-<interno>.msix` | Microsoft, al certificar |
| Store, canal privado para betas | El mismo tipo de paquete: [distribucion-privada.md](distribucion-privada.md) | Microsoft, al certificar |
| GitHub Releases | ZIP portable, `SHA256SUMS.txt`, SBOM, licencias y atestación de procedencia | Sin Authenticode ([política](politica-de-firma.md)) |

## 1. Preparar

En la rama de la versión, con el CI en verde y la beta o candidata validada por Francisco:

1. `Directory.Build.props`: número final, sin sufijo. En `packaging/msix/versiones-store.json`, una línea con el siguiente número interno libre y `"canal": "pública"`: puede no coincidir con el visible ([por qué](distribucion-privada.md#los-dos-números)).
2. `CHANGELOG.md`: sección con el resumen.
3. `docs/store/ficha-tienda.md`: novedades en español e inglés.
4. `README.md`, `docs/hoja-de-ruta.md`, `docs/estado-actual.md` y manuales al día. Sin bloques temporales en `build.ps1`.

## 2. GitHub

Fusionar el pull request en `main`. **Eso publica:** el CI compila, prueba y analiza; si todo pasa y la versión no existe, crea la etiqueta y el *release*. Si ya
existe, no la toca. Los números con guion (`-beta.1`, `-rc.1`) saldrían como versión de prueba: por eso las betas no se fusionan.

El último commit de la fusión no debe llevar `[skip ci]`.

## 3. Microsoft Store (lo hace Francisco)

1. En la compilación de `main`, «Artifacts» › `thor-pdf-store`. Descomprimir: hay un solo `.msix`.
2. Partner Center › THOR PDF › nueva actualización. Si hay otra en certificación, esperar.
3. Paquetes: subirlo. Debe mostrar el número interno de su nombre.
4. Fichas en español e inglés: novedades desde `docs/store/ficha-tienda.md`.
5. Enviar. Suele tardar de unas horas a 3 días hábiles, y se publica sola al aprobarse.
6. Enviar el mismo paquete al canal privado: quien está en el grupo de prueba no recibe la pública.

## Probar el paquete antes de enviarlo (opcional, en Windows Sandbox)

`thor-pdf-msix-prueba` trae dos copias firmadas con un certificado de prueba. **Nunca instalarlas en un equipo real.** En PowerShell como administrador:

```powershell
Import-Certificate -FilePath .\THOR-PDF-certificado-de-prueba.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
Add-AppxPackage .\THOR-PDF-<v>-prueba.msix
Add-AppxPackage .\THOR-PDF-<v>-prueba-actualizacion.msix
```

Comprobar: abrir un PDF con doble clic, autoprueba 6 de 6, OCR, traducción, y que las preferencias y la firma guardada sigan después de actualizar. Última
vez: 1.0.0-rc.2.

## Identidad del paquete

Pública, va dentro del MSIX: Name `FranciscoCaudilloFuentes.THORPDF`, Publisher `CN=E8474D21-E38A-4B41-A2EE-02D778BA7173`, nombre visible `Francisco Caudillo Fuentes`.
Está en las variables `MSIX_*` del repositorio.

## Pendiente

- Volver a postular a SignPath Foundation cuando el proyecto tenga más difusión, para firmar también el ZIP.
- Instalador clásico `.exe`: pospuesto hasta tener firma gratuita.
