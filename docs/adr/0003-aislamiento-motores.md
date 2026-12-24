# ADR-0003: Aislamiento de los motores documentales

- Estado: aceptada; verificada en Windows 11 con los cuatro motores (0.4.0-beta.7 y MSIX 1.0.0-rc.2, autoprueba 6 de 6)

## Decisión

Cada documento abierto tiene un proceso motor propio, lanzado por el broker con:

| Control | Implementación |
| --- | --- |
| Sin red ni archivos del usuario | AppContainer sin capacidades (`CreateAppContainerProfile` + `PROC_THREAD_ATTRIBUTE_SECURITY_CAPABILITIES`) |
| Lectura de sus propios binarios | ACE de solo lectura para el SID del contenedor en la carpeta de la aplicación |
| Límites de recursos | Job Object: 1 proceso, 2 GiB, restricciones de UI, terminar al cerrar |
| Sin procesos hijo | `PROC_THREAD_ATTRIBUTE_CHILD_PROCESS_POLICY` |
| Mitigaciones | `PROC_THREAD_ATTRIBUTE_MITIGATION_POLICY` al crear + `SetProcessMitigationPolicy` dentro del motor |
| IPC | Dos tuberías anónimas heredadas explícitamente (`PROC_THREAD_ATTRIBUTE_HANDLE_LIST`); no existe un nombre de canal que otro proceso pueda abrir |
| Validación | Tramas con longitud máxima, tipos conocidos, mensajes sin bytes sobrantes |

## Alternativas descartadas

- Tuberías con nombre: obligan a gestionar DACL y nombres impredecibles; las anónimas heredadas no son accesibles desde fuera.
- Un único motor compartido: un documento malicioso afectaría a todas las pestañas.

## Limitaciones

- ACG y bloqueo de Win32k no se aplican mientras el motor use el JIT de .NET. Plan: compilar `ThorPdf.Worker` con NativeAOT (requiere las herramientas de compilación de C++ de Visual Studio) y activar ambas.
- Si Windows rechaza alguna mitigación de creación, el broker reintenta sin ellas y lo informa en el panel Seguridad.
- LPAC queda como opción experimental (`THORPDF_LPAC=1`) hasta probarlo.
