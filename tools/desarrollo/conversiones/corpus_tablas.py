#!/usr/bin/env python3
"""PDF ficticios para probar la conversión a Excel, con el tipo y el valor correcto de cada celda. Uso: corpus_tablas.py <carpeta>

En la verdad (.json), cada celda es [tipo, valor]: «t» texto, «n» número, «p» porcentaje, «m» dinero, «d» fecha (AAAA-MM-DD) y «h» hora (HH:MM).
"""
import sys
from pathlib import Path

from corpus import Doc, black, fonts, letter, prose, A4

T, N, P, M, D, H = 'tnpmdh'


def put(d, y, widths, cells, **how):
    """Dibuja la tabla con lo que se ve y anota lo que debe dar. Cada celda: (texto, tipo, valor) o solo el texto."""
    rows = [[c[0] if isinstance(c, tuple) else c for c in r] for r in cells]
    end = d.table(56, y, widths, rows, **how)
    d.p['tables'][-1]['typed'] = [[[c[1], c[2]] if isinstance(c, tuple) else [T, c or ''] for c in r] for r in cells]
    return end


def chile(f):
    d = Doc(f, 'tipos-chile'); d.heading(56, 50, 'Resumen de ventas', 18)
    put(d, 90, [70, 75, 80, 70, 65, 85, 45], [
        ['Fecha', 'Código', 'Monto', 'Ajuste', 'Avance', 'RUT', 'Hora'],
        [('25/12/2026', D, '2026-12-25'), '001234', ('$1.250.000', M, 1250000), ('-35.900', N, -35900), ('12,5 %', P, .125), '12.345.678-9', ('14:30', H, '14:30')],
        [('05/06/2026', D, '2026-06-05'), '000077', ('$980.500', M, 980500), ('1.200', N, 1200), ('100 %', P, 1), '9.876.543-K', ('08:05', H, '08:05')],
        [('01/02/2026', D, '2026-02-01'), '123456', ('-$35.900', M, -35900), ('48,75', N, 48.75), ('0,25 %', P, .0025), '11.111.111-1', ('23:59', H, '23:59')],
    ], align=['left', 'left', 'right', 'right', 'right', 'left', 'left'])
    d.line(56, 200, 'Valores en otras monedas'); put(d, 224, [120, 100, 100, 100], [
        ['Concepto', 'Dólares', 'Euros', 'UF'],
        ['Licencia ficticia', ('US$ 1.250,50', M, 1250.5), ('990,00 €', M, 990), ('UF 35,5', M, 35.5)],
        ['Soporte', ('US$ 80,00', M, 80), ('1.050,25 €', M, 1050.25), ('UF 1.200,0', M, 1200)],
    ], borders=False, align=['left', 'right', 'right', 'right'])
    d.save()


def usa(f):
    d = Doc(f, 'tipos-usa', letter); d.heading(56, 50, 'Quarterly summary', 18)
    put(d, 90, [90, 110, 90, 90, 80], [
        ['Date', 'Item', 'Amount', 'Rate', 'Units'],
        [('12/25/2026', D, '2026-12-25'), 'Sample chair', ('$1,250.50', M, 1250.5), ('12.5%', P, .125), ('1,250', N, 1250)],
        [('01/02/2026', D, '2026-01-02'), 'Sample desk', ('($310.00)', M, -310), ('3.25%', P, .0325), ('12', N, 12)],
        [('03/04/2026', D, '2026-03-04'), 'Sample lamp', ('$2,000,000.00', M, 2000000), ('100%', P, 1), ('4,000,000', N, 4000000)],
    ], borders=False, align=['left', 'left', 'right', 'right', 'right'])
    d.save()


