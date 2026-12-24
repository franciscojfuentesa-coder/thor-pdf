using System.Text;
using ThorPdf.Core.Pdf;
using Xunit;

namespace ThorPdf.Core.Tests;

/// <summary>El enlace de las respuestas se escribe en su lugar o el archivo no se guarda: nunca a medias.</summary>
public class ReplyLinksTests
{
    private static readonly string Value = "(" + ReplyLinks.Filler + ")";

    private static string Parent(int id) => $"/{ReplyLinks.IdKey}({id})/{ReplyLinks.ParentMark(id)}{Value}";
    private static string Child(int parent, int id) => $"/{ReplyLinks.ChildMark(parent, id)}{Value}/{ReplyLinks.LinkKey}({parent})/{ReplyLinks.ChildKey}({id})";

    private static string Run(string pdf, params int[] removed)
    {
        byte[] bytes = Encoding.Latin1.GetBytes(pdf);
        ReplyLinks.Write(bytes, removed.ToHashSet());
        Assert.Equal(pdf.Length, bytes.Length);
        string result = Encoding.Latin1.GetString(bytes);
        Assert.DoesNotContain(ReplyLinks.IdKey[..^1], result, StringComparison.Ordinal);
        return result;
    }

    [Fact]
    public void MarksBecomeLinks_AndNothingElseMoves()
    {
        string pdf = $"x\n12 0 obj\r\n<<{Parent(1)}/{ReplyLinks.TypeMark}{Value}/Contents(a)>>\nendobj\n15 0 obj\r\n<<{Child(1, 2)}/Contents(b)>>\nendobj\n";
        string result = Run(pdf);
        Assert.Contains("/IRT 12 0 R", result[result.IndexOf("15 0 obj", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.Contains("/Type /Annot", result[..result.IndexOf("15 0 obj", StringComparison.Ordinal)], StringComparison.Ordinal);
        Assert.Equal(pdf.IndexOf("/Contents(b)", StringComparison.Ordinal), result.IndexOf("/Contents(b)", StringComparison.Ordinal));
        Assert.Equal("sin marcas", Run("sin marcas"));
    }

    [Fact]
    public void EncryptedValues_WithEscapesAndParentheses_AreSkippedWhole()
    {
        string pdf = $"\n7 0 obj\r\n<</{ReplyLinks.ParentMark(1)}(a\\)(b)\\\\)/Contents(a)>>\n8 0 obj\r\n<</{ReplyLinks.ChildMark(1, 2)}<0011223344>/Contents(b)>>";
        string result = Run(pdf);
        Assert.Contains("/IRT 7 0 R", result, StringComparison.Ordinal);
        Assert.Contains("<<" + new string(' ', $"/{ReplyLinks.ParentMark(1)}(a\\)(b)\\\\)".Length) + "/Contents(a)", result, StringComparison.Ordinal);
    }

    [Fact]
    public void CopiedPages_LinkEachCopy()
    {
        string result = Run($"\n1 0 obj\r\n<<{Parent(1)}>>\n2 0 obj\r\n<<{Child(1, 2)}>>\n3 0 obj\r\n<<{Parent(1)}>>\n4 0 obj\r\n<<{Child(1, 2)}>>");
        Assert.True(result.IndexOf("/IRT 1 0 R", StringComparison.Ordinal) < result.IndexOf("/IRT 3 0 R", StringComparison.Ordinal));
    }

    [Fact]
    public void AnythingUnexpected_StopsTheSave()
    {
        string orphan = $"\n2 0 obj\r\n<<{Child(1, 2)}>>";
        Assert.Throws<FormatException>(() => Run(orphan)); // una respuesta sin su comentario
        Assert.DoesNotContain("/IRT", Run(orphan, 2), StringComparison.Ordinal); // salvo que se haya deshecho
        Assert.Throws<FormatException>(() => Run($"\n1 0 obj\r\n<</Annots[<<{Parent(1)}>>]>>")); // escrito dentro de la página
        Assert.Throws<FormatException>(() => Run($"\n1 0 obj\r\n<</{ReplyLinks.ParentMark(1)}(sin terminar"));
        Assert.Throws<FormatException>(() => Run($"\n1 0 obj\r\n<</{ReplyLinks.ParentMark(1)} 7>>"));
        Assert.Throws<FormatException>(() => Run($"\n1 0 obj\r\n<<{Parent(1)}>>\n3 0 obj\r\n<<{Parent(1)}>>\n5 0 obj\r\n<<{Parent(1)}>>\n2 0 obj\r\n<<{Child(1, 2)}>>\n4 0 obj\r\n<<{Child(1, 2)}>>"));
    }
}
