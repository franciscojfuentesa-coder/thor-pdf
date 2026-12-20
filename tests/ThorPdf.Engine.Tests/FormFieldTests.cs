using ThorPdf.Core.Ipc;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>Identificar formularios: campos propuestos a partir de cuadros dibujados y su creación como AcroForm.</summary>
public class FormFieldTests
{
    private const string Circle200 = "205 607 m 205 609.76 202.76 612 200 612 c 197.24 612 195 609.76 195 607 c " +
                                     "195 604.24 197.24 602 200 602 c 202.76 602 205 604.24 205 607 c S";
    private const string Circle300 = "305 607 m 305 609.76 302.76 612 300 612 c 297.24 612 295 609.76 295 607 c " +
                                     "295 604.24 297.24 602 300 602 c 302.76 602 305 604.24 305 607 c S";

    /// <summary>Formulario impreso sin campos: dos recuadros, dos opciones, una casilla, una banda de color y una celda con texto.</summary>
    private static byte[] DrawnForm(bool ocrText = false, bool twoPages = false) => MiniPdf.Build(
    [
        MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
        MiniPdf.Obj(twoPages ? "<< /Type /Pages /Kids [3 0 R 6 0 R] /Count 2 >>" : "<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
        MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>"),
        MiniPdf.Stream("", string.Join('\n',
            "0.2 0.3 0.5 rg 0 790 595 52 re f 0 g",
            "BT /F1 12 Tf 72 703 Td (Nombre) Tj ET",
            "1 w 170 696 300 22 re S",
            "BT /F1 12 Tf 72 653 Td (Correo) Tj ET",
            "170 646 300 22 re S",
            "BT /F1 12 Tf 72 603 Td (Horario preferido) Tj ET",
            Circle200,
            "BT /F1 12 Tf 210 603 Td (Manana) Tj ET",
            Circle300,
            "BT /F1 12 Tf 310 603 Td (Tarde) Tj ET",
            "72 550 11 11 re S",
            "BT /F1 12 Tf 90 552 Td (Quiero recibir avisos) Tj ET",
            "72 480 200 22 re S",
            "BT /F1 10 Tf 80 487 Td (Celda con texto) Tj ET",
            // Capa invisible de un OCR que leyó los círculos como letras «o».
            ocrText ? "BT 3 Tr /F1 10 Tf 197 603 Td (o) Tj ET BT 3 Tr /F1 10 Tf 297 603 Td (o) Tj ET" : "",
            // Pie de página escaneado: la «o» de una palabra parece un círculo, y el OCR la leyó dentro de «generado».
            ocrText ? "403.5 100 m 403.5 101.93 401.93 103.5 400 103.5 c 398.07 103.5 396.5 101.93 396.5 100 c " +
                      "396.5 98.07 398.07 96.5 400 96.5 c 401.93 96.5 403.5 98.07 403.5 100 c S " +
                      "BT 3 Tr /F1 10 Tf 359.8 96.5 Td (generado) Tj ET" : "")),
        MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
        // Segunda página con el mismo contenido (solo se usa si está en /Kids).
        MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>"),
    ]);

    [Fact]
    public void AddFormFields_OnSeveralPages()
    {
        byte[] result;
        using (var engine = new PdfEngine())
        {
            engine.Open(new OpenDocumentRequest(DrawnForm(twoPages: true), null));
            var first = engine.DetectFormFields(0);
            var second = engine.DetectFormFields(1);
            Assert.All(second, f => Assert.Equal(1, f.Page));
            // En la segunda página los nombres se distinguen (lo hace la ventana al juntar las páginas).
            var renamed = second.Select(f => f.Kind == FormFieldKind.Radio
                ? f with { Group = f.Group + " 2", Name = f.Name + " 2" } : f with { Name = f.Name + " 2" });
            result = engine.AddFormFields(new AddFormFieldsRequest([.. first, .. renamed]));
        }
        using var reopened = new PdfEngine();
        reopened.Open(new OpenDocumentRequest(result, null));
        var list = reopened.ListFormFields();
        Assert.Equal(10, list.Items.Length);
        Assert.Equal(5, list.Items.Count(f => f.PageIndex == 1));
        Assert.Contains(list.Items, f => f.PageIndex == 1 && f.Name == "Nombre 2");
    }

    [Fact]
    public void Detect_FindsBoxesRadiosAndCheckbox_WithNamesFromNearbyText()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(DrawnForm(), null));
        var fields = engine.DetectFormFields(0);