def continua(f):
    """Una tabla que sigue en tres hojas con sus títulos repetidos, y otra que empieza después con los mismos títulos bajo su propio nombre."""
    d = Doc(f, 'continua'); head = ['N°', 'Detalle', 'Cargo', 'Saldo']; widths = [50, 210, 100, 100]; total = 0; n = 0
    for sheet in range(3):
        if sheet: d.next()
        d.line(56, 28, 'Estado ficticio de movimientos', size=9, keep=False); d.line(d.W - 56, d.H - 40, f'Página {sheet + 1} de 3', size=9, keep=False, align='right')
        rows = [head]
        for _ in range(30 if sheet < 2 else 12):
            n += 1; cargo = 1000 + 137 * n; total += cargo
            show = lambda v: f'{v:,}'.replace(',', '.')
            rows.append([(str(n), N, n), 'Movimiento ' + prose(3, 900 + n).rstrip('.').lower(), (show(cargo), N, cargo), (show(total), N, total)])
        y = put(d, 70 if sheet == 0 else 60, widths, rows, align=['left', 'left', 'right', 'right'], borders=sheet != 9)
    d.heading(56, y + 30, 'Movimientos del otro mes', 13)
    put(d, y + 60, widths, [head, [('1', N, 1), 'Movimiento aparte', ('5.000', N, 5000), ('5.000', N, 5000)], [('2', N, 2), 'Otro más', ('7.500', N, 7500), ('12.500', N, 12500)]], align=['left', 'left', 'right', 'right'])
    d.save()


def dudas(f):
    """Sin ninguna pista de cómo se escriben las fechas: deben quedar como texto. Y códigos sin ceros bajo un título que lo dice."""
    d = Doc(f, 'dudas'); d.heading(56, 50, 'Datos sin contexto', 18)
    put(d, 90, [90, 100, 110, 120], [
        ['Entrega', 'Teléfono', 'Versión', 'Nota'],
        ['05/06/2026', '221234567', '1.2.3', '(1)'],
        ['07/08/2026', '229876543', '1.10.0', '(2)'],
        ['09/10/2026', '224445556', '2.0.1', '12-B'],
    ])
    d.save()


def peligro(f):
    """Textos que Excel ejecutaría si los tomara por fórmulas."""
    d = Doc(f, 'peligro'); d.heading(56, 50, 'Textos que parecen fórmulas', 18)
    put(d, 90, [150, 280], [
        ['Nombre', 'Contenido'],
        ['Suma', '=1+1'], ['Vínculo', '=HYPERLINK("http://ejemplo.invalid","ver")'], ['Orden', "+cmd|'/C calc'!A0"], ['Arroba', '@SUM(A1:A9)'], ['Resta', '-2+3'],
        ['Dirección', 'https://ejemplo.invalid/pagar'],
    ])
    d.save()


def aspecto(f):
    """Celdas unidas, fondos, negrita y alineación; una hoja apaisada; palabras largas y números en columnas angostas."""
    d = Doc(f, 'aspecto', (A4[1], A4[0])); d.heading(56, 40, 'Presupuesto ficticio', 18)
    put(d, 80, [130, 80, 80, 80, 80, 60], [
        ['Área', 'Primer semestre', None, 'Segundo semestre', None, 'Total'],
        [None, 'Meta', 'Real', 'Meta', 'Real', None],
        ['Administración', ('1.000.000', N, 1000000), ('950.000', N, 950000), ('1.100.000', N, 1100000), ('1.200.500', N, 1200500), ('4.250.500', N, 4250500)],
        ['Operaciones', ('2.000.000', N, 2000000), ('2.100.000', N, 2100000), ('2.050.000', N, 2050000), ('2.000.000', N, 2000000), ('8.150.000', N, 8150000)],
    ], spans=[(0, 0, 2, 1), (0, 1, 1, 2), (0, 3, 1, 2), (0, 5, 2, 1)], align=['left'] + ['right'] * 5)
    d.save()


if __name__ == '__main__':
    folder = Path(sys.argv[1]); folder.mkdir(parents=True, exist_ok=True); fonts()
    for make in [chile, usa, continua, dudas, peligro, aspecto]: make(folder)
    print(len(list(folder.glob('*.pdf'))), 'documentos en', folder)
