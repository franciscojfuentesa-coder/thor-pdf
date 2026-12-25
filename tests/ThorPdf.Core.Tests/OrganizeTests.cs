using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.Core.Tests;

public class PageRangeTests
{
    [Theory]
    [InlineData("1-3, 5", 10, new[] { 0, 1, 2, 4 })]
    [InlineData("todas", 3, new[] { 0, 1, 2 })]
    [InlineData("TODAS", 2, new[] { 0, 1 })]
    [InlineData("8-", 10, new[] { 7, 8, 9 })]
    [InlineData("-2", 10, new[] { 0, 1 })]
    [InlineData("3-1", 5, new[] { 2, 1, 0 })]
    [InlineData("2, 2, 1-2", 5, new[] { 1, 0 })]
    [InlineData("1–2; 4", 5, new[] { 0, 1, 3 })]
    [InlineData(" 7 ", 7, new[] { 6 })]
    public void Parses_ValidRanges(string text, int pageCount, int[] expected)
    {
        Assert.True(PageRanges.TryParse(text, pageCount, out var indices, out var error), error);
        Assert.Equal(expected, indices);
    }

    [Theory]
    [InlineData("", 5)]
    [InlineData("0", 5)]
    [InlineData("6", 5)]
    [InlineData("1-9", 5)]
    [InlineData("a", 5)]
    [InlineData("-", 5)]
    [InlineData("+3", 5)]
    [InlineData(",,", 5)]
    [InlineData("1", 0)]
    public void Rejects_InvalidRanges(string text, int pageCount)
    {
        Assert.False(PageRanges.TryParse(text, pageCount, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }
}

public class BuildDocumentCodecTests
{
    [Fact]
    public void BuildDocument_RoundTrips()
    {
        var request = new BuildDocumentRequest([new PagePick(0, 4, 1), new PagePick(2, 0, 0)]);
        var decoded = MessageCodec.DecodeBuildDocument(MessageCodec.Encode(request));
        Assert.Equal(request.Pages, decoded.Pages);
    }

    [Theory]
    [InlineData(-1, 0, 0)]
    [InlineData(Limits.MaxSources + 1, 0, 0)]
    [InlineData(0, -1, 0)]
    [InlineData(0, 0, 4)]
    [InlineData(0, 0, -1)]
    public void BuildDocument_RejectsOutOfRange(int source, int page, int turns)
    {
        var payload = MessageCodec.Encode(new BuildDocumentRequest([new PagePick(source, page, turns)]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeBuildDocument(payload));
    }

    [Fact]
    public void BuildDocument_RejectsEmptyAndTrailingBytes()
    {
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeBuildDocument(MessageCodec.Encode(new BuildDocumentRequest([]))));
        var payload = MessageCodec.Encode(new BuildDocumentRequest([new PagePick(0, 0, 0)]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeBuildDocument([.. payload, 0]));
    }

    [Fact]
    public void SourceInfo_RoundTripsAndValidates()
    {
        PageSize[] two = [new(595, 842), new(842, 595)];
        var back = MessageCodec.DecodeSourceInfo(MessageCodec.Encode(new SourceInfo(3, 2, two)));
        Assert.Equal((3, 2), (back.SourceId, back.PageCount));
        Assert.Equal(two, back.Pages);
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSourceInfo(MessageCodec.Encode(new SourceInfo(0, 2, two))));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSourceInfo(MessageCodec.Encode(new SourceInfo(1, 0, []))));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSourceInfo(MessageCodec.Encode(new SourceInfo(1, 3, two))));
    }

    [Fact]
    public void SourceRender_RoundTripsAndValidates()
    {
        var m = new SourceRenderRequest(2, new RenderPageRequest(4, 100, 140, 0));
        var back = MessageCodec.DecodeSourceRender(MessageCodec.Encode(m));
        Assert.Equal(m, back);
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSourceRender(MessageCodec.Encode(m with { Source = 0 })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSourceRender([.. MessageCodec.Encode(m), 0]));
    }
}

