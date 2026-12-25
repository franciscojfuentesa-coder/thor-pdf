namespace ThorPdf.Core.Ipc;

/// <summary>Cómo es una letra: su fuente, sin el prefijo de las incompletas («ABCDEF+»), su estilo y su color.</summary>
public sealed record ContentStyle(string Font, bool Bold, bool Italic, int Rgb, bool Serif = false, bool Mono = false);

[Flags]
public enum ContentWordFlags : byte
{
    None = 0,

    /// <summary>Sigue a la palabra anterior sin espacio: solo cambió el estilo.</summary>
    Joined = 1,

    /// <summary>Texto que no se dibuja, como el que agrega el OCR detrás de la imagen de una página escaneada.</summary>
    Unseen = 2,

    /// <summary>El valor de un campo de formulario: no es parte del contenido de la página.</summary>
    Field = 4,
}

/// <summary>Una palabra tal como se ve, en puntos desde la esquina superior izquierda de la página. <paramref name="Angle"/>: grados en sentido antihorario.</summary>
public sealed record ContentWord(string Text, float X0, float Y0, float X1, float Y1, float Baseline, float Size, int Style, ContentWordFlags Flags = ContentWordFlags.None, int Angle = 0)
{
    public bool Joined => (Flags & ContentWordFlags.Joined) != 0;
    public bool Unseen => (Flags & ContentWordFlags.Unseen) != 0;
}

public enum ContentShapeKind : byte
{
    /// <summary>Una línea recta, horizontal o vertical.</summary>
    Rule = 0,

    /// <summary>Un rectángulo relleno: el fondo de una celda, de un título o de la página.</summary>
    Fill = 1,

    /// <summary>Cualquier otro dibujo: curvas, líneas inclinadas, degradados.</summary>
    Drawing = 2,

    /// <summary>Una imagen.</summary>
    Image = 3,

    /// <summary>Un sello, una firma dibujada, un cuadro de texto u otro comentario que se ve sobre la página.</summary>
    Overlay = 4,
}

/// <summary>Algo dibujado que no es texto, en puntos. <paramref name="Rgb"/> no vale para dibujos ni imágenes; <paramref name="Dpi"/>, solo para imágenes.</summary>
public sealed record ContentShape(ContentShapeKind Kind, float X0, float Y0, float X1, float Y1, int Rgb = 0, float Dpi = 0);

/// <summary>Un vínculo a una dirección. Los que abren programas u otros archivos no se entregan.</summary>
public sealed record ContentLink(float X0, float Y0, float X1, float Y1, string Uri);

/// <summary>
/// Lo que se ve en una página, para convertirla. <paramref name="Covered"/>: palabras que están en el archivo pero no se ven (tapadas, recortadas o fuera de la
/// página). No se entregan: quien las tapó no espera encontrarlas en un documento de Word.
/// </summary>
public sealed record PageContent(float Width, float Height, ContentStyle[] Styles, ContentWord[] Words, ContentShape[] Shapes, ContentLink[] Links, int Covered = 0, bool Truncated = false);

/// <summary>Dibujar una parte de la página (en 0..1), con o sin texto y sin fondo. Es lo que se ve: nada recortado ni tapado se recupera.</summary>
public sealed record RenderPartRequest(int PageIndex, float X0, float Y0, float X1, float Y1, int PixelWidth, int PixelHeight, bool WithText);

public static partial class MessageCodec
{
    public static byte[] Encode(PageContent m) => Write(1024 + m.Words.Length * 48 + m.Shapes.Length * 32, w =>
    {
        w.Write(m.Width); w.Write(m.Height); w.Write(m.Covered); w.Write(m.Truncated);
        w.Write(m.Styles.Length);
        foreach (var s in m.Styles)
        {
            WriteString(w, s.Font); w.Write(s.Rgb);
            w.Write((byte)((s.Bold ? 1 : 0) | (s.Italic ? 2 : 0) | (s.Serif ? 4 : 0) | (s.Mono ? 8 : 0)));
        }
        w.Write(m.Words.Length);
        foreach (var x in m.Words)
        {
            WriteString(w, x.Text);
            w.Write(x.X0); w.Write(x.Y0); w.Write(x.X1); w.Write(x.Y1); w.Write(x.Baseline); w.Write(x.Size); w.Write(x.Style); w.Write((byte)x.Flags); w.Write((short)x.Angle);
        }
        w.Write(m.Shapes.Length);
        foreach (var s in m.Shapes)
        {
            w.Write((byte)s.Kind); w.Write(s.X0); w.Write(s.Y0); w.Write(s.X1); w.Write(s.Y1); w.Write(s.Rgb); w.Write(s.Dpi);
        }
        w.Write(m.Links.Length);
        foreach (var l in m.Links)
        {
            w.Write(l.X0); w.Write(l.Y0); w.Write(l.X1); w.Write(l.Y1); WriteString(w, l.Uri);
        }
    });

