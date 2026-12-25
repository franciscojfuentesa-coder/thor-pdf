using System.Text;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>
/// Lo que un documento nuevo no conserva se detecta antes de crearlo, y la limpieza llega a los adjuntos y metadatos que no están en los
/// lugares habituales.
/// </summary>
public sealed class LossesTests
{
    private const string Invoice = "FACTURA-FICTICIA-808", Photo = "GPS-FICTICIO-606";

    /// <summary>
    /// Dos páginas. La 1 tiene un enlace a la 2 y otro a una web; la 2, una capa oculta. Adjunto solo en /AF (como una factura
    /// electrónica) y una imagen con metadatos propios.
    /// </summary>
    private static byte[] Rich(string baseState = "", string layers = "/OFF [10 0 R]") => MiniPdf.Build(
    [
        MiniPdf.Obj($"<< /Type /Catalog /Pages 2 0 R /AF [8 0 R] /StructTreeRoot 13 0 R /OCProperties << /OCGs [10 0 R] /D << {baseState} {layers} >> >> >>"),
        MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 >>"),
        MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Im 11 0 R >> >> /Contents 5 0 R /Annots [6 0 R 7 0 R] >>"),
        MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Properties << /oc 10 0 R >> >> /Contents 5 0 R >>"),
        MiniPdf.Stream("", "q 10 0 0 10 50 50 cm Q"),
        MiniPdf.Obj("<< /Type /Annot /Subtype /Link /Rect [0 0 50 50] /A << /S /GoTo /D [4 0 R /Fit] >> >>"),
        MiniPdf.Obj("<< /Type /Annot /Subtype /Link /Rect [0 60 50 90] /A << /S /URI /URI (https://example.org) >> >>"),
        MiniPdf.Obj("<< /Type /Filespec /F (factura.xml) /AFRelationship /Data /EF << /F 9 0 R >> >>"),
        MiniPdf.Stream("/Type /EmbeddedFile", Invoice),
        MiniPdf.Obj("<< /Type /OCG /Name (Oculta) >>"),
        MiniPdf.Stream("/Type /XObject /Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceRGB /Metadata 12 0 R", "abc"),
        MiniPdf.Stream("/Type /Metadata /Subtype /XML", $"<x>{Photo}</x>"),
        MiniPdf.Obj("<< /Type /StructTreeRoot >>"),
    ]);

    private static PagePick[] Pages(int source, params int[] pages) => [.. pages.Select(p => new PagePick(source, p, 0))];

