# Política de firma de código

THOR PDF publica sus binarios para Windows desde su repositorio público [franciscojfuentesa-coder/thor-pdf](https://github.com/franciscojfuentesa-coder/thor-pdf). Esta política se aplica solo a los artefactos compilados desde ese repositorio.

## Estado

- **2026-12-09:** SignPath Foundation no aprobó la postulación al programa gratuito para código abierto por falta de
  señales de visibilidad pública del proyecto (estrellas, contribuidores, menciones externas). Se puede volver a postular
  cuando el proyecto tenga más difusión.
- Mientras tanto, las versiones del ZIP portable se publican **sin firma**. Windows puede mostrar SmartScreen y el
  Control de aplicaciones inteligentes puede bloquearlas; se recomienda probarlas en Windows Sandbox o usar
  «Desbloquear» en las propiedades del ZIP.
- Plan: distribuir la versión estable por la Microsoft Store como paquete MSIX, que Microsoft firma tras su
  certificación (ver [ADR-0006](adr/0006-distribucion-microsoft-store.md)).
- **2026-12-17 (1.0):** el MSIX para la Store se genera en el CI sin firma (la Store lo firma). Cuando SignPath
  Foundation apruebe una nueva postulación, los binarios llevarán: *Free code signing provided by
  [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org)*.

## Roles

| Rol | Miembros | Responsabilidad |
| --- | --- | --- |
| Autor y revisor | [Francisco Caudillo Fuentes (@franciscojfuentesa-coder)](https://github.com/franciscojfuentesa-coder) | Modifica el código y revisa todo cambio de personas externas |
| Aprobador de publicaciones | [Francisco Caudillo Fuentes (@franciscojfuentesa-coder)](https://github.com/franciscojfuentesa-coder) | Aprueba cada publicación en GitHub y cada envío a la Store |

Se usa autenticación de dos factores (MFA) en GitHub y en la cuenta de desarrollador de Microsoft.

## Cómo se compila

1. Solo se publican binarios generados por GitHub Actions, en ejecutores alojados por GitHub, desde la rama `main` del repositorio público.
2. El proceso de compilación está en [`.github/workflows/ci.yml`](../.github/workflows/ci.yml) y [`build.ps1`](../build.ps1).
3. Las dependencias se fijan por versión y hash (`native/*.lock.json`, archivos de bloqueo de NuGet en modo
   bloqueado) y las acciones de GitHub por hash de commit.
4. Cada publicación incluye `SHA256SUMS.txt`, la SBOM, las licencias y una atestación de procedencia verificable con
   `gh attestation verify`.

## Privacidad

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.
