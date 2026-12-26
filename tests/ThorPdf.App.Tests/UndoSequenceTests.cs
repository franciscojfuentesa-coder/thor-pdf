using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Ipc;
using ThorPdf.Engine.Tests;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// La prueba manual 5 de la beta.7, paso por paso, con el ratón y el teclado de verdad y la ventana activa: crear un cuadro con la herramienta, guardar, volver a abrir, cambiarlo con
/// doble clic, «Guardar cambios», clic en un espacio vacío, Ctrl+Z y Ctrl+Y. Con una página liviana pasaba siempre; fallaba con una que tarda en dibujarse.
/// </summary>
[Collection("Preferencias")]
public sealed class UndoSequenceTests : ConversionWindow
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    /// <summary>Una página con tantos trazos que el motor tarda en dibujarla, como las de muchas imágenes.</summary>
    internal static byte[] Page(int shapes, int pages = 1)
    {
        var ops = new StringBuilder("BT /F1 12 Tf 60 700 Td (Pagina ficticia) Tj ET\n");
        var r = new Random(7);
        for (int i = 0; i < shapes; i++)
        {
            ops.Append(CultureInfo.InvariantCulture, $"0.{r.Next(80, 99)} g {r.Next(50, 500)} {r.Next(50, 300)} m {r.Next(50, 550)} {r.Next(50, 300)} {r.Next(50, 550)} {r.Next(50, 300)} {r.Next(50, 550)} {r.Next(50, 300)} c f\n");
        }
        var numbers = Enumerable.Range(4, pages).ToList();
        return MiniPdf.Build([MiniPdf.Obj("<< /Type /Catalog /Pages 2 0 R >>"), MiniPdf.Obj($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', numbers.Select(n => $"{n} 0 R"))}] >>"),
            MiniPdf.Stream("", ops.ToString()),
            .. numbers.Select(_ => MiniPdf.Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 600 800] /Contents 3 0 R /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >> >> >>"))]);
    }

    [Theory]
    [InlineData(0, "una vez")]
    [InlineData(0, "sostenido")]
    [InlineData(20_000, "una vez")]
    [InlineData(20_000, "dos veces")] // no se ve nada todavía y se vuelve a pulsar
    [InlineData(20_000, "sostenido")]
    [InlineData(20_000, "seguido")] // Ctrl+Y sin esperar a ver el efecto de Ctrl+Z
    public void ASavedBox_ChangedAndConfirmed_IsUndoneAndRedone_FromThePage(int shapes, string pace)
    {
        string path = Path.Combine(_dir, "Ficticio.pdf"), target = Path.Combine(_dir, "Con cuadro.pdf");
        MainWindow w = null!;
        DocumentViewModel doc = null!;
        ObservableCollection<DocumentViewModel> open = null!;
        T Ui<T>(Func<T> f) => Application.Current.Dispatcher.Invoke(f);
        void WaitFor(Func<bool> done, string what)
        {
            var clock = Stopwatch.StartNew();
            while (!Ui(done))
            {
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(40), $"{what} Estado: «{Ui(() => ((TextBlock)w.FindName("StatusText")).Text)}»");
                Thread.Sleep(20);
            }
        }
        FrameworkElement? Shown() => ((Dictionary<PageViewModel, FrameworkElement>)typeof(MainWindow).GetField("_pageElements", Any)!.GetValue(w)!).GetValueOrDefault(doc.Pages[0]);
        bool Drawn() => doc.Pages[0] is { IsRendering: false, IsThumbRendering: false, Image: not null } && !doc.IsDrawing && Shown() is { IsVisible: true } && !doc.IsChanging;
        void Quiet()
        {
            for (int still = 0; still < 8; still = Ui(Drawn) ? still + 1 : 0)
            {
                WaitFor(Drawn, "La página no terminó de dibujarse.");
                Thread.Sleep(30);
            }
        }
        Point At(double u, double v) => Ui(() => Shown()!.PointToScreen(new Point(u * Shown()!.ActualWidth, v * Shown()!.ActualHeight)));
        FreeTextDialog Dialog()
        {
            WaitFor(() => w.OwnedWindows.OfType<FreeTextDialog>().Any(d => d.IsActive && d.IsLoaded), "No se abrió el cuadro de texto.");
            Thread.Sleep(100);
            return Ui(() => w.OwnedWindows.OfType<FreeTextDialog>().Single());
        }
        void PressButton(FreeTextDialog dialog, string text) => RealInput.Click(Ui(() =>
        {
            var button = All<Button>(dialog).Single(b => Equals(b.Content, text));
            return button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
        }));
        // Lo que tiene el PDF y lo que se ve de verdad en la página.
        (string Box, string Picture) State()
        {
            string box = "";
            WpfThread.Run(() => box = string.Join('\n', WpfThread.Wait(doc.Client!.ListPageAnnotationsAsync(0, CancellationToken.None)).Items.Select(i => i.ToString())));
            return (box, Ui(() =>
            {
                var image = new FormatConvertedBitmap((BitmapSource)doc.Pages[0].Image!, PixelFormats.Bgra32, null, 0);
                byte[] pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
                image.CopyPixels(pixels, image.PixelWidth * 4, 0);
                return Convert.ToHexString(SHA256.HashData(pixels));
            }));
        }

        WpfThread.Run(() =>
        {
            Localization.Install();
            ThorTheme.Refresh(Application.Current);
            File.WriteAllBytes(path, Page(shapes));
            w = new MainWindow { AskBeforeExit = _ => MessageBoxResult.Yes, WindowState = WindowState.Maximized };
            open = (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", Any)!.GetValue(w)!;
            w.Show();
            w.Activate();
            WpfThread.Wait(w.OpenFileAsync(path)); // 1
            doc = open[0];
        });
        try
        {
            Quiet();
            Ui(() =>
            {
                var tool = typeof(MainWindow).GetMethod("SetTool", Any)!;
                return tool.Invoke(w, [Enum.Parse(tool.GetParameters()[0].ParameterType, "FreeText")]); // 2
            });
            RealInput.Click(At(0.2, 0.25));
            var add = Dialog();
            RealInput.Write("Texto guardado");
            PressButton(add, "Añadir texto");
            WaitFor(() => doc.CanUndo, "No se agregó el cuadro.");
            WpfThread.Run(() => // 3
            {
                WpfThread.Wait((Task)typeof(MainWindow).GetMethod("SaveToAsync", Any)!.Invoke(w, [doc, target, 0, false])!);
                WpfThread.Wait(doc.DisposeAsync().AsTask());
                open.Remove(doc);
                WpfThread.Wait(w.OpenFileAsync(target));
                doc = open[0];
            });
            Quiet();
            var saved = State();
            Assert.Contains("Texto guardado", saved.Box, StringComparison.Ordinal);
            WaitFor(() => doc.PageAnnotations(doc.Pages[0]) is not null, "No se leyeron los comentarios.");

            RealInput.Click(At(0.22, 0.262), 2); // 4
            var edit = Dialog();
            RealInput.Write(" y cambiado"); // 5
            PressButton(edit, "Guardar cambios"); // 6
            WaitFor(() => w.OwnedWindows.Count == 0 && (doc.CanUndo || doc.IsChanging), "No se confirmó el cambio.");
            Thread.Sleep(80); // la página se está dibujando de nuevo
            RealInput.Click(At(0.75, 0.2)); // 7

            void Press(ushort key)
            {
                RealInput.WithControl(key, pace == "sostenido" ? 5 : 1);
                if (pace == "dos veces") RealInput.WithControl(key);
            }
            Press(RealInput.Z); // 8
            if (pace == "seguido") RealInput.WithControl(RealInput.Y);
            else
            {
                WaitFor(() => doc.CanRedo, "Ctrl+Z no dejó nada que rehacer.");
                Thread.Sleep(100);
                Quiet();
                Assert.Equal(saved, State());
                Press(RealInput.Y);
            }
            WaitFor(() => doc.CanUndo && !doc.CanRedo, "Ctrl+Y no hizo nada.");
            Thread.Sleep(150);
            Quiet();
            var changed = State();
            Assert.Equal(saved.Box.Split('\n').Length, changed.Box.Split('\n').Length); // no se duplica
            Assert.Contains("Texto guardado y cambiado", changed.Box, StringComparison.Ordinal);
            Assert.NotEqual(saved.Picture, changed.Picture);

            // Y otra vez, con calma: vuelve exactamente a los dos estados.
            RealInput.WithControl(RealInput.Z);
            WaitFor(() => doc.CanRedo, "El segundo Ctrl+Z no hizo nada.");
            Quiet();
            Assert.Equal(saved, State());
            RealInput.WithControl(RealInput.Y);
            WaitFor(() => doc.CanUndo && !doc.CanRedo, "El segundo Ctrl+Y no hizo nada.");
            Quiet();
            Assert.Equal(changed, State());
        }
        finally
        {
            WpfThread.Run(() =>
            {
                foreach (var dialog in w.OwnedWindows.OfType<FreeTextDialog>().ToList()) dialog.Close();
                foreach (var d in open.ToList()) WpfThread.Wait(d.DisposeAsync().AsTask());
                open.Clear();
                w.Close();
                WpfThread.Pump();
            });
        }
    }
}