    private static DocumentLosses Losses(byte[] pdf, params PagePick[] pages)
    {
        using var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(pdf, null));
        return e.InspectLosses(new BuildDocumentRequest(pages));
    }

    [Fact]
    public void OnlyWhatTheChosenPagesHave_IsReported()
    {
        Assert.Equal(new DocumentLosses(1, 1, HiddenLayers: true, Tagged: true), Losses(Rich(), Pages(0, 0, 1)));
        Assert.Equal(new DocumentLosses(1, 1, HiddenLayers: false, Tagged: true), Losses(Rich(), Pages(0, 0)));
        Assert.Equal(new DocumentLosses(1, 0, HiddenLayers: true, Tagged: true), Losses(Rich(), Pages(0, 1)));
        // Un PDF corriente no tiene nada que perder: no debe aparecer ningún aviso.
        Assert.Equal(new DocumentLosses(), Losses(ThorPdf.Core.Pdf.TestDocument.Build(3), Pages(0, 0, 1, 2)));
    }

    [Theory]
    [InlineData("", "", false)]                                  // hay capas, pero ninguna oculta
    [InlineData("/BaseState /OFF", "", true)]                    // todas parten apagadas
    [InlineData("/BaseState /OFF", "/ON [10 0 R]", false)]
    public void VisibleLayers_AreNotALoss(string baseState, string layers, bool hidden) =>
        Assert.Equal(hidden, Losses(Rich(baseState, layers), Pages(0, 1)).HiddenLayers);

    /// <summary>La razón del aviso: PDFium no copia el estado de las capas ni el destino de los enlaces.</summary>
    [Fact]
    public void ANewDocument_ReallyLosesThem()
    {
        using var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(Rich(), null));
        string built = Encoding.Latin1.GetString(QpdfDump.Uncompressed(e.BuildDocument(new BuildDocumentRequest(Pages(0, 0, 1))), null));
        Assert.DoesNotContain("/OCProperties", built, StringComparison.Ordinal);
        Assert.DoesNotContain("/Fit", built, StringComparison.Ordinal);
        Assert.DoesNotContain(Invoice, built, StringComparison.Ordinal);
        Assert.Contains("https://example.org", built, StringComparison.Ordinal); // los enlaces a la web sí siguen
    }

    [Fact]
    public void AddedFiles_AreLookedAtToo_AndNothingChanges()
    {
        using var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(MiniPdf.FormDocument(), null));
        var source = e.LoadSource(new OpenDocumentRequest(Rich(), null));
        Assert.Equal(new DocumentLosses(1, 1, true, true), e.InspectLosses(new BuildDocumentRequest([.. Pages(0, 0), .. Pages(source.SourceId, 0, 1)])));
        // Mirar no gasta lo cargado ni impide guardar después.
        Assert.StartsWith("%PDF", Encoding.Latin1.GetString(e.BuildDocument(new BuildDocumentRequest([.. Pages(0, 0), .. Pages(source.SourceId, 1)])), 0, 4), StringComparison.Ordinal);
        Assert.Throws<EngineException>(() => e.InspectLosses(new BuildDocumentRequest(Pages(5, 0))));
    }

    [Fact]
    public void AProtectedDocument_IsInspectedToo()
    {
        byte[] locked;
        using (var e = new PdfEngine())
        {
            e.Open(new OpenDocumentRequest(Rich(), null));
            locked = e.Protect(new ProtectRequest("abrir", "permisos", true, true, true, true, true, true));
        }
        using var open = new PdfEngine();
        open.Open(new OpenDocumentRequest(locked, "abrir"));
        Assert.Equal(new DocumentLosses(1, 1, true, true), open.InspectLosses(new BuildDocumentRequest(Pages(0, 0, 1))));
    }

    [Fact]
    public void Sanitize_ReachesAttachmentsAndMetadata_OutsideTheUsualPlaces()
    {
        using var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(Rich(), null));
        var report = e.InspectHidden();
        Assert.Equal((1, true), (report.Attachments, report.HasXmp));
        var clean = e.Sanitize(new SanitizeRequest(RemoveComments: false, KeepOutline: true));
        QpdfDump.AssertAbsent(clean.Pdf, Invoice);
        QpdfDump.AssertAbsent(clean.Pdf, Photo);
        Assert.Equal(clean.Notes.Length, clean.Sections.Length);
        string[] In(NoteSection section) => [.. clean.Notes.Where((_, i) => clean.Sections[i] == section)];
        Assert.Contains("Archivos adjuntos: 1.", In(NoteSection.Removed));
        Assert.Contains(In(NoteSection.Kept), n => n.Contains("capa(s)", StringComparison.Ordinal));
        Assert.Single(In(NoteSection.Checked));
        Assert.Empty(In(NoteSection.Attention));
        Assert.NotEmpty(In(NoteSection.NotReviewed));
    }

    /// <summary>Un archivo incrustado que la limpieza no quita (el video de una página) se avisa: no se dice que no hay adjuntos.</summary>
    [Fact]
    public void WhatSanitizeCannotRemove_IsSaid()
    {
        byte[] video = MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Annots [4 0 R] >>"),
            MiniPdf.Obj("<< /Type /Annot /Subtype /RichMedia /Rect [0 0 90 90] /RichMediaContent << /Assets << /Names [(v.mp4) 5 0 R] >> >> >>"),
            MiniPdf.Obj("<< /Type /Filespec /F (v.mp4) /EF << /F 6 0 R >> >>"),
            MiniPdf.Stream("/Type /EmbeddedFile", Invoice),
        ]);
        using var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(video, null));
        var clean = e.Sanitize(new SanitizeRequest(RemoveComments: false, KeepOutline: true));
        int warning = Array.FindIndex(clean.Notes, n => n.Contains("adjuntos", StringComparison.Ordinal) && n.StartsWith("Aviso", StringComparison.Ordinal));
        Assert.Equal(NoteSection.Attention, clean.Sections[warning]);
        Assert.DoesNotContain(NoteSection.Checked, clean.Sections);
    }

    [Fact]
    public void Redact_SaysWhatItLeavesUnreviewed()
    {
        using var e = new PdfEngine();
        e.Open(new OpenDocumentRequest(Rich(), null));
        var result = e.Redact(new RedactRequest([new RedactArea(0, 0.1f, 0.1f, 0.2f, 0.2f)]));
        string[] open = [.. result.Notes.Where((_, i) => result.Sections[i] == NoteSection.NotReviewed)];
        Assert.Contains(open, n => n.Contains("archivos adjuntos (1)", StringComparison.Ordinal));
        Assert.Contains(open, n => n.Contains("capas ocultas", StringComparison.Ordinal));
    }

    /// <summary>
    /// Se inserta un PDF, se intenta con uno que su autor no deja reorganizar y se inserta un tercero. Antes el segundo soltaba a todos y el tercero
    /// tomaba el número del primero: el documento nuevo llevaba páginas de otro archivo, sin aviso.
    /// </summary>
    [Fact]
    public void ARejectedDocument_DoesNotChangeWhichPagesAreUsed()
    {
        byte[] locked;
        using (var e = new PdfEngine())
        {
            e.Open(new OpenDocumentRequest(TestDocument.Build(1), null));
            locked = e.Protect(new ProtectRequest("", "autor", true, true, false, false, false, false));
        }
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(TestDocument.Build(1), null));
        Assert.Equal(1, engine.LoadSource(new OpenDocumentRequest(TestDocument.Build(2), null)).SourceId);
        Assert.Equal(WorkerErrorCode.AssemblyNotAllowed, Assert.Throws<EngineException>(() => engine.LoadSource(new OpenDocumentRequest(locked, null))).Code);
        Assert.Equal(2, engine.LoadSource(new OpenDocumentRequest(TestDocument.Build(3), null)).SourceId);

        byte[] built = engine.BuildDocument(new BuildDocumentRequest([new(1, 1, 0), new(2, 2, 0)]));
        engine.Open(new OpenDocumentRequest(built, null));
        Assert.Contains("pagina 2 de 2", engine.ExtractText(new ExtractTextRequest(0)).Text, StringComparison.Ordinal);
        Assert.Contains("pagina 3 de 3", engine.ExtractText(new ExtractTextRequest(1)).Text, StringComparison.Ordinal);
    }
}
