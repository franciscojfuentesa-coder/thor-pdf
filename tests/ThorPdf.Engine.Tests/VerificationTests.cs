using System.Text;
using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>
/// El informe solo dice «no se encontró» si se revisó todo. Si quedó algo sin mirar es parcial, y si quedaron restos, fallida: en esos dos
/// casos ninguna nota puede sonar a garantía.
/// </summary>
public sealed class VerificationTests
{
    private const string Secret = "SECRETO-FICTICIO-717";

    /// <summary>Una página con texto. <paramref name="catalog"/> y <paramref name="page"/> agregan claves; los objetos extra parten en el 7.</summary>
    private static byte[] Doc(string catalog = "", string page = "", params byte[][] extra) => MiniPdf.Build(
    [
        MiniPdf.Obj($"<< /Type /Catalog /Pages 2 0 R {catalog} >>"),
        MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>"),
        MiniPdf.Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 6 0 R >> >> /Contents 5 0 R {page} >>"),
        MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>"),
        MiniPdf.Stream("", "BT /F1 18 Tf 60 700 Td (Cuenta 12345678) Tj ET"),
        MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
        .. extra,
    ]);

    private static ProcessedDocument Clean(byte[] pdf, int? limit = null)
    {
        using var e = limit is { } n ? new PdfEngine { ScanLimit = n } : new PdfEngine();
        e.Open(new OpenDocumentRequest(pdf, null));
        return e.Sanitize(new SanitizeRequest(RemoveComments: false, KeepOutline: true));
    }

    private static ProcessedDocument Redact(byte[] pdf, int? limit = null)
    {
        using var e = limit is { } n ? new PdfEngine { ScanLimit = n } : new PdfEngine();
        e.Open(new OpenDocumentRequest(pdf, null));
        return e.Redact(new RedactRequest([new RedactArea(0, 0.05f, 0.1f, 0.9f, 0.25f)]));
    }

    private static string[] In(ProcessedDocument d, NoteSection section) => [.. d.Notes.Where((_, i) => d.Sections[i] == section)];

    private static void NoGuarantee(ProcessedDocument d)
    {
        Assert.NotEmpty(In(d, NoteSection.Attention));
        Assert.Empty(In(d, NoteSection.Checked));
        Assert.DoesNotContain(d.Notes, n => n.Contains("no se encontró", StringComparison.Ordinal) || n.StartsWith("Verificación:", StringComparison.Ordinal) || n.StartsWith("Verificación del resultado", StringComparison.Ordinal)
                                            || n.Contains("también los de imágenes", StringComparison.Ordinal));
        // Lo mismo que hará la ventana al recibirlo: un informe contradictorio no pasaría.
        Assert.Equal(d.Verification, MessageCodec.DecodeProcessedDocument(MessageCodec.Encode(d)).Verification);
    }

    [Fact]
    public void AFullInspection_IsComplete()
    {
        foreach (byte[] pdf in new[] { Doc(), MiniPdf.SecretDocument(), MiniPdf.FormDocument(), ThorPdf.Core.Pdf.TestDocument.Build(3) })
        {
            var clean = Clean(pdf);
            Assert.Equal(Verification.Complete, clean.Verification);
            Assert.Single(In(clean, NoteSection.Checked));
            Assert.Empty(In(clean, NoteSection.Attention));
        }
    }

    /// <summary>Con más objetos que el tope, los últimos no se limpian ni se miran: el dato sigue ahí y el informe no puede negarlo.</summary>
    [Fact]
    public void AnUnfinishedInspection_IsPartial_AndPromisesNothing()
    {
        byte[] pdf = Doc("/Metadata 7 0 R", "/Resources << /XObject << /Im 8 0 R >> >>", MiniPdf.Stream("/Type /Metadata /Subtype /XML", "<x/>"),
            MiniPdf.Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceRGB /Metadata 9 0 R", "abc"),
            MiniPdf.Stream("/Type /Metadata /Subtype /XML", $"<x>{Secret}</x>"));
        var partial = Clean(pdf, limit: 2);
        Assert.True(QpdfDump.Contains(partial.Pdf, Secret));
        Assert.Equal(Verification.Partial, partial.Verification);
        NoGuarantee(partial);
        Assert.Contains(In(partial, NoteSection.NotReviewed), n => n.Contains("no se revisaron todos", StringComparison.Ordinal));
        Assert.Contains("Los metadatos XMP que se encontraron.", In(partial, NoteSection.Removed));

        using (var e = new PdfEngine { ScanLimit = 2 })
        {
            e.Open(new OpenDocumentRequest(pdf, null));
            Assert.True(e.InspectHidden().Incomplete);
        }

        var full = Clean(pdf);
        Assert.False(QpdfDump.Contains(full.Pdf, Secret));
        Assert.Equal(Verification.Complete, full.Verification);
    }

