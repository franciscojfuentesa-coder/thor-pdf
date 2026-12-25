using System.Text;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Pdf;
using ThorPdf.Worker;
using Xunit;

namespace ThorPdf.Engine.Tests;

/// <summary>Guardar una nota no repite en el archivo lo que solo se leyó, y nunca quita algo que haya cambiado.</summary>
public class IncrementalTrimTests
{
    private const int Pages = 40, Image = 60 * 60 * 3;

    private static byte[] Album()
    {
        var random = new Random(3);
        var objects = new List<byte[]>
        {
            MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
            MiniPdf.Obj($"<< /Type /Pages /Count {Pages} /Kids [{string.Join(' ', Enumerable.Range(0, Pages).Select(i => $"{4 + i * 3} 0 R"))}] >>"),
            MiniPdf.Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
        };
        for (int i = 0; i < Pages; i++)
        {
            objects.Add(MiniPdf.Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595.0 842.50] /Resources << /XObject << /Im1 {6 + i * 3} 0 R >> /Font << /F1 3 0 R >> >> /Contents {5 + i * 3} 0 R >>"));
            objects.Add(MiniPdf.Stream("", $"BT /F1 14 Tf 72 780 Td (Pagina {i + 1}) Tj ET q 400 0 0 400 72 200 cm /Im1 Do Q"));
            byte[] pixels = new byte[Image];
            random.NextBytes(pixels);
            objects.Add(MiniPdf.Stream("/Type /XObject /Subtype /Image /Width 60 /Height 60 /ColorSpace /DeviceRGB /BitsPerComponent 8", pixels));
        }
        return MiniPdf.Build([.. objects]);
    }

    private static byte[] Picture(PdfEngine e, int page) => e.RenderToPayload(new RenderPageRequest(page, 200, 283, 0)).AsSpan(0, MessageCodec.PageBitmapHeaderSize + 200 * 283 * 4).ToArray();

    [Fact]
    public void ANote_DoesNotRepeatThePicturesSeen()
    {
        byte[] pdf = Album(), saved, again;
        using (var e = new PdfEngine())
        {
            e.Open(new OpenDocumentRequest(pdf, null));
            for (int i = 0; i < 20; i++) _ = Picture(e, i);
            e.AddNote(new AddNoteRequest(7, 0.5f, 0.5f, 0xFFE600, "Una nota"));
            saved = e.SaveWithChanges();
            Assert.True(saved.AsSpan().StartsWith(pdf), "El original tiene que quedar intacto.");
            Assert.InRange(saved.Length - pdf.Length, 500, Image); // sin recortar eran más de veinte imágenes
        }
        _ = QpdfDump.Uncompressed(saved, null, strict: true);
        // Y al guardar sobre lo guardado, igual.
        using (var e = new PdfEngine())
        {
            e.Open(new OpenDocumentRequest(saved, null));
            for (int i = 0; i < 20; i++) _ = Picture(e, i);
            e.AddNote(new AddNoteRequest(8, 0.5f, 0.5f, 0xFFE600, "Otra nota"));
            again = e.SaveWithChanges();
            Assert.True(again.AsSpan().StartsWith(saved));
            Assert.InRange(again.Length - saved.Length, 500, Image);
        }
        _ = QpdfDump.Uncompressed(again, null, strict: true);
        byte[][] before;
        using (var e = new PdfEngine())
        {
            e.Open(new OpenDocumentRequest(pdf, null));
            before = [.. Enumerable.Range(0, Pages).Select(i => Picture(e, i))];
        }
        using (var e = new PdfEngine())
        {
            var info = e.Open(new OpenDocumentRequest(again, null));
            Assert.Equal(Pages, info.PageCount);
            for (int i = 0; i < Pages; i++) if (i is not (7 or 8)) Assert.True(before[i].AsSpan().SequenceEqual(Picture(e, i)), $"La página {i + 1} cambió.");
            Assert.Equal("Una nota", e.ListPageAnnotations(7).Items.Single().Contents);
            Assert.Equal("Otra nota", e.ListPageAnnotations(8).Items.Single().Contents);
        }
    }

