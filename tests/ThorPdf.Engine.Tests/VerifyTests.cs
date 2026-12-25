using System.Security.Cryptography;
using System.Text;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>
/// Antes de reemplazar el original se comprueba el archivo escrito: lo correcto pasa siempre y lo dañado no pasa nunca.
/// </summary>
public class VerifyTests
{
    private static byte[] Pdf(int pages = 3) => MiniPdf.Build(
    [
        MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
        MiniPdf.Obj($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(i => $"{4 + i * 2} 0 R"))}] >>"),
        MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
        .. Enumerable.Range(0, pages).SelectMany(i => new[]
        {
            MiniPdf.Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {5 + i * 2} 0 R >>"),
            MiniPdf.Stream("", $"BT /F1 14 Tf 72 700 Td (Texto de la pagina {i + 1}) Tj ET"),
        }),
    ]);

    /// <summary>Escribe esos bytes en un archivo y le pide al motor que lo compruebe.</summary>
    /// <returns>El motivo si no pasó, o null.</returns>
    private static string? Check(PdfEngine engine, byte[] written, long? length = null)
    {
        string path = Path.Combine(Path.GetTempPath(), $"thor-comprobar-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, written);
        try
        {
            var file = File.OpenHandle(path);
            long raw = file.DangerousGetHandle();
            file.SetHandleAsInvalid(); // lo cierra el motor
            engine.VerifyFile(new OpenFileHandleRequest(raw, length ?? written.Length, null));
            return null;
        }
        catch (EngineException ex)
        {
            Assert.Equal(WorkerErrorCode.VerificationFailed, ex.Code);
            return ex.Message;
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static PdfEngine Open(byte[] pdf, string? password = null)
    {
        var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, password));
        return engine;
    }

    private static void Edit(PdfEngine engine)
    {
        engine.AddNote(new AddNoteRequest(0, 100, 100, 0xFFE600, "Nota: ñandú y 漢字"));
        var block = engine.GetTextBlocks(1).Single(b => b.Text.Contains("pagina 2", StringComparison.Ordinal));
        engine.ReplaceTextBlock(new ReplaceTextRequest(1, block.Id, block.Text, "Texto corregido"));
        engine.RotatePage(new RotatePageRequest(2, 1));
    }

    [Fact]
    public void WhatWasSaved_Passes_AlsoIfTheDocumentKeepsChanging()
    {
        using var engine = Open(Pdf());
        Assert.Null(Check(engine, engine.SaveWithChanges()));
        Edit(engine);
        byte[] saved = engine.SaveWithChanges();
        Assert.Null(Check(engine, saved));
        engine.AddNote(new AddNoteRequest(0, 200, 200, 0xFFE600, "Otra, después de guardar"));
        Assert.Null(Check(engine, saved));
        // Guardar otra vez, con más cambios, también.
        Assert.Null(Check(engine, engine.SaveWithChanges()));
    }

    [Fact]
    public void FormsAndPasswords_Pass()
    {
        using (var form = Open(MiniPdf.FormDocument()))
        {
            form.SetFormField(new SetFormFieldRequest(0, 0, FormFieldAction.SetText, "Ana Núñez", false, 0));
            byte[] saved = form.SaveWithChanges();
            Assert.Null(Check(form, saved));
            // El mismo formulario con otro valor, no.
            form.SetFormField(new SetFormFieldRequest(0, 0, FormFieldAction.SetText, "Otra persona", false, 0));
            _ = form.SaveWithChanges();
            Assert.Contains("datos del formulario", Check(form, saved), StringComparison.Ordinal);
        }
        byte[] locked;
        using (var plain = Open(Pdf()))
        {
            locked = plain.Protect(new ProtectRequest("clave", "", true, true, true, true, true, true));
            plain.ExpectCopy(encrypted: true, needsPassword: true);
            Assert.Null(Check(plain, locked));
            Assert.Contains("sin contraseña", Check(plain, Pdf()), StringComparison.Ordinal);
        }
        using var again = Open(locked, "clave");
        again.AddNote(new AddNoteRequest(0, 100, 100, 0xFFE600, "Nota en un documento con contraseña"));
        byte[] changed = again.SaveWithChanges();
        Assert.Null(Check(again, changed));
        changed[locked.Length / 2] ^= 1;
        Assert.Contains("original no quedó intacto", Check(again, changed), StringComparison.Ordinal);
    }

    [Fact]
    public void ADamagedFile_NeverPasses()
    {
        byte[] pdf = Pdf();
        using var engine = Open(pdf);
        Edit(engine);
        byte[] saved = engine.SaveWithChanges();
        Assert.True(saved.AsSpan().StartsWith(pdf)); // incremental

        Assert.Contains("tamaño esperado", Check(engine, saved[..^10], saved.Length), StringComparison.Ordinal);
        Assert.NotNull(Check(engine, saved[..(pdf.Length - 50)])); // cortado
        Assert.NotNull(Check(engine, new byte[saved.Length]));     // el tamaño está, el contenido no (corte de luz)
        Assert.NotNull(Check(engine, pdf));                        // entero y sano, pero sin los cambios
        byte[] other = (byte[])saved.Clone();
        other[pdf.Length / 2] ^= 1;
        Assert.Contains("original no quedó intacto", Check(engine, other), StringComparison.Ordinal);

        // La parte agregada, vacía: es lo que queda si Windows no alcanzó a escribir el final.
        byte[] hole = (byte[])saved.Clone();
        Array.Clear(hole, pdf.Length, saved.Length - pdf.Length);
        Assert.NotNull(Check(engine, hole));

        // Una letra de la nota cambiada en la parte agregada: abre bien y tiene todas las páginas.
        int note = saved.AsSpan(pdf.Length).IndexOf(Encoding.BigEndianUnicode.GetBytes("Nota")) is var at and >= 0 ? pdf.Length + at + 1 : -1;
        if (note < 0) note = pdf.Length + saved.AsSpan(pdf.Length).IndexOf("/Contents"u8) + 16;
        byte[] letter = (byte[])saved.Clone();
        letter[note] = letter[note] == (byte)'5' ? (byte)'6' : (byte)'5';
        Assert.NotNull(Check(engine, letter));
    }

    [Fact]
    public void AMissingPage_ADifferentDocument_AndALostProtection_DoNotPass()
    {
        using var engine = Open(Pdf());
        engine.ExpectCopy(3);
        Assert.Null(Check(engine, Pdf()));
        Assert.Contains("todas las páginas", Check(engine, Pdf(2)), StringComparison.Ordinal);
        engine.ExpectCopy(encrypted: true);
        Assert.Contains("protección", Check(engine, Pdf()), StringComparison.Ordinal);
        byte[] broken = Pdf();
        int xref = broken.AsSpan().LastIndexOf("startxref"u8);
        "startxref\n00001"u8.CopyTo(broken.AsSpan(xref));
        engine.ExpectCopy(3);
        Assert.Contains("estructura", Check(engine, broken), StringComparison.Ordinal);
    }

    [Fact]
    public void ReadsTheOriginalFromTheDisk_WhenTheDocumentWasOpenedThatWay()
    {
        byte[] pdf = Pdf(40);
        string path = Path.Combine(Path.GetTempPath(), $"thor-original-{Guid.NewGuid():N}.pdf");
        File.WriteAllBytes(path, pdf);
        try
        {
            using var engine = new PdfEngine();
            var file = File.OpenHandle(path);
            long raw = file.DangerousGetHandle();
            file.SetHandleAsInvalid();
            engine.OpenFile(new OpenFileHandleRequest(raw, pdf.Length, null));
            Edit(engine);
            byte[] saved = engine.SaveWithChanges();
            Assert.Null(Check(engine, saved));
            saved[pdf.Length - 200] ^= 1;
            Assert.Contains("original no quedó intacto", Check(engine, saved), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Un solo bit cambiado en lo que se agregó, en cualquier parte: por dentro muchas veces no se nota, y con contraseña para abrir
    /// casi nunca. La huella lo ve siempre, y no hace falta conservar la contraseña.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("clave")]
    public void OneBitChanged_IsAlwaysSeen(string? password)
    {
        byte[] pdf = Pdf();
        if (password is not null)
        {
            using var plain = Open(pdf);
            pdf = plain.Protect(new ProtectRequest(password, "", true, true, true, true, true, true));
        }
        using var engine = Open(pdf, password);
        engine.AddNote(new AddNoteRequest(0, 100, 100, 0xFFE600, "Nota: ñandú y 漢字"));
        byte[] saved = engine.SaveWithChanges();
        engine.Seal(SHA256.HashData(saved));
        Assert.Null(Check(engine, saved));
        for (int i = 0; i < 60; i++)
        {
            int at = pdf.Length + (int)((long)(saved.Length - pdf.Length) * i / 60);
            saved[at] ^= 1;
            Assert.NotNull(Check(engine, saved));
            saved[at] ^= 1;
        }
        Assert.Null(Check(engine, saved));
    }

    /// <summary>Con más de 200 páginas cambiadas solo se comparan por dentro las primeras: las demás las cubre la huella.</summary>
    [Fact]
    public void AChangeInAPageThatIsNotCompared_IsSeen()
    {
        byte[] pdf = Pdf(260);
        using var engine = Open(pdf);
        for (int page = 0; page < 260; page++) engine.AddNote(new AddNoteRequest(page, 100, 100, 0xFFE600, $"Nota de la hoja {page + 1:000}"));
        byte[] saved = engine.SaveWithChanges();
        byte[] text = Encoding.ASCII.GetBytes("hoja 250");
        int at = saved.AsSpan().LastIndexOf(text);
        Assert.True(at > pdf.Length);
        saved[at + 7] = (byte)'9';
        Assert.Null(Check(engine, saved)); // sin huella no se nota
        saved[at + 7] = (byte)'0';
        engine.Seal(SHA256.HashData(saved));
        Assert.Null(Check(engine, saved));
        saved[at + 7] = (byte)'9';
        Assert.Contains("no es lo que se generó", Check(engine, saved), StringComparison.Ordinal);
    }

    /// <summary>La huella es de un archivo: el siguiente que se genera no hereda la del anterior.</summary>
    [Fact]
    public void TheSeal_IsNotInherited()
    {
        using var engine = Open(Pdf());
        engine.Seal(new byte[32]); // sin nada generado no hay qué anotar
        Edit(engine);
        byte[] first = engine.SaveWithChanges();
        engine.Seal(SHA256.HashData(first));
        engine.AddNote(new AddNoteRequest(0, 200, 200, 0xFFE600, "Otra"));
        byte[] second = engine.SaveWithChanges();
        Assert.Null(Check(engine, second));
        engine.Seal(SHA256.HashData(second));
        Assert.Null(Check(engine, second));
        Assert.NotNull(Check(engine, first));
    }

    /// <summary>Al dividir por tamaño o buscar un peso, se guarda el mejor intento, que puede no ser el último.</summary>
    [Fact]
    public void AnEarlierCopy_IsAccepted_ButADamagedOneIsNot()
    {
        using var engine = Open(Pdf());
        byte[] Build(params int[] pages)
        {
            byte[] pdf = engine.BuildDocument(new BuildDocumentRequest([.. pages.Select(p => new PagePick(0, p, 0))]));
            engine.Seal(SHA256.HashData(pdf));
            return pdf;
        }
        byte[] first = Build(0, 1), second = Build(0, 1, 2), last = Build(2);
        Assert.Null(Check(engine, first));
        Assert.Null(Check(engine, second));
        Assert.Null(Check(engine, last));

        byte[] damaged = [.. first];
        damaged[first.Length / 2] ^= 1;
        Assert.NotNull(Check(engine, damaged));

        // Al guardar el documento abierto no vale ninguna copia anterior.
        Edit(engine);
        byte[] saved = engine.SaveWithChanges();
        engine.Seal(SHA256.HashData(saved));
        Assert.NotNull(Check(engine, first));
        Assert.Null(Check(engine, saved));
    }
}
