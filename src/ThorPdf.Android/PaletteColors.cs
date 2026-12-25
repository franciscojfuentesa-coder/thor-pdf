namespace ThorPdf.Movil;

/// <summary>Los mismos colores de THOR en Windows (ThorTheme.cs, acento Azul Thor). Una prueba comprueba que no se separen.</summary>
internal static partial class Palette
{
    internal static readonly (string Key, uint Light, uint Dark)[] Colors =
    [
        ("Thor.Base", 0xEEF0F4, 0x14161B),
        ("Thor.Surface", 0xFFFFFF, 0x1D2027),
        ("Thor.Canvas", 0xE3E6EC, 0x0F1115),
        ("Thor.Border", 0xE0E3E9, 0x2E333C),
        ("Thor.Text", 0x1B1D22, 0xECEEF2),
        ("Thor.SubText", 0x5B6170, 0xA3A9B6),
        ("Thor.OnAccent", 0xFFFFFF, 0x0F1115),
        ("Thor.Ok", 0x15724A, 0x6EE7A0),
        ("Thor.OkSoft", 0xE2F3E9, 0x16301F),
        ("Thor.Accent", 0x2457D6, 0x7AA2FF),
    ];
}
