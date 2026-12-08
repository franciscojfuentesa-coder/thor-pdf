# Registro de pruebas

| Prueba | Fecha | Windows (versión/edición) | Cuenta | Resultado | Observaciones |
| --- | --- | --- | --- | --- | --- |
| A. Compilación (alfa 1) | 2026-12-08 | Windows Sandbox (WDAGUtilityAccount) | estándar | parcial | Compilación y publicación completadas por el usuario; resultado de las pruebas automatizadas no informado |
| Arranque (alfa 1) | 2026-12-08 | Windows Sandbox | estándar | **falla** | NullReferenceException al iniciar o abrir; corregido en alfa 2, pendiente de reverificar |
| A. Compilación (alfa 2) | 2026-12-08 | Windows Sandbox, Windows 10.0.26100 | WDAGUtilityAccount | **pasa** | 30 de 30 pruebas automatizadas superadas; 34 advertencias de análisis, sin errores |
| Arranque (alfa 2) | 2026-12-08 | Windows Sandbox | WDAGUtilityAccount | **pasa** | Ventana principal y tema Fluent correctos |
| Empaquetado ZIP (alfa 2) | 2026-12-08 | Windows Sandbox | WDAGUtilityAccount | **falla** | `Compress-Archive` no carga; corregido en alfa 3 |
| Apertura de PDF y autoprueba (alfa 2) | 2026-12-08 | Windows Sandbox | WDAGUtilityAccount | **falla** | El motor aislado termina al iniciar; corrección y diagnóstico en alfa 3 |
| A. Compilación (alfa 3) | 2026-12-08 | Windows Sandbox, Windows 10.0.26100 | WDAGUtilityAccount | **pasa** | 30 de 30 pruebas; 7 advertencias; ZIP y SHA-256 generados |
| Diagnóstico del motor (alfa 3) | 2026-12-08 | Windows Sandbox | WDAGUtilityAccount | **falla** | Las 5 configuraciones terminan con 0xC0000142; causa común: motor de consola bajo Job Object. Corregido en alfa 4 |
| B. Aislamiento | | | | no ejecutada | |
| C1–C13 Visor | | | | no ejecutada | |
| D. Privacidad | | | | no ejecutada | |
| E. Cuenta estándar | | | | no ejecutada | |