    // ---------------------------------------------------------------- Sin motor: archivos armados a mano

    private static readonly byte[] Base = MiniPdf.Build(
    [
        MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"),
        MiniPdf.Obj("<< /Type /Pages /Count 1 /Kids [3 0 R] >>"),
        MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595.0 842] /Contents 4 0 R /N#6fta (a\\(b\\)\\101) /Rotate 0 >>"),
        MiniPdf.Stream("", "0 0 100 100 re f"),
        MiniPdf.Obj("<< /Length 6 0 R >>\nstream\n0 0 9 9 re f\nendstream"),
        MiniPdf.Obj("12"),
        MiniPdf.Obj("<< /Uno 1 /Dos [1 0 R 2.50 true null] >>"),
    ]);

    /// <summary>Agrega estos objetos como lo hace PDFium. Devuelve qué objetos quedaron en lo agregado después de recortar.</summary>
    private static (byte[] Result, int[] Kept) Append(byte[] pdf, bool stream, params (int Number, string Body)[] objects)
    {
        var latin1 = Encoding.Latin1;
        long previous = long.Parse(latin1.GetString(pdf).Split("startxref")[^1].Trim().Split('\n', '\r')[0]);
        using var ms = new MemoryStream();
        ms.Write(pdf);
        void W(string s) => ms.Write(latin1.GetBytes(s));
        var rows = new List<(int Number, long Offset)>();
        foreach (var (number, body) in objects)
        {
            rows.Add((number, ms.Position));
            W($"{number} 0 obj\r\n{body}\r\nendobj\r\n");
        }
        long start = ms.Position;
        if (stream)
        {
            int table = rows.Max(r => r.Number) + 90;
            rows.Add((table, start));
            byte[] data = [.. rows.SelectMany(r => BitConverter.GetBytes((int)r.Offset).Reverse())];
            W($"{table} 0 obj\n<</Type/XRef/W[0 4 0]/Index[{string.Join(' ', rows.Select(r => $"{r.Number} 1"))}]/Length {data.Length}/Root 1 0 R /Info 8 0 R /Size {table + 1}/Prev {previous}>>\nstream\n");
            ms.Write(data);
            W("\nendstream\nendobj\n");
        }
        else
        {
            W("xref\r\n0 1\r\n0000000000 65535 f\r\n");
            foreach (var (number, offset) in rows) W($"{number} 1\r\n{offset:D10} 00000 n\r\n");
            W($"trailer\r\n<</Root 1 0 R /Info 8 0 R /Size {objects.Max(o => Math.Max(8, o.Number)) + 1}/Prev {previous}>>\r\n");
        }
        W($"startxref\r\n{start}\r\n%%EOF\r\n");
        byte[] all = ms.ToArray(), result = [.. all];
        result = result[..IncrementalTrim.Trim(result, pdf.Length)];
        Assert.True(result.AsSpan().StartsWith(pdf));
        var left = System.Text.RegularExpressions.Regex.Matches(latin1.GetString(result[pdf.Length..]), @"(\d+) 0 obj\r\n").Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
        return (result, [.. objects.Select(o => o.Number).Where(n => left.Contains(n))]);
    }

    private static readonly (int, string) New = (8, "<</Type/Annot/Subtype/Text>>");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyWhatIsTheSame_IsRemoved(bool stream)
    {
        var (result, kept) = Append(Base, stream,
            (1, "<</Pages 2 0 R /Type/Catalog>>"),                                                                    // igual, en otro orden
            (3, "<</Contents 4 0 R /MediaBox[ 0 0 595 842]/Nota(a\\(b\\)A)/Parent 2 0 R /Rotate 0/Type/Page>>"),      // 595 en vez de 595.0: ante la duda, queda
            (4, "<</Length 16>>stream\r\n0 0 100 100 re f\r\nendstream"),
            (5, "<</Length 12>>stream\r\n0 0 9 9 re f\r\nendstream"),
            (7, "<</Dos[ 1 0 R  2.5 true null]/Uno 1>>"),
            New);
        Assert.Equal([3, 8], kept);
        _ = QpdfDump.Uncompressed(result, null, strict: true);
        // Lo que quedó se puede volver a recortar y a agregar.
        Assert.Equal([8], Append(result, stream, (1, "<</Pages 2 0 R /Type/Catalog>>"), (8, "<</Type/Annot/Subtype/Link>>")).Kept);
        Assert.Equal([1], Append(result, stream, (1, "<</Pages 2 0 R /Type/Catalog/X 1>>"), (8, "<</Subtype/Text/Type/Annot>>")).Kept);
    }

    [Theory]
    [InlineData(4, "<</Length 16>>stream\r\n0 0 100 101 re f\r\nendstream")]                // un byte
    [InlineData(4, "<</Length 15>>stream\r\n0 0 100 100 re \r\nendstream")]                 // más corto
    [InlineData(4, "<</Length 16/Filter/Crypt>>stream\r\n0 0 100 100 re f\r\nendstream")]  // otra clave
    [InlineData(4, "<</Length 16/Filter/FlateDecode>>stream\r\n0 0 100 100 re f\r\nendstream")]
    [InlineData(4, "<<>>")]                                                                  // ya no es un flujo
    [InlineData(5, "<</Length 6 0 R/X/Y>>stream\r\n0 0 9 9 re f\r\nendstream")]
    [InlineData(6, "13")]
    [InlineData(7, "<</Uno 1/Dos[1 0 R 2.51 true null]>>")]
    [InlineData(7, "<</Uno 1/Dos[2 0 R 2.5 true null]>>")]
    [InlineData(7, "<</Uno 1/Dos[1 0 R 2.5 true]>>")]
    [InlineData(7, "<</Uno 1/Uno 1/Dos[1 0 R 2.5 true null]>>")]                             // clave repetida: cuál vale depende del lector
    [InlineData(7, "<</Uno (1)/Dos[1 0 R 2.5 true null]>>")]
    [InlineData(7, "<</Uno 1/Dos[1 0 R 2.5 true null]>> basura")]
    [InlineData(7, "<</Uno 1/Dos[1 0 R 2.5 true null")]
    public void WhatChangedOrIsNotUnderstood_Stays(int number, string body)
    {
        foreach (bool stream in new[] { false, true }) Assert.Equal([number, 8], Append(Base, stream, (1, "<</Pages 2 0 R /Type/Catalog>>"), (number, body), New).Kept);
    }

    /// <summary>Lo que PDFium creó y descartó (el dibujo anterior de un cuadro de texto) no queda escondido en el archivo.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NewObjectsThatNothingUses_AreRemoved(bool stream)
    {
        const string Old = "<</Length 5/Type/XObject>>stream\r\nviejo\r\nendstream";
        var (result, kept) = Append(Base, stream, (3, "<</Type/Page/Parent 2 0 R /Annots[8 0 R ]>>"), (8, "<</Type/Annot/AP<</N 9 0 R >>>>"), (9, Old), (10, Old), (11, "<</Otro 10 0 R >>"));
        Assert.Equal([3, 8, 9], kept);
        _ = QpdfDump.Uncompressed(result, null, strict: true);
        // Si uno no se entiende, podría ser justo el que los usa: quedan todos.
        Assert.Equal([3, 8, 10], Append(Base, stream, (3, "<</Type/Page/Parent 2 0 R >> basura"), (8, "<<>>"), (10, Old)).Kept);
        Assert.Equal([3, 8, 10], Append(Base, stream, (3, "<</Type/Page/Parent 2 0 R >>"), (8, "<</Length 10 0 R >>stream\r\nviejo\r\nendstream"), (10, "5")).Kept);
    }

    /// <summary>Con miles de objetos pequeños solo se miran los pesados, y solo si hay bastante que ahorrar.</summary>
    [Theory]
    [InlineData(1_200_000, true)]
    [InlineData(200_000, false)]
    public void WithThousandsOfObjects_OnlyTheHeavyOnesAreCompared(int size, bool removed)
    {
        const int Small = 1_600;
        string photo = new('x', size);
        byte[] pdf = MiniPdf.Build([MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"), MiniPdf.Obj("<< /Type /Pages /Count 0 /Kids [] >>"), MiniPdf.Stream("", photo),
            .. Enumerable.Range(0, Small).Select(i => MiniPdf.Obj($"<< /N {i} >>"))]);
        var again = Enumerable.Range(0, Small).Select(i => (4 + i, $"<</N {i}>>"));
        var (_, kept) = Append(pdf, true, [(3, $"<</Length {size}>>stream\r\n{photo}\r\nendstream"), .. again]);
        Assert.Equal(!removed, kept.Contains(3));
        Assert.Contains(4, kept);
        Assert.Contains(3 + Small, kept);
    }

    /// <summary>Volver a dejar algo como al principio es un cambio respecto de lo último guardado.</summary>
    [Fact]
    public void TheLatestVersionCounts_NotTheFirst()
    {
        byte[] turned = Append(Base, false, (6, "13"), New).Result;
        Assert.Equal([6], Append(turned, false, (6, "12"), (8, "<</Type/Annot/Subtype/Text>>")).Kept);
    }

    [Fact]
    public void DamagedOrHostileFiles_AreLeftAlone()
    {
        byte[] good = [.. Base, .. "1 0 obj\r\n<</Pages 2 0 R /Type/Catalog>>\r\nendobj\r\n"u8];
        foreach (byte[] pdf in new[] { Base, good, [], "startxref"u8.ToArray(), [.. Base, .. "startxref\n99999999999\n%%EOF"u8], [.. Base, .. "startxref\n5\n%%EOF"u8] })
        {
            Assert.Equal(pdf.Length, IncrementalTrim.Trim([.. pdf], Math.Min(Base.Length, pdf.Length)));
        }
        // Con cualquier daño: nunca lanza, nunca crece y nunca toca el original.
        byte[] whole = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Lectores", "acrobat.pdf"));
        var random = new Random(9);
        for (int i = 0; i < 4_000; i++)
        {
            byte[] start = i % 2 == 0 ? Base : whole;
            byte[] original = [.. start];
            for (int k = random.Next(4); k > 0; k--) original[random.Next(original.Length)] = (byte)random.Next(256);
            string tail = $"1 0 obj\r\n<</Pages 2 0 R /Type/Catalog>>\r\nendobj\r\n8 0 obj\r\n{new string('<', random.Next(200))}\r\nendobj\r\n";
            int table = original.Length + tail.Length;
            string previous = Encoding.Latin1.GetString(start).Split("startxref")[^1].Trim().Split('\n', '\r')[0];
            tail += $"xref\r\n1 1\r\n{original.Length:D10} 00000 n\r\n8 1\r\n{original.Length + 45:D10} 00000 n\r\ntrailer\r\n<</Root 1 0 R /Size 9/Prev {previous}>>\r\nstartxref\r\n{table}\r\n%%EOF\r\n";
            byte[] added = Encoding.Latin1.GetBytes(tail);
            for (int k = random.Next(4); k > 0; k--) added[random.Next(added.Length)] = (byte)random.Next(256);
            byte[] pdf = [.. original, .. added];
            int length = IncrementalTrim.Trim(pdf, original.Length);
            Assert.InRange(length, original.Length, pdf.Length);
            Assert.True(pdf.AsSpan().StartsWith(original));
        }
    }
}
