# Publicación de THOR PDF 1.0 (etapa 5)

Estado al 2026-12-17. Presupuesto adicional: $0.

## Canales

| Canal | Paquete | Firma | Estado |
|---|---|---|---|
| Microsoft Store | MSIX (`THOR-PDF-<versión>-store.msix`, artefacto «thor-pdf-msix» del CI) | Microsoft lo firma al certificar (gratis) | Cuenta creada y nombre «THOR PDF» reservado (ID de la Store 9PCGN08WX336) |
| GitHub Releases | ZIP portable + `SHA256SUMS.txt` + SBOM + licencias + atestación de procedencia | Sin firma Authenticode | Publicado en cada versión |
| Instalador firmado fuera de la Store | — | Requiere SignPath Foundation | **Bloqueado**: postulación rechazada (2026-12-09) |

## Bloqueos externos

1. **Cuenta de Partner Center** (individual, gratuita; verificación con documento de identidad y selfie). Solo puede
   hacerla el autor. Después: reservar el nombre «THOR PDF» y copiar a GitHub (Settings › Secrets and variables ›
   Actions › *Variables*) los valores de *Product identity*:
   - `MSIX_IDENTITY_NAME` = Package/Identity/Name
   - `MSIX_PUBLISHER` = Package/Identity/Publisher (empieza con `CN=`)
   - `MSIX_PUBLISHER_DISPLAY_NAME` = Package/Properties/PublisherDisplayName
2. **SignPath Foundation** rechazó la postulación por falta de visibilidad pública. Volver a postular cuando el
   proyecto tenga difusión (por ejemplo, después de publicarse en la Store). Todo lo técnico ya cumple
   (`docs/politica-de-firma.md`). No bloquea la Store.

## Validación del MSIX (Windows Sandbox, una sola vez)

Archivos: artefacto **thor-pdf-msix** de la ejecución del CI (`-prueba.msix`, `-prueba-actualizacion.msix`,
`THOR-PDF-certificado-de-prueba.cer`). El certificado de prueba es solo para la Sandbox.

1. PowerShell como administrador en la Sandbox:
   `Import-Certificate -FilePath .\THOR-PDF-certificado-de-prueba.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople`
2. **Instalar:** `Add-AppxPackage .\THOR-PDF-<v>-prueba.msix` → THOR PDF aparece en Inicio; abrir un PDF, autoprueba
   (6 de 6, «carpeta de la aplicación protegida»), OCR y traducir; guardar una firma manuscrita.
3. **Asociación:** clic derecho en un PDF › Abrir con › THOR PDF.
4. **Actualizar:** `Add-AppxPackage .\THOR-PDF-<v>-prueba-actualizacion.msix` → la firma guardada sigue ahí.
5. **Desinstalar:** Inicio › clic derecho en THOR PDF › Desinstalar →
   `Get-AppxPackage *THOR*` sin resultados y sin carpeta `%LOCALAPPDATA%\Packages\*THOR*`.

## Envío a la Store (cuando exista la cuenta)

1. Configurar las tres variables y ejecutar el CI (cualquier cambio en `main` o «Re-run» de la última ejecución).
2. Descargar `THOR-PDF-<v>-store.msix` del artefacto **thor-pdf-msix**.
3. En Partner Center: nueva presentación › Paquetes: subir el MSIX › Ficha: copiar `docs/store/ficha-tienda.md` ›
   Clasificación por edades › Notas de certificación › Enviar. La certificación suele tardar de horas a pocos días.

## Riesgo residual de Tesseract antes de la publicación pública

Ver la evaluación en `docs/riesgos.md` (R1). Recomendación: **aceptar para 1.0**, con el riesgo declarado en
SECURITY.md y la vigilancia semanal activa; decisión del autor.

## Checklist de 1.0

- [x] 0.4.0 estable publicada (2026-12-17)
- [x] ZIP portable, SHA-256, SBOM, licencias y atestación en cada versión
- [x] MSIX para la Store y copias de prueba generados en el CI
- [x] Política de privacidad, requisitos, manual básico y ficha de la Store
- [x] Validación del MSIX en Windows Sandbox (instalar, actualizar, desinstalar) — 1.0.0-rc.2, 2026-12-17
- [x] Cuenta de Partner Center, nombre reservado y variables del repositorio — 2026-12-17

  Identidad del producto (pública, va dentro del paquete): Name `FranciscoCaudilloFuentes.THORPDF` · Publisher
  `CN=E8474D21-E38A-4B41-A2EE-02D778BA7173` · PublisherDisplayName `Francisco Caudillo Fuentes` · ID 9PCGN08WX336.
  Enlace de la Store: https://apps.microsoft.com/detail/9PCGN08WX336 (activo cuando se publique).

  Versión del paquete de la Store: siempre con el cuarto número en 0 (1.0.0 → 1.0.0.0), porque la Store rechaza
  otro valor. Cada envío debe subir alguno de los tres primeros números (1.0.1, 1.1.0 …).
- [x] Capturas de pantalla para la ficha — 2026-12-17, con `docs/store/ejemplo-capturas.pdf` (ficticio)
- [x] Decisión sobre el riesgo de Tesseract — aceptado para 1.0 (2026-12-17, `docs/riesgos.md`)
- [ ] Versión 1.0.0 en GitHub y envío a la Store
- [ ] Repostulación a SignPath Foundation (cuando haya difusión)
- [ ] Instalador clásico .exe (Inno Setup, gratuito): pospuesto por decisión del autor (2026-12-17) hasta tener firma
      gratuita; sin firma mostraría el aviso de SmartScreen y podría bloquearlo el Control inteligente de aplicaciones
