using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using ThorPdf.App;
using ThorPdf.App.ViewModels;
using ThorPdf.Core.Conversion;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>Convertir un catálogo largo, con el motor aislado: están todas las páginas y las fotos, y la memoria vuelve a donde estaba.</summary>
[Collection("Preferencias")]
public sealed class LargeConversionTests : ConversionWindow
{
    private const int Pages = 60;
    private const double Mb = 1024 * 1024;

    [Theory]
    [InlineData(BuiltInFormat.Word, "docx", "word/media/")]
    [InlineData(BuiltInFormat.PowerPoint, "pptx", "ppt/media/")]
    public void ALongCatalogue_IsWhole_AndReturnsItsMemory(BuiltInFormat format, string extension, string media)
    {
        string source = Path.Combine(_dir, "catalogo.pdf");
        EngineMemoryExperiment.WriteIllustrated(source, Pages, withText: true);
        byte[] pdf = File.ReadAllBytes(source);
        With(pdf, (w, doc) =>
        {
            Preferences.WordMode = WordMode.Balanced;
            w.Converted = _ => { };
            string target = Path.Combine(_dir, "Catalogo." + extension);
            using var peak = new Peak(doc.EngineProcessId!.Value);
            var clock = Stopwatch.StartNew();
            Assert.True(WpfThread.Wait(w.ConvertBuiltInAsync(doc, doc.Client!, format, target)));
            clock.Stop();
            var (window, engine) = peak.Stop();
            using (var zip = ZipFile.OpenRead(target)) Assert.True(zip.Entries.Count(e => e.FullName.StartsWith(media, StringComparison.Ordinal)) >= 4); // son cuatro fotos distintas que se repiten
            double left = peak.Settled();
            DocumentNoticesTests.Report($"Conversión de {Pages} páginas con fotos ({pdf.Length / Mb:0} MB) a {extension}: {clock.ElapsedMilliseconds} ms, {new FileInfo(target).Length / Mb:0.0} MB. " +
                                        $"Memoria privada de más en el peor momento: ventana {window:0} MB, motor {engine:0} MB; en la ventana, al terminar, {left:0} MB.");
            Assert.True(window < 600 && engine < 400, $"Ventana +{window:0} MB, motor +{engine:0} MB");
            Assert.True(left < 150, $"Quedaron {left:0} MB");
        });
    }

    /// <summary>La memoria privada de la ventana y del motor, mirada cada 50 ms desde otro hilo.</summary>
    private sealed class Peak : IDisposable
    {
        private readonly Process _window = Process.GetCurrentProcess(), _engine;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _watch;
        private readonly long _windowBefore, _engineBefore;
        private long _windowMost, _engineMost;

        public Peak(int engine)
        {
            _engine = Process.GetProcessById(engine);
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            (_windowBefore, _engineBefore) = (Private(_window), Private(_engine));
            _watch = Task.Run(async () =>
            {
                while (!_stop.IsCancellationRequested)
                {
                    _windowMost = Math.Max(_windowMost, Private(_window));
                    _engineMost = Math.Max(_engineMost, Private(_engine));
                    await Task.Delay(50);
                }
            });
        }

        private static long Private(Process process)
        {
            process.Refresh();
            return process.HasExited ? 0 : process.PrivateMemorySize64;
        }

        public (double Window, double Engine) Stop()
        {
            _stop.Cancel();
            _watch.Wait();
            return ((_windowMost - _windowBefore) / Mb, (_engineMost - _engineBefore) / Mb);
        }

        public double Settled()
        {
            WpfThread.Pump();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            return (Private(_window) - _windowBefore) / Mb;
        }

        public void Dispose()
        {
            _stop.Cancel();
            _stop.Dispose();
            _window.Dispose();
            _engine.Dispose();
        }
    }
}