        var texts = fields.Where(f => f.Kind == FormFieldKind.Text).Select(f => f.Name).ToList();
        Assert.Equal(["Nombre", "Correo"], texts);

        var radios = fields.Where(f => f.Kind == FormFieldKind.Radio).ToList();
        Assert.Equal(2, radios.Count);
        Assert.All(radios, r => Assert.Equal("Horario preferido", r.Group));
        Assert.Equal(["Manana", "Tarde"], radios.Select(r => r.Option));

        var check = Assert.Single(fields, f => f.Kind == FormFieldKind.CheckBox);
        Assert.Equal("Quiero recibir avisos", check.Name);

        // La banda de color y la celda con texto no son campos.
        Assert.Equal(5, fields.Length);
    }

    /// <summary>Formulario con estilo: recuadros con relleno celeste y borde gris azulado claro de 0,75 pt.</summary>
    [Fact]
    public void Detect_FindsLightStyledBoxes()
    {
        byte[] pdf = MiniPdf.Build(
        [
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>"),
            MiniPdf.Stream("", string.Join('\n',
                "0.4 0.45 0.5 rg BT /F1 9 Tf 60 720 Td (Patente) Tj ET BT /F1 9 Tf 300 720 Td (Marca) Tj ET",
                "0.94 0.96 0.98 rg 0.69 0.75 0.84 RG 0.75 w 60 680 220 30 re B 300 680 235 30 re B",
                "60 600 15 15 re B 0.4 0.45 0.5 rg BT /F1 9 Tf 84 604 Td (CAV revisado) Tj ET")),
            MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
        ]);
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(pdf, null));
        var fields = engine.DetectFormFields(0);
        Assert.Equal(["Patente", "Marca"], fields.Where(f => f.Kind == FormFieldKind.Text).Select(f => f.Name));
        Assert.Equal("CAV revisado", Assert.Single(fields, f => f.Kind == FormFieldKind.CheckBox).Name);
    }

    [Fact]
    public void Detect_IgnoresInvisibleOcrLettersOverRadios()
    {
        using var engine = new PdfEngine();
        engine.Open(new OpenDocumentRequest(DrawnForm(ocrText: true), null));
        var radios = engine.DetectFormFields(0).Where(f => f.Kind == FormFieldKind.Radio).ToList();
        Assert.Equal(2, radios.Count); // el círculo del pie (una «o» de «generado») no es una opción
        Assert.All(radios, r => Assert.Equal("Horario preferido", r.Group));
    }

    [Fact]
    public void AddFormFields_CreatesARealFormThatReopens()
    {
        byte[] result;
        using (var engine = new PdfEngine())
        {
            engine.Open(new OpenDocumentRequest(DrawnForm(), null));
            var fields = engine.DetectFormFields(0);
            fields = [.. fields.Select(f => f.Name == "Nombre" ? f with { Required = true } : f)];
            result = engine.AddFormFields(new AddFormFieldsRequest(fields));
        }

        using var reopened = new PdfEngine();
        var info = reopened.Open(new OpenDocumentRequest(result, null));
        Assert.Equal(FormKind.AcroForm, info.Form);
        var list = reopened.ListFormFields();
        Assert.Equal(5, list.Items.Length);
        Assert.Contains(list.Items, f => f.Type == FormFieldType.Text && f.Name == "Nombre" && (f.Flags & 2) != 0);
        Assert.Contains(list.Items, f => f.Type == FormFieldType.Text && f.Name == "Correo");
        Assert.Contains(list.Items, f => f.Type == FormFieldType.CheckBox && f.Name == "Quiero recibir avisos");
        Assert.Equal(2, list.Items.Count(f => f.Type == FormFieldType.RadioButton && f.Name == "Horario preferido"));
    }

    [Fact]
    public void Label_CleansTextForFieldNames()
    {
        Assert.Equal("Nombre", PdfEngine.Label("  Nombre:  "));
        Assert.Equal("Correo electrónico", PdfEngine.Label("Correo\telectrónico ____"));
        Assert.Equal("", PdfEngine.Label(" \n "));
    }
}