    public static PageContent DecodePageContent(byte[] payload) => Read(payload, r =>
    {
        float width = r.ReadSingle(), height = r.ReadSingle();
        Require(float.IsFinite(width) && float.IsFinite(height) && width >= 1 && height >= 1 && width <= 20_000 && height <= 20_000, "Tamaño de página inválido.");
        int covered = r.ReadInt32();
        Require(covered >= 0, "Cantidad de palabras inválida.");
        bool truncated = r.ReadBoolean();

        var styles = new ContentStyle[Count(Limits.MaxContentStyles)];
        for (int i = 0; i < styles.Length; i++)
        {
            string font = ReadString(r, Limits.MaxFontNameChars);
            int rgb = r.ReadInt32();
            byte flags = r.ReadByte();
            Require(rgb is >= 0 and <= 0xFFFFFF && flags < 16, "Estilo inválido.");
            styles[i] = new ContentStyle(font, (flags & 1) != 0, (flags & 2) != 0, rgb, (flags & 4) != 0, (flags & 8) != 0);
        }
        var words = new ContentWord[Count(Limits.MaxLayoutWords)];
        for (int i = 0; i < words.Length; i++)
        {
            var x = new ContentWord(ReadString(r, Limits.MaxLayoutWordChars), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(),
                r.ReadInt32(), (ContentWordFlags)r.ReadByte(), r.ReadInt16());
            Require(x.Text.Length > 0 && Inside(x.X0, x.Y0, x.X1, x.Y1) && float.IsFinite(x.Baseline) && x.Baseline >= -height && x.Baseline <= 2 * height &&
                    float.IsFinite(x.Size) && x.Size > 0 && x.Size <= 2000 && x.Style >= 0 && x.Style < styles.Length && (byte)x.Flags < 8 && x.Angle is > -180 and <= 180, "Palabra inválida.");
            words[i] = x;
        }
        var shapes = new ContentShape[Count(Limits.MaxContentShapes)];
        for (int i = 0; i < shapes.Length; i++)
        {
            var s = new ContentShape((ContentShapeKind)r.ReadByte(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadInt32(), r.ReadSingle());
            Require(Enum.IsDefined(s.Kind) && Inside(s.X0, s.Y0, s.X1, s.Y1) && s.Rgb is >= 0 and <= 0xFFFFFF && float.IsFinite(s.Dpi) && s.Dpi >= 0, "Dibujo inválido.");
            shapes[i] = s;
        }
        var links = new ContentLink[Count(Limits.MaxLinksPerPage)];
        for (int i = 0; i < links.Length; i++)
        {
            links[i] = new ContentLink(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), ReadString(r, Limits.MaxUriChars));
            Require(Inside(links[i].X0, links[i].Y0, links[i].X1, links[i].Y1), "Vínculo inválido.");
        }
        return new PageContent(width, height, styles, words, shapes, links, covered, truncated);

        int Count(int max)
        {
            int n = r.ReadInt32();
            Require(n >= 0 && n <= max, "Demasiados elementos en la página.");
            return n;
        }
        bool Inside(float x0, float y0, float x1, float y1) =>
            float.IsFinite(x0) && float.IsFinite(y0) && float.IsFinite(x1) && float.IsFinite(y1) && x0 >= 0 && y0 >= 0 && x1 >= x0 && y1 >= y0 && x1 <= width + 1 && y1 <= height + 1;
    });

    public static byte[] Encode(RenderPartRequest m) => Write(w =>
    {
        w.Write(m.PageIndex); w.Write(m.X0); w.Write(m.Y0); w.Write(m.X1); w.Write(m.Y1); w.Write(m.PixelWidth); w.Write(m.PixelHeight); w.Write(m.WithText);
    });

    public static RenderPartRequest DecodeRenderPart(byte[] payload) => Read(payload, r =>
    {
        var m = new RenderPartRequest(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadInt32(), r.ReadInt32(), r.ReadBoolean());
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Índice de página fuera de rango.");
        Require(IsUnit(m.X0) && IsUnit(m.Y0) && IsUnit(m.X1) && IsUnit(m.Y1) && m.X1 > m.X0 && m.Y1 > m.Y0, "Zona inválida.");
        Require(IsValidBitmapSize(m.PixelWidth, m.PixelHeight), "Tamaño de mapa de bits fuera de rango.");
        // La página entera, a esa escala, se dibuja corrida: sus medidas tienen que caber en un entero.
        Require(m.PixelWidth / (double)(m.X1 - m.X0) < 200_000 && m.PixelHeight / (double)(m.Y1 - m.Y0) < 200_000, "Zona demasiado pequeña.");
        return m;
    });
}