public class AnnotationCodecTests
{
    [Fact]
    public void Markup_RoundTripsAndValidates()
    {
        var m = new AddMarkupRequest(3, MarkupKind.Highlight, 0xFFE600, 0.1f, 0.2f, 0.4f, 0.25f);
        Assert.Equal(m, MessageCodec.DecodeAddMarkup(MessageCodec.Encode(m)));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddMarkup(MessageCodec.Encode(m with { Kind = (MarkupKind)1 })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddMarkup(MessageCodec.Encode(m with { Rgb = 0x1000000 })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddMarkup(MessageCodec.Encode(m with { X2 = 1.5f })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddMarkup(MessageCodec.Encode(m with { Y1 = float.NaN })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddMarkup([.. MessageCodec.Encode(m), 0]));
    }

    [Fact]
    public void Note_RoundTripsAndValidates()
    {
        var m = new AddNoteRequest(0, 0.5f, 0.25f, 0xFFDC00, "Revisar esta cifra — ñ");
        Assert.Equal(m, MessageCodec.DecodeAddNote(MessageCodec.Encode(m)));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddNote(MessageCodec.Encode(m with { X = 1.5f })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddNote(MessageCodec.Encode(m with { Text = new string('a', Limits.MaxNoteChars + 1) })));
    }

    [Fact]
    public void DocumentInfo_CarriesBothPermissions()
    {
        var m = new DocumentInfo(1, [new PageSize(10, 10)], CanAssemble: false, CanAnnotate: true);
        var back = MessageCodec.DecodeDocumentInfo(MessageCodec.Encode(m));
        Assert.False(back.CanAssemble);
        Assert.True(back.CanAnnotate);
        Assert.True(back.CanCopy);
        back = MessageCodec.DecodeDocumentInfo(MessageCodec.Encode(m with { CanCopy = false, IsEncrypted = true, IsSigned = true }));
        Assert.Equal((false, true, true, true), (back.CanCopy, back.CanAnnotate, back.IsEncrypted, back.IsSigned));
        Assert.Equal((true, true), (back.CanPrint, back.CanPrintSharp));
        back = MessageCodec.DecodeDocumentInfo(MessageCodec.Encode(m with { CanPrint = true, CanPrintSharp = false }));
        Assert.Equal((true, false), (back.CanPrint, back.CanPrintSharp));
        byte[] strange = MessageCodec.Encode(m);
        strange[^1] = 4;
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeDocumentInfo(strange));
    }
}

public class DrawingCodecTests
{
    [Fact]
    public void Ink_RoundTripsAndValidates()
    {
        var m = new AddInkRequest(1, 0xE0322D, 2f, [[new RelPoint(0.1f, 0.1f), new RelPoint(0.2f, 0.3f)]]);
        var back = MessageCodec.DecodeAddInk(MessageCodec.Encode(m));
        Assert.Equal(m.Strokes[0], back.Strokes[0]);
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddInk(MessageCodec.Encode(m with { Strokes = [[new RelPoint(0.1f, 0.1f)]] })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddInk(MessageCodec.Encode(m with { Width = 0 })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddInk(MessageCodec.Encode(m with { Strokes = [[new RelPoint(2f, 0), new RelPoint(0, 0)]] })));
    }

    [Fact]
    public void ShapeStampAndDelete_RoundTrip()
    {
        var shape = new AddShapeRequest(0, ShapeKind.Arrow, 0x5AB4FF, 2f, 0.1f, 0.2f, 0.3f, 0.4f);
        Assert.Equal(shape, MessageCodec.DecodeAddShape(MessageCodec.Encode(shape)));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddShape(MessageCodec.Encode(shape with { Kind = (ShapeKind)9 })));
        var stamp = new AddStampRequest(2, StampKind.Confidential, 0xE0322D, 0.5f, 0.5f, English: true);
        Assert.Equal(stamp, MessageCodec.DecodeAddStamp(MessageCodec.Encode(stamp)));
        var del = new DeleteAnnotationRequest(3, 4, 9);
        Assert.Equal(del, MessageCodec.DecodeDeleteAnnotation(MessageCodec.Encode(del)));
    }

    [Fact]
    public void AnnotationList_RoundTrips()
    {
        var list = new AnnotationListResult([new AnnotationInfo(0, 2, 9, 0xFFE600, "texto", new HitRect(0, 0.1f, 0.2f, 0.3f, 0.05f))], false);
        var back = MessageCodec.DecodeAnnotationList(MessageCodec.Encode(list));
        Assert.Equal(list.Items, back.Items);
        Assert.False(back.Truncated);
    }
}

public class FormCodecTests
{
    [Fact]
    public void DocumentInfo_CarriesFormFlags()
    {
        var m = new DocumentInfo(1, [new PageSize(10, 10)], true, false, true, FormKind.Xfa);
        var back = MessageCodec.DecodeDocumentInfo(MessageCodec.Encode(m));
        Assert.Equal((true, false, true, FormKind.Xfa), (back.CanAssemble, back.CanAnnotate, back.CanFillForms, back.Form));
    }

    [Fact]
    public void FormFields_RoundTrip()
    {
        var f = new FormFieldInfo(0, 3, FormFieldType.ComboBox, 2, "region", "Región", "Biobío", false, "", ["Metropolitana", "Biobío"], 1,
            new HitRect(0, 0.1f, 0.2f, 0.3f, 0.04f));
        var back = MessageCodec.DecodeFormFieldList(MessageCodec.Encode(new FormFieldList([f], false))).Items[0];
        Assert.Equal((f.Name, f.Label, f.Value, f.SelectedIndex, f.Type), (back.Name, back.Label, back.Value, back.SelectedIndex, back.Type));
        Assert.Equal(f.Options, back.Options);
    }

    [Fact]
    public void SetFormField_RoundTripsAndValidates()
    {
        var m = new SetFormFieldRequest(0, 2, FormFieldAction.SetText, "Juan Pérez", false, -1);
        Assert.Equal(m, MessageCodec.DecodeSetFormField(MessageCodec.Encode(m)));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSetFormField(MessageCodec.Encode(m with { Action = (FormFieldAction)7 })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSetFormField(MessageCodec.Encode(m with { OptionIndex = -2 })));
    }
}

public class SignatureCodecTests
{
    [Fact]
    public void Signature_RoundTripsAndValidates()
    {
        var m = new AddSignatureRequest(0, 0x1F3A93, 1.5f, 0.1f, 0.7f, 0.4f, 0.8f, [[new RelPoint(0, 0.5f), new RelPoint(1, 0.5f)], [new RelPoint(0.5f, 0.5f)]]);
        var back = MessageCodec.DecodeAddSignature(MessageCodec.Encode(m));
        Assert.Equal(m.Strokes[0], back.Strokes[0]);
        Assert.Equal(m.Strokes[1], back.Strokes[1]);
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddSignature(MessageCodec.Encode(m with { X2 = 0.05f })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddSignature(MessageCodec.Encode(m with { Strokes = [[new RelPoint(1.2f, 0)]] })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddSignature(MessageCodec.Encode(m with { Strokes = [] })));
    }
}

public class MoveCodecTests
{
    [Fact]
    public void Move_RoundTripsAndValidates()
    {
        var m = new MoveAnnotationRequest(1, 3, 13, 0.1f, 0.2f, 0.3f, 0.25f);
        Assert.Equal(m, MessageCodec.DecodeMoveAnnotation(MessageCodec.Encode(m)));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeMoveAnnotation(MessageCodec.Encode(m with { X2 = 0.05f })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeMoveAnnotation(MessageCodec.Encode(m with { Y2 = 1.5f })));
    }
}

public class SanitizeCodecTests
{
    [Fact]
    public void HiddenReport_AndSanitize_RoundTrip()
    {
        var report = new HiddenDataReport(["Autor: Ana", "Programa: Word"], 2, 1, 5, 10, true);
        var back = MessageCodec.DecodeHiddenReport(MessageCodec.Encode(report));
        Assert.Equal(report.InfoFields, back.InfoFields);
        Assert.Equal((2, 1, 5, 10, true), (back.Attachments, back.Scripts, back.Comments, back.OutlineItems, back.HasForm));
        var s = new SanitizeRequest(true, false);
        Assert.Equal(s, MessageCodec.DecodeSanitize(MessageCodec.Encode(s)));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeSanitize([1, 0, 0]));
    }
}

public class ProtectCodecTests
{
    [Fact]
    public void Protect_RoundTrips()
    {
        var m = new ProtectRequest("ábrete", "dueño", true, false, false, true, false, true);
        Assert.Equal(m, MessageCodec.DecodeProtect(MessageCodec.Encode(m)));
        Assert.Equal("dueño", MessageCodec.DecodePassword(MessageCodec.EncodePassword("dueño")));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodePassword(MessageCodec.EncodePassword("")));
        var info = new DocumentInfo(1, [new PageSize(10, 10)], IsEncrypted: true, Form: FormKind.AcroForm);
        var back = MessageCodec.DecodeDocumentInfo(MessageCodec.Encode(info));
        Assert.True(back.IsEncrypted);
        Assert.Equal(FormKind.AcroForm, back.Form);
    }
}

public class FreeTextCodecTests
{
    [Fact]
    public void FreeText_RoundTripsAndValidates()
    {
        var m = new AddFreeTextRequest(0, 0.1f, 0.2f, 0.4f, 12, 0x1F4FD8, "Hola\nseñor");
        Assert.Equal(m, MessageCodec.DecodeAddFreeText(MessageCodec.Encode(m)));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddFreeText(MessageCodec.Encode(m with { FontSize = 200 })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddFreeText(MessageCodec.Encode(m with { Text = "   " })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeAddFreeText(MessageCodec.Encode(m with { Width = 0 })));
    }
}

public class RedactCodecTests
{
    [Fact]
    public void Redact_RoundTripsAndValidates()
    {
        var m = new RedactRequest([new RedactArea(0, 0.1f, 0.2f, 0.5f, 0.3f), new RedactArea(2, 0, 0, 1, 1)]);
        var back = MessageCodec.DecodeRedact(MessageCodec.Encode(m));
        Assert.Equal(m.Areas, back.Areas);
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeRedact(MessageCodec.Encode(new RedactRequest([]))));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeRedact(MessageCodec.Encode(new RedactRequest([new RedactArea(0, 0.5f, 0.2f, 0.1f, 0.3f)]))));
    }
}

