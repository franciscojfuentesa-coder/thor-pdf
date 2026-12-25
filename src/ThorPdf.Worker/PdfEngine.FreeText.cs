using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using static ThorPdf.Worker.PdfiumNative;

namespace ThorPdf.Worker;

internal sealed partial class PdfEngine
{
    /// <summary>
    /// Cuadro de texto libre (anotación FreeText). Su apariencia se dibuja con los contornos de las letras de
    /// Helvetica como trazos vectoriales, sin depender de fuentes: se ve igual en Edge, Acrobat, Chrome o THOR, y
    /// además se guardan el texto (/Contents) y el estilo (/DA) para que Acrobat pueda editarlo.
    /// El texto queda derecho tal como se ve la página aunque esta tenga giro propio (/Rotate).
    /// </summary>
    public void AddFreeText(AddFreeTextRequest request)
    {
        IntPtr page = LoadPageForAnnotation(request.PageIndex);
        try
        {
            using var letters = new BoxLetters("Helvetica", request.FallbackFont);
            letters.Require(request.Text);

            // Marco visual: origen en el clic, «derecha» y «abajo» tal como se ve la página, en coordenadas PDF.
            var origin = ToPage(page, request.X, request.Y);
            var frame = Frame.On(page, origin);
            var box = DrawBox(letters, request.Text, request.FontSize, request.Rgb, frame, request.Width * (frame.To(page, 1) - frame.To(page, 0)));

            IntPtr annot = FPDFPage_CreateAnnot(page, FPDF_ANNOT_FREETEXT);
            if (annot == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo crear el cuadro de texto.");
            try
            {
                FPDFAnnot_SetFlags(annot, FPDF_ANNOT_FLAG_PRINT);
                _ = FPDFAnnot_SetBorder(annot, 0, 0, 0);
                Sign(annot, request.Mark);
                WriteBox(annot, box, request.Text, Style("Helv", request.FontSize, request.Rgb));
            }
            finally
            {
                FPDFPage_CloseAnnot(annot);
            }
            PushUndo(request.PageIndex, 1, []);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    // ---------------------------------------------------------------- Cambiar un cuadro ya puesto

    /// <summary>Lo que tenía un cuadro antes de cambiarlo. El dibujo va comprimido: con dos mil letras pasa de 1 MB.</summary>
    private sealed record OldBox(int Index, FS_RECTF Rect, byte[]? Drawing, string Contents, string? Rich, string? Style, string? Modified);

    /// <summary>
    /// Cambia el texto, el tamaño o el color de un cuadro. El que dibujó THOR se redibuja en su lugar: sigue siendo el mismo comentario, con su autor, su
    /// fecha de creación y sus respuestas. El de otro programa se reemplaza por uno nuevo en el mismo sitio: su dibujo puede llevar fuentes o
    /// imágenes que PDFium no podría devolver al deshacer, así que el original queda oculto hasta guardar.
    /// </summary>
    public void EditFreeText(EditFreeTextRequest request)
    {
        IntPtr page = LoadPageForAnnotation(request.PageIndex);
        try
        {
            IntPtr annot = OpenAnnotation(page, request.PageIndex, request.Index, FPDF_ANNOT_FREETEXT, request.Check);
            IntPtr target = IntPtr.Zero;
            try
            {
                int flags = FPDFAnnot_GetFlags(annot);
                if ((flags & (TextLockedFlags | LockedFlags)) != 0) throw new EngineException(WorkerErrorCode.InvalidRequest, LockedMessage);
                string contents = ReadText(annot, "Contents", int.MaxValue, out _);
                if (contents.Length > Limits.MaxFreeTextChars)
                {
                    throw new EngineException(WorkerErrorCode.InvalidRequest, "Este cuadro es demasiado largo para cambiarlo aquí sin perder una parte.");
                }
                if (FPDFAnnot_GetRect(annot, out var rect) == 0) throw new EngineException(WorkerErrorCode.PageError, "No se pudo leer el cuadro de texto.");
                rect = new FS_RECTF
                {
                    Left = Math.Min(rect.Left, rect.Right), Right = Math.Max(rect.Left, rect.Right),
                    Bottom = Math.Min(rect.Bottom, rect.Top), Top = Math.Max(rect.Bottom, rect.Top),
                };
                string drawing = Drawing(annot);
                bool own = IsOwnDrawing(drawing);
                string style = ReadText(annot, "DA", 1024, out _);
                var (fontKey, fontName) = StyleFont(style);

                using var letters = new BoxLetters(fontName, request.FallbackFont);
                letters.Require(request.Text);
                var frame = Frame.Over(page, rect);
                float oldWidth = frame.Sideways ? rect.Top - rect.Bottom : rect.Right - rect.Left;
                float oldHeight = frame.Sideways ? rect.Right - rect.Left : rect.Top - rect.Bottom;

                // Lo que mide el texto actual dice qué se eligió: si estaba repartido en líneas o el cuadro es más ancho, el ancho se conserva. Si es justo una
                // línea puede crecer, como al escribirlo, hasta el 40 % de la página o su borde.
                float size = own ? ShownSize(style, drawing, rect) : 0;
                float keepWidth = oldWidth, keepHeight = oldHeight, width = oldWidth, pad = Pad;
                if (size > 0 && StyleSize(style) is > 0 and var written) pad = (Marked(drawing)?.Pad ?? Pad) * size / written;
                if (size > 0)
                {
                    var (_, w, h) = Arrange(letters, contents, size, oldWidth, pad);
                    bool wrapped = h > Arrange(letters, contents, size, float.MaxValue, pad).Height + 0.1f;
                    if (!wrapped && Math.Abs(w - oldWidth) < 0.05f * size + 0.5f)
                    {
                        keepWidth = 0;
                        width = Math.Max(oldWidth, Math.Min((frame.To(page, 1) - frame.To(page, 0)) * 0.4f, frame.To(page, 0.98f)));
                    }
                    if (Math.Abs(h - oldHeight) < 0.05f * size + 0.5f) keepHeight = 0;
                }
                var box = DrawBox(letters, request.Text, request.FontSize, request.Rgb, frame, width, keepWidth, keepHeight, pad);
                string newStyle = Style(fontKey, request.FontSize, request.Rgb);

                if (own)
                {
                    var old = new OldBox(request.Index, rect, Pack(drawing), contents, Existing(annot, "RC"), Existing(annot, "DA"), Existing(annot, "M"));
                    WriteBox(annot, box, request.Text, newStyle);
                    if (old.Rich is not null) FPDFAnnot_SetStringValue(annot, "RC", PlainRich(request.Text));
                    if (request.When.Length > 0) FPDFAnnot_SetStringValue(annot, "M", request.When);
                    PushUndo(new UndoEntry(request.PageIndex, 0, [], Box: old));
                    return;
                }

                if (FPDFAnnot_HasKey(annot, "CL") != 0)
                {
                    throw new EngineException(WorkerErrorCode.InvalidRequest, "Este cuadro tiene una línea de llamada que hizo otro programa. THOR no puede cambiarlo sin perderla.");
                }
                if (HasReplies(page, request.PageIndex, request.Index))
                {
                    throw new EngineException(WorkerErrorCode.InvalidRequest, "Este cuadro lo hizo otro programa y tiene respuestas: al cambiarlo se perderían. Puede agregar una respuesta en su lugar.");
                }
                target = FPDFPage_CreateAnnot(page, FPDF_ANNOT_FREETEXT);
                if (target == IntPtr.Zero) throw new EngineException(WorkerErrorCode.PageError, "No se pudo crear el cuadro de texto.");
                FPDFAnnot_SetFlags(target, flags | FPDF_ANNOT_FLAG_PRINT);
                _ = FPDFAnnot_SetBorder(target, 0, 0, 0);
                foreach (string key in (string[])["T", "Subj", "NM", "CreationDate"])
                {
                    if (Existing(annot, key) is { Length: > 0 } value) FPDFAnnot_SetStringValue(target, key, value);
                }
                if (request.When.Length > 0) FPDFAnnot_SetStringValue(target, "M", request.When);
                WriteBox(target, box, request.Text, newStyle);
                PushUndo(request.PageIndex, 1, [(request.Index, MarkDeleted(request.PageIndex, request.Index, annot))]);
            }
            finally
            {
                if (target != IntPtr.Zero) FPDFPage_CloseAnnot(target);
                FPDFPage_CloseAnnot(annot);
            }
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    private bool HasReplies(IntPtr page, int pageIndex, int index)
    {
        int count = FPDFPage_GetAnnotCount(page);
        for (int i = 0; i < count; i++)
        {
            if (i == index || IsDeleted(pageIndex, i)) continue;
            IntPtr other = FPDFPage_GetAnnot(page, i);
            if (other == IntPtr.Zero) continue;
            bool reply = FPDFAnnot_GetSubtype(other) != 16 && (LinkedIndex(page, other, "IRT") == index || ParentOf(page, other) == index);
            FPDFPage_CloseAnnot(other);
            if (reply) return true;
        }
        return false;
    }

    private static void RestoreBox(IntPtr page, OldBox old)
    {
        IntPtr annot = FPDFPage_GetAnnot(page, old.Index);
        if (annot == IntPtr.Zero) return;
        try
        {
            FPDFAnnot_SetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, null);
            // El dibujo está donde se hizo, no donde se movió después, y PDFium toma por BBox el recuadro de ese momento: primero aquel y al final este.
            string? drawing = old.Drawing is null ? null : Unpack(old.Drawing);
            var rect = old.Rect;
            // El marco va redondeado: si no se movió, vale el recuadro exacto.
            if (drawing is not null && Marked(drawing) is var (made, _) && Math.Max(Math.Abs(made.Left - rect.Left), Math.Abs(made.Bottom - rect.Bottom)) + Math.Max(Math.Abs(made.Right - rect.Right), Math.Abs(made.Top - rect.Top)) > 0.05f) rect = made;
            if (drawing is not null && Marked(drawing) is null && !Surrounds(old.Rect, drawing) && old.Style is { } style && ShownSize(style, drawing, old.Rect) is > 0 and var size)
            {
                // Uno anterior a la 1.3.9, sin su marco y movido: no hay cómo saber dónde se dibujó, así que se escribe igual en su lugar.
                using var letters = new BoxLetters(StyleFont(style).Name, null);
                var frame = Frame.Over(page, rect);
                uint rgb = (uint)Math.Max(0, ReadColor(annot, FPDF_ANNOT_FREETEXT));
                drawing = DrawBox(letters, old.Contents, size, StyleColor(style) ?? rgb, frame, (frame.Sideways ? rect.Top - rect.Bottom : rect.Right - rect.Left) * 1.005f, pad: Pad * size / StyleSize(style)).Drawing;
            }
            FPDFAnnot_SetRect(annot, ref rect);
            if (drawing is not null) FPDFAnnot_SetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, drawing);
            rect = old.Rect;
            FPDFAnnot_SetRect(annot, ref rect);
            FPDFAnnot_SetStringValue(annot, "Contents", old.Contents);
            if (old.Rich is not null) FPDFAnnot_SetStringValue(annot, "RC", old.Rich);
            if (old.Style is not null) FPDFAnnot_SetStringValue(annot, "DA", old.Style);
            if (old.Modified is not null) FPDFAnnot_SetStringValue(annot, "M", old.Modified);
        }
        finally
        {
            FPDFPage_CloseAnnot(annot);
        }
    }

    private static byte[] Pack(string drawing)
    {
        using var packed = new MemoryStream();
        using (var deflate = new DeflateStream(packed, CompressionLevel.Fastest)) deflate.Write(Encoding.UTF8.GetBytes(drawing));
        return packed.ToArray();
    }

    private static string Unpack(byte[] packed)
    {
        using var reader = new StreamReader(new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // ---------------------------------------------------------------- Leer un cuadro

    /// <summary>El dibujo del cuadro; vacío si no tiene o es enorme (THOR no hace uno así).</summary>
    private static string Drawing(IntPtr annot)
    {
        const int Most = 16 * 1024 * 1024;
        return FPDFAnnot_GetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, IntPtr.Zero, 0) is <= 2 or > Most * 2u ? ""
            : ReadUtf16((buf, len) => FPDFAnnot_GetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, buf, len), Most);
    }

    /// <summary>Un dibujo hecho aquí: un color, su marco sin pintar (desde la 1.3.9), contornos y un relleno. Nada más, y por eso se puede rehacer igual.</summary>
    private static bool IsOwnDrawing(string drawing)
    {
        int line = drawing.IndexOf(" rg\n", StringComparison.Ordinal);
        if (line is < 0 or > 40 || !drawing.EndsWith("f\n", StringComparison.Ordinal)) return false;
        return drawing.AsSpan(0, line).IndexOfAnyExcept("0123456789. ") < 0 && drawing.AsSpan(line + 4, drawing.Length - line - 6).IndexOfAnyExcept("0123456789.- \nmlchren") < 0;
    }

    /// <summary>Tamaño de la letra tal como se ve, y si el dibujo es de otro programa.</summary>
    private static (float Size, bool Foreign) DescribeBox(IntPtr annot)
    {
        string drawing = Drawing(annot), style = ReadText(annot, "DA", 1024, out _);
        if (!IsOwnDrawing(drawing) || FPDFAnnot_GetRect(annot, out var rect) == 0) return (Math.Min(1000, StyleSize(style)), true);
        return (Math.Min(1000, ShownSize(style, drawing, rect)), false);
    }

    private const float Pad = 3, RowHeight = 1.2f;

    /// <summary>
    /// Hasta la 1.3.8, cambiar el tamaño del cuadro con el ratón estiraba el dibujo sin anotar el nuevo tamaño de la letra, y otros programas lo hacen igual.
    /// La razón entre lo que mide el cuadro y lo que mide su dibujo da el tamaño que se ve.
    /// </summary>
    private static float ShownSize(string style, string drawing, FS_RECTF rect)
    {
        float size = StyleSize(style);
        if (size <= 0) return 0;
        float width = Math.Abs(rect.Right - rect.Left), height = Math.Abs(rect.Top - rect.Bottom);
        if (Marked(drawing) is var (frame, _))
        {
            float stretch = MathF.Sqrt(width * height / ((frame.Right - frame.Left) * (frame.Top - frame.Bottom)));
            return Math.Abs(stretch - 1) < 0.005f ? size : MathF.Round(size * stretch, 1);
        }
        // Los anteriores no llevan su marco: se calcula con los contornos más el margen y un poco de aire a los lados de las letras.
        var (w, h) = Extent(drawing);
        if (w <= 0 || h <= 0) return size;
        float ratio = Math.Max(width, height) / (Math.Max(w, h) + 2 * Pad + size * 0.15f);
        return Math.Abs(ratio - 1) < 0.08f ? size : MathF.Round(size * ratio, 1);
    }

    /// <summary>El marco que THOR anota en su dibujo, sin pintarlo: las medidas del cuadro cuando se dibujó y las de su interior, que dicen el margen.</summary>
    private static (FS_RECTF Rect, float Pad)? Marked(string drawing)
    {
        int from = drawing.IndexOf('\n', StringComparison.Ordinal) + 1, to = drawing.IndexOf(" re n\n", StringComparison.Ordinal);
        if (to < from || to - from > 160) return null;
        string[] parts = drawing[from..to].Replace(" re ", " ", StringComparison.Ordinal).Split(' ');
        float[] n = [.. parts.Select(p => float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v) ? v : float.NaN)];
        if (n.Length != 8 || !n.All(float.IsFinite) || n[2] <= 0 || n[3] <= 0) return null;
        return (new FS_RECTF { Left = n[0], Bottom = n[1], Right = n[0] + n[2], Top = n[1] + n[3] }, Math.Clamp(n[4] - n[0], 0, 200));
    }

    /// <summary>
    /// Cambia el tamaño del cuadro rehaciendo su dibujo y anotando el nuevo tamaño de la letra. Con cambiar el recuadro, como en los demás comentarios, se ve
    /// igual, pero el estilo seguiría diciendo el tamaño anterior y al editarlo aquí o en Acrobat el texto saltaría a ese.
    /// </summary>
    /// <returns>Lo que tenía, para deshacer; null si no lo dibujó THOR y hay que moverlo como a los demás.</returns>
    private static OldBox? ResizeBox(IntPtr page, IntPtr annot, int index, FS_RECTF rect)
    {
        string drawing = Drawing(annot), style = ReadText(annot, "DA", 1024, out _);
        if (!IsOwnDrawing(drawing) || FPDFAnnot_GetRect(annot, out var old) == 0) return null;
        float size = ShownSize(style, drawing, old), oldArea = (old.Right - old.Left) * (old.Top - old.Bottom), area = (rect.Right - rect.Left) * (rect.Top - rect.Bottom);
        if (size <= 0 || oldArea <= 0 || area <= 0) return null;
        float factor = MathF.Sqrt(area / oldArea);
        if (Math.Abs(factor - 1) < 0.002f) return null; // solo se movió
        string contents = ReadText(annot, "Contents", int.MaxValue, out _);
        var before = new OldBox(index, old, Pack(drawing), contents, null, style, null);
        uint rgb = (uint)Math.Max(0, ReadColor(annot, FPDF_ANNOT_FREETEXT));
        var (fontKey, fontName) = StyleFont(style);
        size = Math.Clamp(size * factor, 1, 1000);
        Box box;
        if (Marked(drawing) is var (from, _)) box = Stretch(drawing, from, rect);
        else
        {
            // Sin su marco no se puede estirar, pero uno así solo tiene letras de la fuente estándar: se escribe de nuevo.
            using var letters = new BoxLetters(fontName, null);
            var frame = Frame.Over(page, rect);
            float width = frame.Sideways ? rect.Top - rect.Bottom : rect.Right - rect.Left;
            box = DrawBox(letters, contents, size, rgb, frame, width * 1.005f, pad: Pad * factor);
        }
        WriteBox(annot, box, contents, Style(fontKey, size, rgb));
        return before;
    }

    private static Box Stretch(string drawing, FS_RECTF from, FS_RECTF to)
    {
        float sx = (to.Right - to.Left) / (from.Right - from.Left), sy = (to.Top - to.Bottom) / (from.Top - from.Bottom);
        var (_, pad) = Marked(drawing)!.Value;
        var ops = new StringBuilder(drawing.Length);
        ops.Append(drawing, 0, drawing.IndexOf('\n', StringComparison.Ordinal) + 1);
        AppendFrame(ops, to, pad * MathF.Sqrt(sx * sy));
        bool x = true;
        int word = drawing.IndexOf(" re n\n", StringComparison.Ordinal) + 6;
        for (int i = word; i < drawing.Length; i++)
        {
            if (drawing[i] is not (' ' or '\n')) continue;
            if (float.TryParse(drawing.AsSpan(word, i - word), NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
            {
                ops.Append(Num(x ? to.Left + (v - from.Left) * sx : to.Bottom + (v - from.Bottom) * sy));
                x = !x;
            }
            else ops.Append(drawing, word, i - word);
            ops.Append(drawing[i]);
            word = i + 1;
        }
        return new Box(ops.ToString(), to);
    }

    private static void AppendFrame(StringBuilder ops, FS_RECTF r, float pad)
    {
        float w = r.Right - r.Left, h = r.Top - r.Bottom;
        ops.Append(string.Join(' ', new[] { r.Left, r.Bottom, w, h }.Select(Num))).Append(" re ");
        ops.Append(string.Join(' ', new[] { r.Left + pad, r.Bottom + pad, w - 2 * pad, h - 2 * pad }.Select(Num))).Append(" re n\n");
    }

    /// <summary>Lo que miden los contornos.</summary>
    private static (float W, float H) Extent(string drawing) => Bounds(drawing) is { } r ? (r.Right - r.Left, r.Top - r.Bottom) : (0, 0);

    /// <summary>Si los contornos están dentro del recuadro: el cuadro sigue donde se dibujó.</summary>
    private static bool Surrounds(FS_RECTF rect, string drawing) =>
        Bounds(drawing) is not { } r || (r.Left >= rect.Left - 1 && r.Right <= rect.Right + 1 && r.Bottom >= rect.Bottom - 1 && r.Top <= rect.Top + 1);

    private static FS_RECTF? Bounds(string drawing)
    {
        float l = float.MaxValue, b = float.MaxValue, r = float.MinValue, t = float.MinValue;
        bool x = true;
        var rest = drawing.AsSpan(drawing.IndexOf('\n', StringComparison.Ordinal) + 1);
        foreach (var range in rest.SplitAny(" \n"))
        {
            if (!float.TryParse(rest[range], NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) continue;
            if (x) (l, r) = (Math.Min(l, v), Math.Max(r, v));
            else (b, t) = (Math.Min(b, v), Math.Max(t, v));
            x = !x;
        }
        return r >= l && t >= b ? new FS_RECTF { Left = l, Right = r, Bottom = b, Top = t } : null;
    }

    [GeneratedRegex(@"/(\S+)\s+(\d*\.?\d+)\s+Tf", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex StyleParts();

    private static float StyleSize(string style)
    {
        var m = StyleParts().Match(style);
        return m.Success && float.TryParse(m.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float size) && float.IsFinite(size) ? size : 0;
    }

    [GeneratedRegex(@"(\d*\.?\d+)\s+(\d*\.?\d+)\s+(\d*\.?\d+)\s+rg", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex ColorParts();

    private static uint? StyleColor(string style)
    {
        var m = ColorParts().Match(style);
        if (!m.Success) return null;
        uint Part(int i) => (uint)Math.Clamp(MathF.Round(float.Parse(m.Groups[i].Value, NumberStyles.Float, CultureInfo.InvariantCulture) * 255), 0, 255);
        return (Part(1) << 16) | (Part(2) << 8) | Part(3);
    }

    private static string Style(string font, float size, uint rgb) =>
        $"/{font} {Num(size)} Tf {Num(((rgb >> 16) & 0xFF) / 255f)} {Num(((rgb >> 8) & 0xFF) / 255f)} {Num((rgb & 0xFF) / 255f)} rg";

    /// <summary>La fuente estándar más parecida a la del cuadro, con el nombre corto que usan todos los programas para ella.</summary>
    private static (string Key, string Name) StyleFont(string style)
    {
        string font = StyleParts().Match(style).Groups[1].Value;
        bool Has(string part) => font.Contains(part, StringComparison.OrdinalIgnoreCase);
        bool bold = Has("Bold") || font is "HeBo" or "TiBo" or "CoBo" or "HeBI" or "TiBI" or "CoBI", italic = Has("Italic") || Has("Oblique") || font is "HeOb" or "TiIt" or "CoOb" or "HeBI" or "TiBI" or "CoBI";
        int kind = (bold ? 1 : 0) + (italic ? 2 : 0);
        if (Has("Times") || font is "TiRo" or "TiBo" or "TiIt" or "TiBI")
        {
            return (new[] { "TiRo", "TiBo", "TiIt", "TiBI" }[kind], new[] { "Times-Roman", "Times-Bold", "Times-Italic", "Times-BoldItalic" }[kind]);
        }
        if (Has("Cour") || font is "CoBo" or "CoOb" or "CoBI")
        {
            return (new[] { "Cour", "CoBo", "CoOb", "CoBI" }[kind], new[] { "Courier", "Courier-Bold", "Courier-Oblique", "Courier-BoldOblique" }[kind]);
        }
        return (new[] { "Helv", "HeBo", "HeOb", "HeBI" }[kind], new[] { "Helvetica", "Helvetica-Bold", "Helvetica-Oblique", "Helvetica-BoldOblique" }[kind]);
    }

    // ---------------------------------------------------------------- Dibujar un cuadro

    private sealed record Box(string Drawing, FS_RECTF Rect);

    /// <summary>Esquina superior izquierda del cuadro y hacia dónde están la derecha y abajo, tal como se ve la página.</summary>
    private readonly record struct Frame((float X, float Y) Origin, (float X, float Y) Right, (float X, float Y) Down)
    {
        public bool Sideways => Math.Abs(Right.Y) > Math.Abs(Right.X);

        /// <summary>Punto local (x a la derecha, y hacia arriba desde la esquina) a la página.</summary>
        public (float X, float Y) Map(float x, float y) => (Origin.X + Right.X * x - Down.X * y, Origin.Y + Right.Y * x - Down.Y * y);

        public static Frame On(IntPtr page, (float X, float Y) origin)
        {
            var (right, down) = (FPDFPage_GetRotation(page) & 3) switch
            {
                1 => ((0f, 1f), (1f, 0f)),
                2 => ((-1f, 0f), (0f, 1f)),
                3 => ((0f, -1f), (-1f, 0f)),
                _ => ((1f, 0f), (0f, -1f)),
            };
            return new Frame(origin, right, down);
        }

        public static Frame Over(IntPtr page, FS_RECTF r) => On(page, (FPDFPage_GetRotation(page) & 3) switch
        {
            1 => (r.Left, r.Bottom),
            2 => (r.Right, r.Bottom),
            3 => (r.Right, r.Top),
            _ => (r.Left, r.Top),
        });

        /// <summary>Distancia, hacia la derecha, hasta el punto que está a esa parte del ancho de la página.</summary>
        public float To(IntPtr page, float across)
        {
            var edge = ToPage(page, across, 0.5f);
            return Right.X * (edge.X - Origin.X) + Right.Y * (edge.Y - Origin.Y);
        }
    }

    /// <summary>Reparte el texto en el ancho dado y dice cuánto ocupa con sus márgenes.</summary>
    private static (List<string> Lines, float Width, float Height) Arrange(BoxLetters letters, string text, float size, float width, float pad)
    {
        // Una centésima de holgura: el ancho guardado en el PDF viene redondeado y no debe partir la línea que antes cabía.
        var lines = Layout(text, Math.Max(size * 2, width - 2 * pad + 0.01f * size), c => letters.Width(c, size));
        return (lines, lines.Max(l => l.Sum(c => letters.Width(c, size))) + 2 * pad, lines.Count * size * RowHeight + 2 * pad);
    }

    /// <summary>Dibuja el texto repartido en el ancho dado. El cuadro mide lo que ocupa, o lo que se pida conservar si es más.</summary>
    private static Box DrawBox(BoxLetters letters, string text, float size, uint rgb, Frame frame, float width, float keepWidth = 0, float keepHeight = 0, float pad = Pad)
    {
        var (lines, boxW, boxH) = Arrange(letters, text, size, width, pad);
        if (lines.Count > 400) throw new EngineException(WorkerErrorCode.InvalidRequest, "El texto es demasiado largo para un cuadro.");
        var (a, b) = (frame.Map(0, 0), frame.Map(Math.Max(boxW, keepWidth), -Math.Max(boxH, keepHeight)));
        var rect = new FS_RECTF { Left = Math.Min(a.X, b.X), Right = Math.Max(a.X, b.X), Bottom = Math.Min(a.Y, b.Y), Top = Math.Max(a.Y, b.Y) };

        var ops = new StringBuilder();
        ops.Append(Num(((rgb >> 16) & 0xFF) / 255f)).Append(' ').Append(Num(((rgb >> 8) & 0xFF) / 255f)).Append(' ').Append(Num((rgb & 0xFF) / 255f)).Append(" rg\n");
        AppendFrame(ops, rect, pad);
        float baseline = -pad - size * 0.93f;
        foreach (string line in lines)
        {
            float x = pad;
            foreach (char c in line)
            {
                AppendGlyph(ops, letters.For(c), c, size, x, baseline, frame.Map);
                x += letters.Width(c, size);
            }
            baseline -= size * RowHeight;
        }
        ops.Append("f\n");
        return new Box(ops.ToString(), rect);
    }

    private static void WriteBox(IntPtr annot, Box box, string text, string style)
    {
        // El recuadro va antes que la apariencia: PDFium toma el recuadro como BBox de la apariencia.
        FPDFAnnot_SetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, null);
        var rect = box.Rect;
        FPDFAnnot_SetRect(annot, ref rect);
        FPDFAnnot_SetStringValue(annot, "Contents", text);
        FPDFAnnot_SetStringValue(annot, "DA", style);
        if (FPDFAnnot_SetAP(annot, FPDF_ANNOT_APPEARANCEMODE_NORMAL, box.Drawing) == 0)
        {
            throw new EngineException(WorkerErrorCode.PageError, "No se pudo dibujar el cuadro de texto.");
        }
    }

    /// <summary>
    /// De dónde sale el contorno de cada letra: la fuente estándar del cuadro y, para lo que esta no tiene, la de Windows que envió la ventana. Se cargan en un
    /// documento aparte que se descarta: cargarlas en el del usuario dejaría dentro la fuente entera sin que nada la use.
    /// </summary>
    private sealed class BoxLetters : IDisposable
    {
        private readonly IntPtr _holder, _main, _other;
        private readonly string _missing = "";
        private readonly Dictionary<char, float> _widths = [];

        public BoxLetters(string name, byte[]? fallback)
        {
            _holder = FPDF_CreateNewDocument();
            _main = _holder == IntPtr.Zero ? IntPtr.Zero : FPDFText_LoadStandardFont(_holder, name);
            if (_main == IntPtr.Zero)
            {
                Dispose();
                throw new EngineException(WorkerErrorCode.PageError, "No se pudo cargar la fuente del texto.");
            }
            if (fallback is not { Length: > 0 }) return;
            _other = FPDFText_LoadFont(_holder, fallback, (uint)fallback.Length, FPDF_FONT_TRUETYPE, 1);
            if (_other != IntPtr.Zero) _missing = Shape(_other, '\uFFFE');
        }

        private static string Shape(IntPtr font, char c)
        {
            var shape = new StringBuilder();
            AppendGlyph(shape, font, c, 100, 0, 0, (x, y) => (x, y));
            return shape.ToString();
        }

        public IntPtr For(char c) => StandardLetters.Has(c) || _other == IntPtr.Zero ? _main : _other;

        public float Width(char c, float size)
        {
            if (!_widths.TryGetValue(c, out float unit))
            {
                unit = FPDFFont_GetGlyphWidth(For(c), c, 100, out float w) != 0 && float.IsFinite(w) && w >= 0 ? w / 100 : 0;
                _widths[c] = unit;
            }
            return unit * size;
        }

        /// <summary>Si falta el dibujo de alguna letra, se dice cuáles y no se toca nada: un cuadro con letras en blanco sería perder texto.</summary>
        /// <param name="standard">Si para las letras corrientes sirve la fuente estándar; si no, todas tienen que estar en la de Windows.</param>
        public void Require(IEnumerable<char> text, bool standard = true)
        {
            var absent = new List<string>();
            foreach (var rune in string.Concat(text).EnumerateRunes())
            {
                string letter = rune.ToString();
                bool fine = rune.IsBmp && ((char)rune.Value is '\n' or '\r' or '\t' || (standard && StandardLetters.Has((char)rune.Value)) || char.IsWhiteSpace((char)rune.Value) ||
                    (_other != IntPtr.Zero && Shape(_other, (char)rune.Value) is { Length: > 0 } shape && shape != _missing));
                if (!fine && !absent.Contains(letter) && absent.Count < 12) absent.Add(letter);
            }
            if (absent.Count > 0)
            {
                throw new EngineException(WorkerErrorCode.InvalidRequest, $"No hay una fuente con estos caracteres: {string.Join(" ", absent)}");
            }
        }

        public void Dispose()
        {
            if (_other != IntPtr.Zero) FPDFFont_Close(_other);
            if (_main != IntPtr.Zero) FPDFFont_Close(_main);
            if (_holder != IntPtr.Zero) FPDF_CloseDocument(_holder);
        }
    }

    private static string Num(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Reparte el texto en líneas del ancho dado: corta entre palabras y, si una palabra no cabe, por letras.</summary>
    internal static List<string> Layout(string text, float maxWidth, Func<char, float> width)
    {
        var lines = new List<string>();
        string clean = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace('\t', ' ');
        foreach (string para in clean.Split('\n'))
        {
            var current = new StringBuilder();
            float currentWidth = 0;
            foreach (string word in para.Split(' '))
            {
                float wordWidth = word.Sum(width);
                float space = current.Length > 0 ? width(' ') : 0;
                if (current.Length > 0 && currentWidth + space + wordWidth > maxWidth)
                {
                    lines.Add(current.ToString());
                    current.Clear();
                    currentWidth = 0;
                    space = 0;
                }
                if (wordWidth > maxWidth)
                {
                    // Palabra más larga que la línea: se corta por letras.
                    foreach (char c in word)
                    {
                        float cw = width(c);
                        if (current.Length > 0 && currentWidth + cw > maxWidth)
                        {
                            lines.Add(current.ToString());
                            current.Clear();
                            currentWidth = 0;
                        }
                        current.Append(c);
                        currentWidth += cw;
                    }
                    continue;
                }
                if (space > 0) current.Append(' ');
                current.Append(word);
                currentWidth += space + wordWidth;
            }
            lines.Add(current.ToString());
        }
        while (lines.Count > 1 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    /// <summary>Añade el contorno de una letra (curvas de Bézier y rectas) a la apariencia.</summary>
    private static void AppendGlyph(StringBuilder ops, IntPtr font, char c, float size, float x0, float y0,
        Func<float, float, (float X, float Y)> map)
    {
        if (char.IsWhiteSpace(c)) return;
        IntPtr path = FPDFFont_GetGlyphPath(font, c, size);
        if (path == IntPtr.Zero) return;
        int count = FPDFGlyphPath_CountGlyphSegments(path);
        int pending = 0;
        for (int i = 0; i < count; i++)
        {
            IntPtr seg = FPDFGlyphPath_GetGlyphPathSegment(path, i);
            if (seg == IntPtr.Zero || FPDFPathSegment_GetPoint(seg, out float gx, out float gy) == 0) continue;
            // Los contornos vienen en unidades de 1 punto de letra: se escalan al tamaño pedido.
            var (px, py) = map(x0 + gx * size, y0 + gy * size);
            ops.Append(Num(px)).Append(' ').Append(Num(py));
            switch (FPDFPathSegment_GetType(seg))
            {
                case FPDF_SEGMENT_MOVETO:
                    ops.Append(" m\n");
                    pending = 0;
                    break;
                case FPDF_SEGMENT_BEZIERTO:
                    // Cada curva son tres puntos seguidos.
                    pending++;
                    ops.Append(pending == 3 ? " c\n" : " ");
                    if (pending == 3) pending = 0;
                    break;
                default:
                    ops.Append(" l\n");
                    pending = 0;
                    break;
            }
            if (pending == 0 && FPDFPathSegment_GetClose(seg) != 0) ops.Append("h\n");
        }
    }
}
