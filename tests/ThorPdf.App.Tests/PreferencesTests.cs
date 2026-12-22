using System.IO;
using ThorPdf.App;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>Preferencias guardadas en el equipo y contraste de los colores de acento.</summary>
[Collection("Preferencias")]
public sealed class PreferencesTests : IDisposable
{
    private readonly string _previous = Preferences.FilePath;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"thor-preferencias-{Guid.NewGuid():N}.json");

    public PreferencesTests()
    {
        Preferences.FilePath = _path;
        Preferences.Reset();
    }

    public void Dispose()
    {
        Preferences.FilePath = _previous;
        Preferences.Reset();
        File.Delete(_path);
    }

    [Fact]
    public void Defaults_FollowWindows()
    {
        Assert.Equal(AppLanguage.System, Preferences.Language);
        Assert.Equal(AppTheme.System, Preferences.Theme);
        Assert.Equal("azul", Preferences.Accent);
        Assert.Equal(10, Preferences.RecentCount);
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void Choices_AreKept_AfterReopening()
    {
        Preferences.Language = AppLanguage.English;
        Preferences.Theme = AppTheme.Dark;
        Preferences.Accent = "violeta";
        Preferences.RecentCount = 5;
        Preferences.Reset();
        Assert.Equal(AppLanguage.English, Preferences.Language);
        Assert.True(Preferences.UseEnglish);
        Assert.Equal(AppTheme.Dark, Preferences.Theme);
        Assert.True(ThemeBrushes.IsDark);
        Assert.Equal("violeta", Preferences.Accent);
        Assert.Equal(5, Preferences.RecentCount);
        Assert.Equal(5, RecentFiles.Shown);
    }

    [Theory]
    [InlineData("esto no es JSON")]
    [InlineData("{\"theme\":\"Rosado\"}")]
    [InlineData("{\"theme\":99,\"language\":-4,\"accent\":\"../otro\",\"recentCount\":100000}")]
    [InlineData("{\"accent\":null}")]
    [InlineData("null")]
    public void DamagedFile_UsesDefaults(string content)
    {
        File.WriteAllText(_path, content);
        Preferences.Reset();
        Assert.Equal(AppTheme.System, Preferences.Theme);
        Assert.Equal(AppLanguage.System, Preferences.Language);
        Assert.Equal("azul", Preferences.Accent);
        Assert.Equal(10, Preferences.RecentCount);
    }

    [Fact]
    public void EveryAccent_HasReadableContrast_InLightAndDark()
    {
        foreach (bool dark in new[] { false, true })
        {
            uint surface = ThorTheme.Rgb("Thor.Surface", dark), on = ThorTheme.Rgb("Thor.OnAccent", dark), frame = ThorTheme.Rgb("Thor.Base", dark);
            foreach (var a in ThorTheme.Accents)
            {
                uint accent = dark ? a.Dark : a.Light, soft = dark ? a.SoftDark : a.SoftLight, text = dark ? a.TextDark : a.TextLight;
                foreach (var (front, back, what) in new[]
                {
                    (on, accent, "texto sobre el acento"), (accent, surface, "acento sobre la superficie"), (text, soft, "texto sobre el fondo suave"),
                    (text, surface, "texto de acento sobre la superficie"), (text, frame, "texto de acento sobre el marco"),
                })
                {
                    Assert.True(Contrast(front, back) >= 4.5, $"{a.Id}, {(dark ? "oscuro" : "claro")}: {what} = {Contrast(front, back):0.0}:1");
                }
            }
        }
    }

    private static double Contrast(uint a, uint b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(uint rgb)
    {
        static double Channel(uint v)
        {
            double c = v / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel((rgb >> 16) & 0xFF) + 0.7152 * Channel((rgb >> 8) & 0xFF) + 0.0722 * Channel(rgb & 0xFF);
    }
}

[CollectionDefinition("Preferencias", DisableParallelization = true)]
public sealed class PreferencesCollection;
