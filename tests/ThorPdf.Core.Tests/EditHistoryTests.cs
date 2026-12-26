using ThorPdf.Core;
using ThorPdf.Core.Pdf;
using Xunit;

namespace ThorPdf.Core.Tests;

/// <summary>El orden de lo que se deshace y se rehace, con las dos listas que lleva el motor.</summary>
public class EditHistoryTests
{
    private static EditHistory<string> With(params (EditKind Kind, string Step)[] steps)
    {
        var h = new EditHistory<string>();
        foreach (var (kind, step) in steps) h.Add(kind, step, [0]);
        return h;
    }

    [Fact]
    public void AlternatingKinds_AreUndoneInReverseOrder_AndRedoneInTheSame()
    {
        var h = With((EditKind.Page, "texto 1"), (EditKind.Comment, "nota"), (EditKind.Page, "texto 2"));
        var undone = new List<string>();
        while (h.Last is { } last) { undone.Add(last.Step!); h.Undone(); }
        Assert.Equal(["texto 2", "nota", "texto 1"], undone);
        var redone = new List<string>();
        while (h.Next is { } next) { redone.Add(next.Step!); h.Redone(); }
        Assert.Equal(["texto 1", "nota", "texto 2"], redone);
        Assert.Equal("texto 2", h.Last!.Step);
    }

    [Fact]
    public void ANewChange_ClosesTheWayForward()
    {
        var h = With((EditKind.Comment, "a"), (EditKind.Comment, "b"));
        h.Undone();
        Assert.Equal("b", h.Next!.Step);
        h.Add(EditKind.Page, "c", [1]);
        Assert.Null(h.Next);
        Assert.Equal((EditKind.Page, "c"), (h.Last!.Kind, h.Last.Step));
        h.Undone();
        h.ForgetUndone();
        Assert.Null(h.Next);
        Assert.Equal("a", h.Last!.Step);
    }

    [Fact]
    public void WhenSomethingElseHappenedInBetween_OnlyTheLastCanBeRedone()
    {
        var h = With((EditKind.Comment, "a"), (EditKind.Comment, "b"));
        h.Undone();
        h.Undone(keepOlder: false);
        Assert.Equal("a", h.Next!.Step);
        h.Redone();
        Assert.Null(h.Next);
    }

    [Fact]
    public void WhatTheEngineForgets_IsNotOffered()
    {
        // El motor guarda 2 textos: el tercero deja fuera al primero y a lo que se hizo antes que él.
        var h = With((EditKind.Comment, "nota 0"), (EditKind.Page, "1"), (EditKind.Comment, "nota"));
        h.Add(EditKind.Page, "2", [0], 2);
        h.Add(EditKind.Page, "3", [0], 2);
        var left = new List<string>();
        while (h.Last is { } last) { left.Add(last.Step!); h.Undone(); }
        Assert.Equal(["3", "2", "nota"], left);

        h = With((EditKind.Page, "texto"), (EditKind.Comment, "nota"), (EditKind.Page, "texto 2"));
        h.Forget(EditKind.Comment); // al guardar se purgan los comentarios: los textos se siguen pudiendo deshacer
        Assert.Equal("texto 2", h.Last!.Step);
        h.Undone();
        Assert.Equal("texto", h.Last!.Step);
        h.Undone();
        Assert.Null(h.Last);
        h.Clear();
        Assert.Null(h.Next);
    }

    [Fact]
    public void OldRequestsAreLetGo_ButCanStillBeUndone()
    {
        var h = With((EditKind.Page, "12345"), (EditKind.Comment, "1234"), (EditKind.Page, "123"));
        h.Trim(8, s => s.Length);
        Assert.Equal("123", h.Last!.Step);
        h.Undone();
        Assert.Equal("123", h.Next!.Step);
        Assert.Equal("1234", h.Last!.Step);
        h.Undone();
        Assert.Equal("1234", h.Next!.Step);
        Assert.Null(h.Last!.Step); // no cabía: se deshace, y desde ahí no hay camino de vuelta
        h.Undone();
        Assert.Null(h.Next);
        Assert.Null(h.Last);

        h = With((EditKind.Page, "12345"));
        h.Undone();
        h.Trim(2, s => s.Length);
        Assert.Null(h.Next);
    }

    [Fact]
    public void ItNeverGrowsWithoutLimit()
    {
        var h = new EditHistory<string>();
        for (int i = 0; i < 1_000; i++) h.Add(i % 2 == 0 ? EditKind.Page : EditKind.Comment, i.ToString(System.Globalization.CultureInfo.InvariantCulture), [0]);
        int count = 0;
        while (h.Last is not null) { h.Undone(); count++; }
        Assert.Equal(EditHistory<string>.Max, count);
        h.Undone(); // sin nada que deshacer no pasa nada
    }

    [Theory]
    [InlineData("Año 2026: 1.250 € «sí» – “no”…\r\n\t", "")]
    [InlineData("Ω 5 ≤ Ω", "Ω≤")]
    [InlineData("Hola 😀", "😀")]
    [InlineData("", "")]
    public void StandardLetters_CoverSpanish(string text, string missing) => Assert.Equal(missing, StandardLetters.Missing(text));
}