public class ImagesToPdfCodecTests
{
    [Fact]
    public void ImagesToPdf_RoundTripsAndValidates()
    {
        var m = new ImagesToPdfRequest([[1, 2, 3], [4, 5]], ImagePageSize.Letter, 28.35f);
        var back = MessageCodec.DecodeImagesToPdf(MessageCodec.Encode(m));
        Assert.Equal(2, back.Images.Length);
        Assert.Equal(m.Images[1], back.Images[1]);
        Assert.Equal(ImagePageSize.Letter, back.PageSize);
        Assert.Equal((ImagePageSide.Automatic, 2), (back.Side, back.Turns!.Length));
        var turned = MessageCodec.DecodeImagesToPdf(MessageCodec.Encode(m with { Side = ImagePageSide.Landscape, Turns = [0, 3], PageSize = ImagePageSize.Oficio }));
        Assert.Equal((ImagePageSide.Landscape, ImagePageSize.Oficio, (byte)3), (turned.Side, turned.PageSize, turned.Turns![1]));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeImagesToPdf(MessageCodec.Encode(m with { Turns = [0, 4] })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeImagesToPdf(MessageCodec.Encode(m with { Side = (ImagePageSide)9 })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeImagesToPdf(MessageCodec.Encode(m with { MarginPt = 500 })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeImagesToPdf(MessageCodec.Encode(new ImagesToPdfRequest([], ImagePageSize.A4, 0))));
    }
}

public class OcrCodecTests
{
    [Fact]
    public void Ocr_RoundTripsAndValidatesLanguages()
    {
        var m = new OcrPageRequest(3, "spa+eng", true);
        Assert.Equal(m, MessageCodec.DecodeOcrPage(MessageCodec.Encode(m)));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeOcrPage(MessageCodec.Encode(m with { Languages = "deu" })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeOcrPage(MessageCodec.Encode(m with { Languages = "spa+spa" })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeOcrPage(MessageCodec.Encode(m with { Languages = "../x" })));
        foreach (var outcome in Enum.GetValues<OcrOutcome>())
        {
            var r = new OcrPageResult(120, outcome, 87);
            Assert.Equal(r, MessageCodec.DecodeOcrPageResult(MessageCodec.Encode(r)));
        }
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeOcrPageResult(MessageCodec.Encode(new OcrPageResult(1, (OcrOutcome)9))));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeOcrPageResult(MessageCodec.Encode(new OcrPageResult(1, OcrOutcome.Read, 101))));
    }
}

public class TranslateCodecTests
{
    [Fact]
    public void Translate_RoundTripsAndValidatesPair()
    {
        var m = new TranslateRequest("en-es", "Hello, world.");
        Assert.Equal(m, MessageCodec.DecodeTranslate(MessageCodec.Encode(m)));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeTranslate(MessageCodec.Encode(m with { Pair = "de-es" })));
        Assert.Throws<ProtocolException>(() => MessageCodec.DecodeTranslate(MessageCodec.Encode(m with { Text = "  " })));
        var r = new TranslateResult("Hola, mundo.");
        Assert.Equal(r, MessageCodec.DecodeTranslateResult(MessageCodec.Encode(r)));
    }
}
