using System.Text;

namespace ThorPdf.Core.Ipc;

public sealed record OpenDocumentRequest(byte[] Data, string? Password);

public readonly record struct PageSize(float WidthPt, float HeightPt);

public sealed record DocumentInfo(int PageCount, PageSize[] Pages);

/// <summary>Rotación en cuartos de vuelta en sentido horario (0..3).</summary>
public sealed record RenderPageRequest(int PageIndex, int PixelWidth, int PixelHeight, int Rotation);

/// <summary>Mapa de bits BGRx de 32 bits, con stride = ancho * 4.</summary>
public sealed record PageBitmap(int Width, int Height, byte[] Pixels);

public sealed record ExtractTextRequest(int PageIndex);

public sealed record PageText(string Text);

public sealed record WorkerError(WorkerErrorCode Code, string Message);

public enum WorkerErrorCode
{
    Unknown = 0,
    InvalidRequest = 1,
    NoDocument = 2,
    FileCorrupt = 3,
    PasswordRequired = 4,
    UnsupportedSecurity = 5,
    PageError = 6,
    OutOfMemory = 7,
}

/// <summary>Saludo del trabajador: informa qué mitigaciones logró aplicar sobre sí mismo.</summary>
public sealed record WorkerHello(int ProtocolVersion, string[] AppliedMitigations, string[] FailedMitigations);

/// <summary>Resultado de la autoprueba del sandbox: cada línea es "PASA|FALLA: descripción".</summary>
public sealed record SelfTestResult(string[] Checks);

/// <summary>
/// Codificación binaria de los mensajes. Todo decodificador valida rangos y rechaza
/// bytes sobrantes: una carga que no encaja exactamente se considera hostil.
/// </summary>
public static class MessageCodec
{
    public const int ProtocolVersion = 1;

    // ---------- Codificación ----------

    public static byte[] Encode(OpenDocumentRequest m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return Write(w =>
        {
            w.Write(m.Data.Length);
            w.Write(m.Data);
            w.Write(m.Password is not null);
            if (m.Password is not null) WriteString(w, m.Password);
        });
    }

    public static byte[] Encode(DocumentInfo m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return Write(w =>
        {
            w.Write(m.PageCount);
            foreach (var p in m.Pages)
            {
                w.Write(p.WidthPt);
                w.Write(p.HeightPt);
            }
        });
    }

    public static byte[] Encode(RenderPageRequest m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return Write(w =>
        {
            w.Write(m.PageIndex);
            w.Write(m.PixelWidth);
            w.Write(m.PixelHeight);
            w.Write(m.Rotation);
        });
    }

    public static byte[] Encode(PageBitmap m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return Write(w =>
        {
            w.Write(m.Width);
            w.Write(m.Height);
            w.Write(m.Pixels);
        });
    }

    public static byte[] Encode(ExtractTextRequest m) => Write(w => w.Write(m.PageIndex));

    public static byte[] Encode(PageText m) => Write(w => WriteString(w, m.Text));

    public static byte[] Encode(WorkerError m) => Write(w =>
    {
        w.Write((int)m.Code);
        WriteString(w, Truncate(m.Message, Limits.MaxMessageChars));
    });

    public static byte[] Encode(WorkerHello m) => Write(w =>
    {
        w.Write(m.ProtocolVersion);
        WriteStrings(w, m.AppliedMitigations);
        WriteStrings(w, m.FailedMitigations);
    });

    public static byte[] Encode(SelfTestResult m) => Write(w => WriteStrings(w, m.Checks));

    // ---------- Decodificación ----------

    public static OpenDocumentRequest DecodeOpenDocument(byte[] payload) => Read(payload, r =>
    {
        int length = r.ReadInt32();
        Require(length > 0 && length <= Limits.MaxDocumentBytes, "Tamaño de documento fuera de rango.");
        Require(length <= r.BaseStream.Length - r.BaseStream.Position, "Documento truncado.");
        byte[] data = r.ReadBytes(length);
        string? password = null;
        if (r.ReadBoolean())
        {
            password = ReadString(r, Limits.MaxPasswordChars);
        }
        return new OpenDocumentRequest(data, password);
    });

    public static DocumentInfo DecodeDocumentInfo(byte[] payload) => Read(payload, r =>
    {
        int count = r.ReadInt32();
        Require(count >= 0 && count <= Limits.MaxPages, "Número de páginas fuera de rango.");
        Require((long)count * 8 == r.BaseStream.Length - r.BaseStream.Position, "Tabla de páginas con tamaño incorrecto.");
        var pages = new PageSize[count];
        for (int i = 0; i < count; i++)
        {
            float w = r.ReadSingle();
            float h = r.ReadSingle();
            Require(IsValidPageDimension(w) && IsValidPageDimension(h), $"Tamaño de la página {i + 1} inválido.");
            pages[i] = new PageSize(w, h);
        }
        return new DocumentInfo(count, pages);
    });

