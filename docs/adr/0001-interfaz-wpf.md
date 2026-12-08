# ADR-0001: Interfaz con WPF sobre .NET 10 LTS

- Estado: aceptada (7 de diciembre de 2026, decisión D3)
- Contexto: el usuario pidió la opción que complique menos el desarrollo.

## Decisión

Usar WPF sobre .NET 10 LTS con el tema Fluent integrado (`ThemeMode="System"`).

## Motivos

- Compila con el SDK estándar de .NET, sin el runtime del Windows App SDK ni empaquetado MSIX.
- Distribución portable y MSI sencillas: un ejecutable autocontenido.
- Madurez: virtualización de listas, accesibilidad UI Automation, impresión y DPI por monitor.
- El tema Fluent da un aspecto de Windows 11 y sigue el modo claro u oscuro del sistema.

## Consecuencias

- `ThemeMode` está marcado como experimental (aviso WPF0001, suprimido). Si cambia, se fija un diccionario de recursos Fluent explícito.
- Algunos controles modernos de WinUI 3 no existen en WPF; se construirán con estilos propios cuando haga falta.
