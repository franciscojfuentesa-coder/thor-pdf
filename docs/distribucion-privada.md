# Betas por el canal privado de la Microsoft Store

Para probar una beta en un equipo real sin desactivar el Control inteligente de aplicaciones ni pagar un certificado: Microsoft firma el paquete al certificarlo, y solo lo recibe el grupo de prueba. Costo: $0.

| | |
|---|---|
| Canal (*package flight*) | THOR PDF - Beta privada |
| Grupo | THOR PDF - Pruebas internas |
| Paquete | Artefacto `thor-pdf-store` de la compilación |
| Quién lo envía | Francisco, siempre. GitHub solo lo genera |

## Los dos números

- **Visible:** `1.3.9-beta.9`. Está en `Directory.Build.props` y es la que se lee en «Acerca de». Dice qué versión es.
- **Interno:** `1.3.9.0`. Es el del paquete, y el que muestran Partner Center y Configuración de Windows. Solo ordena: la Store entrega el mayor.

No pueden ser iguales: la Store solo acepta números, y [el cuarto debe ser 0](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/app-package-requirements).

**Regla:** cada paquete que se envía, privado o público, toma el siguiente número interno libre. La lista está en `packaging/msix/versiones-store.json`, y la compilación se detiene al comienzo si falta la versión, si el número no sube o si una beta
figura como pública.

| Interno | Visible | Canal |
|---|---|---|
| 1.3.6.0 | 1.3.6 | Pública |
| 1.3.7.0 | 1.3.9-beta.7 | Privada. Instalada y probada por Francisco |
| 1.3.8.0 | 1.3.9-beta.8 | Privada |
| **1.3.9.0** | **1.3.9-beta.9** | Privada |
| 1.3.10.0, reservado | 1.3.9 definitiva. Si antes hay otra beta, lo toma ella y la definitiva usa el siguiente | Pública y privada |

El de la 1.3.9-beta.7 está en [esta compilación](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51897596000), con su SHA-256 en [resultados](pruebas/resultados-1.3.9-beta7.md). El de la 1.3.9-beta.8, en [esta otra](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51977426977), con el suyo en [sus resultados](pruebas/resultados-1.3.9-beta8.md). El de la 1.3.9-beta.9, en [esta](https://github.com/franciscojfuentesa-coder/thor-pdf/actions/runs/51989768734), con el suyo en [sus resultados](pruebas/resultados-1.3.9-beta9.md#compilación). **No use un MSIX de la beta.6 o anterior:** también llevan `1.3.9.0`, que ahora es de la beta.9. Ninguno se envió a Microsoft, así que el número está libre.

La definitiva saldrá como `1.3.10.0` y se seguirá viendo 1.3.9. Si hay más betas, sale con un número mayor. Quedan más de 65.000 números antes de la 1.4.0.

La 1.4.0 definitiva puede ser `1.4.0.0`. Sus betas siguen la cuenta de la 1.3, porque deben quedar por debajo.

**Alternativas descartadas**

| Idea | Problema |
|---|---|
| `1.3.9.0` para la beta, como se armaba antes | Gasta el número de la definitiva: quien probó la beta no podría actualizarse |
| `1.3.9.7` | La Store no acepta un cuarto número distinto de 0 |
| Reservar solo `1.3.7.0` y `1.3.8.0`, y `1.3.9.0` para la definitiva | Alcanza para dos betas. La 1.3.9 ya lleva ocho |
| `1.3.907.0`, con la beta dentro del número | Sirve, pero obliga a que todas las públicas lleven números largos, y no aporta más que la lista |

## Preparar una beta

1. `Directory.Build.props`: el número visible.
2. `packaging/msix/versiones-store.json`: una línea al final, con el siguiente número interno, la versión visible y `"canal": "privada"`.
3. Subir la rama con su pull request abierto. **No fusionar:** en `main` se publicaría en GitHub.
4. Con todo en verde, el registro muestra líneas `[STORE]` con los dos números, la identidad, las capacidades y el SHA-256, leídos del paquete ya cerrado.

Si Microsoft rechaza un paquete, o hay que reenviarlo cambiado, se agrega otra línea con la misma versión visible y el número siguiente. Un número ya enviado no se reutiliza ni se borra de la lista.

## Enviarla (Francisco)

1. En la página de la compilación, «Artifacts» › `thor-pdf-store`. Descomprimir: adentro hay un solo `.msix`.
2. Partner Center › THOR PDF › el canal **THOR PDF - Beta privada** › Actualizar. **No** la actualización normal de la aplicación, que es la pública.
3. Paquetes: subir ese `.msix`. Debe mostrar el número interno esperado, x64 y la única capacidad `runFullTrust`.
4. Revisar que el grupo sea **THOR PDF - Pruebas internas** y enviar. Pasa por certificación, como la pública.

## Recibirla y probarla

- La cuenta de Microsoft con que se abre la Store en ese equipo debe estar en el grupo.
- Reemplaza a la THOR de la Store, porque es la misma aplicación. Las preferencias y los recientes siguen. No se pueden tener las dos.
- Store › Biblioteca › Buscar actualizaciones. Luego, «Acerca de» debe decir la versión visible.
- **Volver a la pública:** salir del grupo y desinstalar. Eso borra las preferencias, los recientes y la firma guardada en esa instalación.

## Al publicar la definitiva

Según Microsoft, [quien está en el grupo recibe siempre lo del canal privado](https://learn.microsoft.com/en-us/windows/apps/publish/package-flights), aunque la pública sea más nueva. Hay que enviar también la definitiva al canal privado, con el mismo paquete, o
sacar a las personas del grupo. Si no, se quedan en la última beta.

## Lo comprobado en un equipo real

Francisco, con la 1.3.9-beta.7 en Windows 11, 2026-12-26:

- El paquete arranca, y la autoprueba de aislamiento da 6 de 6. El portable, sin firma, no arrancaba en ese equipo por el Control inteligente de aplicaciones.
- Al actualizar se conservan las preferencias y el historial.