    public static RenderPageRequest DecodeRenderPage(byte[] payload) => Read(payload, r =>
    {
        var m = new RenderPageRequest(r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Índice de página fuera de rango.");
        Require(IsValidBitmapSize(m.PixelWidth, m.PixelHeight), "Tamaño de mapa de bits fuera de rango.");
        Require(m.Rotation is >= 0 and <= 3, "Rotación inválida.");
        return m;
    });

    /// <summary>Decodifica un mapa de bits y verifica que coincide con lo pedido.</summary>
    public static PageBitmap DecodePageBitmap(byte[] payload, RenderPageRequest expected) => Read(payload, r =>
    {
        ArgumentNullException.ThrowIfNull(expected);
        int width = r.ReadInt32();
        int height = r.ReadInt32();
        // Con rotación de 90/270 el trabajador intercambia ancho y alto.
        bool swapped = expected.Rotation % 2 == 1;
        int ew = swapped ? expected.PixelHeight : expected.PixelWidth;
        int eh = swapped ? expected.PixelWidth : expected.PixelHeight;
        Require(width == ew && height == eh, "El mapa de bits no tiene el tamaño solicitado.");
        long bytes = (long)width * height * 4;
        Require(bytes == r.BaseStream.Length - r.BaseStream.Position, "Datos de píxeles con tamaño incorrecto.");
        return new PageBitmap(width, height, r.ReadBytes((int)bytes));
    });

    public static ExtractTextRequest DecodeExtractText(byte[] payload) => Read(payload, r =>
    {
        var m = new ExtractTextRequest(r.ReadInt32());
        Require(m.PageIndex >= 0 && m.PageIndex < Limits.MaxPages, "Índice de página fuera de rango.");
        return m;
    });

    public static PageText DecodePageText(byte[] payload) => Read(payload, r => new PageText(ReadString(r, Limits.MaxPageTextChars)));

    public static WorkerError DecodeError(byte[] payload) => Read(payload, r =>
    {
        int code = r.ReadInt32();
        var c = Enum.IsDefined((WorkerErrorCode)code) ? (WorkerErrorCode)code : WorkerErrorCode.Unknown;
        return new WorkerError(c, ReadString(r, Limits.MaxMessageChars));
    });

    public static WorkerHello DecodeHello(byte[] payload) => Read(payload, r =>
    {
        int version = r.ReadInt32();
        Require(version == ProtocolVersion, $"Versión de protocolo incompatible: {version}.");
        return new WorkerHello(version, ReadStrings(r), ReadStrings(r));
    });

    public static SelfTestResult DecodeSelfTest(byte[] payload) => Read(payload, r => new SelfTestResult(ReadStrings(r)));

    public static void RequireEmpty(byte[] payload) => Require(payload.Length == 0, "Se esperaba un mensaje vacío.");

    // ---------- Utilidades ----------

    public static bool IsValidBitmapSize(int width, int height) =>
        width > 0 && height > 0 &&
        width <= Limits.MaxBitmapDimension && height <= Limits.MaxBitmapDimension &&
        (long)width * height <= Limits.MaxBitmapPixels;

    private static bool IsValidPageDimension(float v) => float.IsFinite(v) && v > 0 && v <= Limits.MaxPageSizePoints;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ProtocolException(message);
    }

    private static byte[] Write(Action<BinaryWriter> body)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            body(w);
        }
        return ms.ToArray();
    }

    private static T Read<T>(byte[] payload, Func<BinaryReader, T> body)
    {
        ArgumentNullException.ThrowIfNull(payload);
        using var ms = new MemoryStream(payload, writable: false);
        using var r = new BinaryReader(ms, Encoding.UTF8);
        T result;
        try
        {
            result = body(r);
        }
        catch (EndOfStreamException)
        {
            throw new ProtocolException("Mensaje truncado.");
        }
        catch (DecoderFallbackException)
        {
            throw new ProtocolException("Texto con codificación inválida.");
        }
        Require(ms.Position == ms.Length, "Bytes sobrantes al final del mensaje.");
        return result;
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static void WriteString(BinaryWriter w, string s)
    {
        byte[] bytes = StrictUtf8.GetBytes(s);
        w.Write(bytes.Length);
        w.Write(bytes);
    }

    private static string ReadString(BinaryReader r, int maxChars)
    {
        int byteLength = r.ReadInt32();
        // UTF-8 usa como máximo 3 bytes por carácter UTF-16.
        Require(byteLength >= 0 && (long)byteLength <= (long)maxChars * 3, "Texto demasiado largo.");
        Require(byteLength <= r.BaseStream.Length - r.BaseStream.Position, "Texto truncado.");
        string s = StrictUtf8.GetString(r.ReadBytes(byteLength));
        Require(s.Length <= maxChars, "Texto demasiado largo.");
        return s;
    }

    private const int MaxListItems = 256;

    private static void WriteStrings(BinaryWriter w, string[] items)
    {
        w.Write(items.Length);
        foreach (var s in items) WriteString(w, Truncate(s, Limits.MaxMessageChars));
    }

    private static string[] ReadStrings(BinaryReader r)
    {
        int count = r.ReadInt32();
        Require(count >= 0 && count <= MaxListItems, "Lista demasiado larga.");
        var items = new string[count];
        for (int i = 0; i < count; i++) items[i] = ReadString(r, Limits.MaxMessageChars);
        return items;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