    /// <summary>Lo que la limpieza no sabe quitar se encuentra igual, aunque vaya dentro de otro objeto.</summary>
    [Theory]
    [InlineData("/Annots [<< /Type /Annot /Subtype /RichMedia /Rect [0 0 9 9] /RichMediaContent << /Assets << /Names [(v) << /Type /Filespec /EF << /F 7 0 R >> >>] >> >> >>]", "adjuntos")]
    [InlineData("/Annots [<< /Type /Annot /Subtype /Screen /Rect [0 0 9 9] /MK << /X << /S /Rendition /JS (app.alert(1)) >> >> >>]", "scripts")]
    [InlineData("/Group << /S /Transparency /Metadata 7 0 R >>", "metadatos XMP")]
    public void WhatRemains_IsAFailedVerification(string page, string what)
    {
        var clean = Clean(Doc("", page, MiniPdf.Stream("/Type /Metadata /Subtype /XML", Secret)));
        Assert.Equal(Verification.Failed, clean.Verification);
        NoGuarantee(clean);
        Assert.Contains(In(clean, NoteSection.Attention), n => n.Contains(what, StringComparison.Ordinal));
    }

    /// <summary>Un recurso de la página puede llamarse igual que lo que se busca: no es un resto ni se debe quitar.</summary>
    [Fact]
    public void ResourcesWithTheSameName_AreNotRemains()
    {
        byte[] pdf = Doc("", "/Group << /S /Transparency /Font << /EF 6 0 R /JS 6 0 R >> /XObject << /Metadata 7 0 R >> >>",
            MiniPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 9 9]", Secret));
        var clean = Clean(pdf);
        Assert.Equal(Verification.Complete, clean.Verification);
        Assert.True(QpdfDump.Contains(clean.Pdf, Secret));
    }

    /// <summary>El clip con un archivo se quita del todo, aunque su ventana emergente y una respuesta apunten a él.</summary>
    [Fact]
    public void AnAttachmentIcon_LeavesNoFileBehind()
    {
        byte[] pdf = Doc("", "/Annots [7 0 R 8 0 R 9 0 R]",
            MiniPdf.Obj("<< /Type /Annot /Subtype /FileAttachment /Rect [0 0 9 9] /Popup 8 0 R /FS << /Type /Filespec /F (a.txt) /EF << /F 10 0 R >> >> >>"),
            MiniPdf.Obj("<< /Type /Annot /Subtype /Popup /Rect [0 0 9 9] /Parent 7 0 R >>"),
            MiniPdf.Obj("<< /Type /Annot /Subtype /Text /Rect [0 0 9 9] /Contents (Respuesta) /IRT 7 0 R >>"),
            MiniPdf.Stream("/Type /EmbeddedFile", Secret));
        var clean = Clean(pdf);
        QpdfDump.AssertAbsent(clean.Pdf, Secret);
        Assert.True(QpdfDump.Contains(clean.Pdf, "(Respuesta)"));
        Assert.Equal(Verification.Complete, clean.Verification);
        Assert.Contains("Archivos adjuntos: 1.", In(clean, NoteSection.Removed));
    }

    /// <summary>Un script puede ir en una entrada del índice o detrás de un enlace permitido.</summary>
    [Fact]
    public void ScriptsBehindTheOutlineOrALink_AreRemoved()
    {
        byte[] pdf = Doc("/Outlines 7 0 R", $"/Annots [<< /Type /Annot /Subtype /Link /Rect [0 0 9 9] /A << /S /URI /URI (https://example.org) /Next << /S /JavaScript /JS ({Secret}) >> >> >>]",
            MiniPdf.Obj("<< /Type /Outlines /First 8 0 R /Last 8 0 R /Count 1 >>"),
            MiniPdf.Obj($"<< /Title (Uno) /Parent 7 0 R /A << /S /JavaScript /JS ({Secret}) >> >>"));
        var clean = Clean(pdf);
        QpdfDump.AssertAbsent(clean.Pdf, Secret);
        Assert.True(QpdfDump.Contains(clean.Pdf, "https://example.org"));
        Assert.True(QpdfDump.Contains(clean.Pdf, "(Uno)"));
        Assert.Equal(Verification.Complete, clean.Verification);
        Assert.Contains("Los scripts y las acciones automáticas.", In(clean, NoteSection.Removed));
    }

    [Fact]
    public void Redaction_SaysCompleteOnlyWhenItLookedEverywhere()
    {
        var complete = Redact(Doc());
        Assert.Equal(Verification.Complete, complete.Verification);
        Assert.Single(In(complete, NoteSection.Checked));
        Assert.Empty(In(complete, NoteSection.Attention));

        var unfinished = Redact(Doc(), limit: 2);
        Assert.Equal(Verification.Partial, unfinished.Verification);
        NoGuarantee(unfinished);

        // Un adjunto puede repetir lo ocultado y no se busca dentro.
        var attached = Redact(Doc("/AF [7 0 R]", "", MiniPdf.Obj("<< /Type /Filespec /F (a.txt) /EF << /F 8 0 R >> >>"), MiniPdf.Stream("/Type /EmbeddedFile", "Cuenta 12345678")));
        Assert.Equal(Verification.Partial, attached.Verification);
        NoGuarantee(attached);

        // El mismo dato en un comentario de otra parte.
        var repeated = Redact(Doc("/Outlines 7 0 R", "", MiniPdf.Obj("<< /Type /Outlines /First 8 0 R /Last 8 0 R /Count 1 >>"), MiniPdf.Obj("<< /Title (Cuenta 12345678) /Parent 7 0 R >>")));
        Assert.Equal(Verification.Failed, repeated.Verification);
        NoGuarantee(repeated);
    }
}
