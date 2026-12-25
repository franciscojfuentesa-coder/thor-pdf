using System.IO;
using ThorPdf.App;
using ThorPdf.Core.Ipc;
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

    /// <summary>Al actualizar, el archivo de la beta 7 (sin modo de lectura) se sigue leyendo entero.</summary>
    [Fact]
    public void FileFromBeta7_IsKept_AfterUpdating()
    {
        File.WriteAllText(_path, "{\n  \"language\": \"English\",\n  \"theme\": \"Light\",\n  \"accent\": \"verde\",\n  \"recentCount\": 15\n}");
        Preferences.Reset();
        Assert.Equal(AppLanguage.English, Preferences.Language);
        Assert.Equal(AppTheme.Light, Preferences.Theme);
        Assert.Equal("verde", Preferences.Accent);
        Assert.Equal(15, Preferences.RecentCount);
        Assert.Equal(ReadingMode.Original, Preferences.Reading);
        Preferences.Reading = ReadingMode.Sepia; // guardar el campo nuevo no pierde los demás
        Preferences.Reset();
        Assert.Equal(ReadingMode.Sepia, Preferences.Reading);
        Assert.Equal("verde", Preferences.Accent);
    }

    [Fact]
    public void RestoreDefaults_ResetsEverything_ExceptTheRecentFilesChoice()
    {
        string previous = RecentFiles.FilePath, recent = _path + ".recientes";
        try
        {
            RecentFiles.FilePath = recent;
            RecentFiles.Reset();
            RecentFiles.SetEnabled(false);
            Preferences.Language = AppLanguage.Spanish;
            Preferences.Theme = AppTheme.Dark;
            Preferences.Accent = "grafito";
            Preferences.Reading = ReadingMode.Dark;
            Preferences.RecentCount = 20;
            Preferences.CommentSize = CommentSize.Larger;
            Preferences.NoWordNotice = false;
            Assert.False(Preferences.AreDefaults);
            Preferences.RestoreDefaults();
            Assert.Equal(CommentSize.Normal, Preferences.CommentSize);
            Assert.True(Preferences.NoWordNotice);
            Preferences.Reset();
            Assert.True(Preferences.AreDefaults);
            Assert.Equal(AppLanguage.System, Preferences.Language);
            Assert.Equal(ReadingMode.Original, Preferences.Reading);
            Assert.False(RecentFiles.Enabled); // quien pidió no recordar sigue sin que se recuerde
        }
        finally
        {
            RecentFiles.FilePath = previous;
            RecentFiles.Reset();
            File.Delete(recent);
        }
    }

    /// <summary>Idioma, tema y modo de lectura se eligen por separado, sin mirar lo que use Windows.</summary>
    [Fact]
    public void LanguageThemeAndReading_AreIndependent()
    {
        foreach (var language in Enum.GetValues<AppLanguage>())
        {
            foreach (var theme in Enum.GetValues<AppTheme>())
            {
                foreach (var reading in Enum.GetValues<ReadingMode>())
                {
                    (Preferences.Language, Preferences.Theme, Preferences.Reading) = (language, theme, reading);
                    Assert.Equal((language, theme, reading), (Preferences.Language, Preferences.Theme, Preferences.Reading));
                    if (theme != AppTheme.System) Assert.Equal(theme == AppTheme.Dark, ThemeBrushes.IsDark);
                    if (language != AppLanguage.System) Assert.Equal(language == AppLanguage.English, Preferences.UseEnglish);
                }
            }
        }
    }

    [Theory]
    [InlineData("{\"reading\":77}")]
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
