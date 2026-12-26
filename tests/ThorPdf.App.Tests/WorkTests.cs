using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ThorPdf.App.Printing;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>El avance de los trabajos largos, la espera de Office, elegir qué imprimir y los campos de números.</summary>
[Collection("Preferencias")]
public sealed class WorkTests : ConversionWindow
{
    // ---------------------------------------------------------------- Avance

    /// <summary>Un porcentaje solo aparece si hay algo contado; esperar a la persona no es avanzar, y un aviso atrasado no cuenta.</summary>
    [Fact]
    public void Progress_IsNeverInvented() => With(Document(1), (w, _) =>
    {
        var bar = w.WorkBar;
        var finish = new TaskCompletionSource<int>();
        WorkReport show = null!;
        var running = bar.RunAsync("Convertir", "preparando…", async (report, _) =>
        {
            show = report;
            return await finish.Task;
        });
        WpfThread.Pump();
        Assert.True(bar.IsVisible && bar.Bar.IsIndeterminate);
        Assert.Null(bar.Fraction);
        Assert.Equal("Convertir: preparando…", bar.Text);

        show.Say("página 3 de 12", 3, 12);
        WpfThread.Pump();
        Assert.False(bar.Bar.IsIndeterminate);
        Assert.Equal(0.25, bar.Bar.Value);
        LookTests.Save(w, "139-avance-barra");

        int shown = 0;
        MainWindow.TellOffice(show, OfficeState.NeedsAnswer, "convirtiendo…", OfficeApp.Word, () => ++shown > 0);
        WpfThread.Pump();
        Assert.True(bar.IsWaiting);
        Assert.False(bar.Bar.IsIndeterminate); // detenido no se anima
        Assert.Null(bar.Fraction);
        Assert.Equal("Convertir: Microsoft Word requiere una acción suya para continuar.", bar.Text);
        Assert.True(bar.OpenButton.IsVisible && bar.CancelButton.IsVisible); // también se puede cancelar
        Assert.Equal("Mostrar ventana de Word", bar.OpenButton.Content);
        Press(bar.OpenButton);
        Press(bar.OpenButton); // las veces que haga falta
        Assert.Equal(2, shown);
        LookTests.Save(w, "139-avance-espera");
        MainWindow.TellOffice(show, OfficeState.Working, "convirtiendo…", OfficeApp.Word, () => ++shown > 0);
        WpfThread.Pump();
        Assert.False(bar.IsWaiting || bar.OpenButton.IsVisible); // contestada, el botón se va
        Assert.True(bar.Bar.IsVisible);
        MainWindow.TellOffice(show, OfficeState.NeedsAnswer, "", OfficeApp.Excel, () => true);
        WpfThread.Pump();
        Assert.Equal("Mostrar ventana de Excel", bar.OpenButton.Content);
        // Si no se reconoció la pregunta, se ofrece igual; y si no hay nada que mostrar, se dice.
        MainWindow.TellOffice(show, OfficeState.MayNeedAnswer, "", OfficeApp.PowerPoint, () => false);
        WpfThread.Pump();
        Assert.Equal("Convertir: Microsoft PowerPoint podría estar esperando una respuesta suya.", bar.Text);
        Press(bar.OpenButton);
        WpfThread.Pump();
        Assert.Equal("Convertir: Microsoft PowerPoint no tiene ninguna ventana abierta. Puede esperar un poco más o cancelar.", bar.Text);
        Assert.False(bar.OpenButton.IsVisible);

        show.Finish("guardando…");
        WpfThread.Pump();
        Assert.False(bar.CancelButton.IsVisible); // lo último ya no se deja a medias
        bar.Cancel();
        finish.SetResult(7);
        Assert.Equal(7, WpfThread.Wait(running));
        Assert.False(bar.IsVisible || bar.IsRunning || bar.Bar.IsIndeterminate);

        show.Say("atrasado", 1, 2);
        WpfThread.Pump();
        Assert.False(bar.IsVisible);
    });

    /// <summary>«Cancelar» justo cuando el resultado ya está listo: si todavía no está en un archivo, se respeta; si ya se escribió, decir que se canceló sería falso.</summary>
    [Fact]
    public void CancellingAtTheLastMoment_IsHonoured_UnlessItIsAlreadyWritten() => With(Document(1), (w, _) =>
    {
        foreach (bool inMemory in new[] { true, false })
        {
            var running = w.WorkAsync("Convertir", "preparando…", (_, _) =>
            {
                w.WorkBar.Cancel();
                return Task.FromResult(7);
            }, inMemory: inMemory);
            if (inMemory) Assert.ThrowsAny<OperationCanceledException>(() => WpfThread.Wait(running));
            else Assert.Equal(7, WpfThread.Wait(running));
            Assert.False(w.WorkBar.IsVisible || w.WorkBar.IsRunning);
        }
    });

    /// <summary>Mientras se trabaja se puede leer, pero no cambiar el documento; al terminar, todo vuelve, también si falla o se cancela.</summary>
    [Fact]
    public void WhileWorking_ReadingGoesOn_ButNothingChanges() => With(Document(5), (w, doc) =>
    {
        foreach (string end in new[] { "bien", "error", "cancelar" })
        {
            var finish = new TaskCompletionSource<int>();
            Assert.True(ApplicationCommands.Print.CanExecute(null, w));
            var running = w.WorkAsync("Convertir", "preparando…", async (_, ct) =>
            {
                using var stop = ct.Register(() => finish.TrySetCanceled(ct));
                return await finish.Task;
            });
            WpfThread.Pump();
            Assert.True(w.IsWorking);
            Assert.False(ApplicationCommands.Print.CanExecute(null, w));
            Assert.False(ApplicationCommands.Save.CanExecute(null, w));
            Assert.False(((UIElement)w.FindName("ToolBars")).IsEnabled);
            Assert.True(NavigationCommands.NextPage.CanExecute(null, w));
            int page = doc.CurrentPage;
            NavigationCommands.NextPage.Execute(null, w);
            WpfThread.PumpUntil(() => doc.CurrentPage == page + 1);

            if (end == "bien") finish.SetResult(1);
            else if (end == "error") finish.SetException(new IOException("ficticio"));
            else w.WorkBar.Cancel();
            WpfThread.PumpUntil(() => running.IsCompleted);
            Assert.Equal((end == "bien", end == "cancelar"), (running.IsCompletedSuccessfully, running.IsCanceled));
            _ = running.Exception;
            Assert.False(w.IsWorking || w.WorkBar.IsVisible);
            Assert.True(((UIElement)w.FindName("ToolBars")).IsEnabled);
            Assert.True(ApplicationCommands.Print.CanExecute(null, w));
        }
    });

    // ---------------------------------------------------------------- Office

    [Theory]
    [InlineData("#32770", true, false)] // el aviso de Word antes de convertir un PDF
    [InlineData("NUIDialog", true, false)]
    [InlineData("OpusApp", false, true)] // una ventana de Word: podría ser de la persona
    [InlineData("XLMAIN", false, true)]
    [InlineData("PPTFrameClass", false, true)]
    [InlineData("AlgoNuevo", false, true)] // ante la duda, no se cierra
    [InlineData("MsoSplash", false, false)]
    public void OfficeWindows_AreToldApart(string name, bool question, bool document) =>
        Assert.Equal((question, document), (OfficeWatch.IsQuestion(name), OfficeWatch.IsDocument(name)));

    /// <summary>
    /// Con una pregunta de verdad, de otro programa: se detecta, se puede descartar, y un programa que no es el de oficina no se cierra nunca.
    /// </summary>
    [Fact]
    public void AQuestionOfAnotherProgram_IsSeen_AndOnlyOfficeIsEverClosed()
    {
        using var other = Process.Start(new ProcessStartInfo("powershell", "-NoProfile -Command \"(New-Object -ComObject WScript.Shell).Popup('Pregunta ficticia', 60, 'Ficticio')\"") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            var watch = new OfficeWatch(other.Id, OfficeApp.Word);
            var clock = Stopwatch.StartNew();
            while (watch.Look() != OfficeState.NeedsAnswer)
            {
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(40), "No se vio la pregunta.");
                Thread.Sleep(100);
            }
            Assert.False(watch.Close());
            Assert.False(other.HasExited);
            watch.DismissQuestions();
            Assert.True(other.WaitForExit(20_000), "La pregunta sigue abierta.");
        }
        finally
        {
            if (!other.HasExited) other.Kill(); // es el que abrió esta prueba
        }
    }

    /// <summary>Un archivo como los que deja Office al poner una contraseña: un contenedor antiguo con una parte llamada «EncryptedPackage».</summary>
    private static byte[] Locked(int nameAt, string name = "EncryptedPackage")
    {
        var file = new byte[nameAt + 400];
        ((byte[])[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]).CopyTo(file, 0);
        System.Text.Encoding.Unicode.GetBytes(name).CopyTo(file, nameAt);
        return file;
    }

    [Fact]
    public void AnOfficeFileWithPassword_IsKnownBeforeOpeningOffice()
    {
        string dir = Directory.CreateTempSubdirectory("thor-clave-").FullName;
        try
        {
            string File_(string name, byte[] content)
            {
                string path = Path.Combine(dir, name);
                File.WriteAllBytes(path, content);
                return path;
            }
            foreach (string name in new[] { "a.docx", "a.DOCX", "a.docm", "a.xlsx", "a.xlsm", "a.pptx", "a.pptm" }) Assert.True(OfficeConverter.NeedsPassword(File_(name, Locked(1024))), name);
            Assert.True(OfficeConverter.NeedsPassword(File_("b.docx", Locked(256 * 1024 - 11)))); // el nombre, partido entre dos lecturas
            Assert.True(OfficeConverter.NeedsPassword(File_("c.docx", Locked(900_001))));
            Assert.False(OfficeConverter.NeedsPassword(File_("d.docx", Locked(1024, "WordDocument")))); // uno antiguo con la extensión cambiada
            Assert.False(OfficeConverter.NeedsPassword(File_("e.docx", [0x50, 0x4B, 3, 4, .. Locked(1024)])));
            Assert.False(OfficeConverter.NeedsPassword(File_("f.docx", [])));
            Assert.False(OfficeConverter.NeedsPassword(File_("g.doc", Locked(1024)))); // de los antiguos lo dice Word
            Assert.False(OfficeConverter.NeedsPassword(Path.Combine(dir, "no existe.docx")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
        static System.Runtime.InteropServices.COMException Com(string message, uint code) => new(message, unchecked((int)code));
        Assert.True(OfficeConverter.IsWrongPassword(Com("Sin texto conocido", 0x800A1520))); // el de Word, en cualquier idioma
        Assert.True(OfficeConverter.IsWrongPassword(Com("La contraseña que ha facilitado no es correcta.", 0x800A03EC)));
        Assert.True(OfficeConverter.IsWrongPassword(Com("The password you supplied is not correct.", 0x800A03EC)));
        Assert.False(OfficeConverter.IsWrongPassword(Com("El archivo está dañado.", 0x800A03EC)));
        Assert.False(OfficeConverter.IsWrongPassword(new IOException("password")));
    }

    /// <summary>Dice qué pasa y qué hacer, sin mostrar un error técnico, y no toca el archivo ni crea otro.</summary>
    [Fact]
    public void AnOfficeFileWithPassword_IsExplainedWithoutTechnicalDetails() => With(Document(1), (w, _) =>
    {
        string dir = Directory.CreateTempSubdirectory("thor-clave-").FullName, path = Path.Combine(dir, "Ficticio.docx");
        try
        {
            File.WriteAllBytes(path, Locked(1024));
            byte[] before = File.ReadAllBytes(path);
            bool seen = false;
            w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var notice = w.OwnedWindows.Cast<Window>().Single(o => o.Title == "Convertir a PDF");
                try
                {
                    string text = string.Join('\n', All<TextBlock>(notice).Select(t => t.Text));
                    Assert.Contains("el archivo tiene contraseña", text, StringComparison.Ordinal);
                    Assert.Contains("El archivo original no se modificó.", text, StringComparison.Ordinal);
                    Assert.DoesNotContain("Exception", text, StringComparison.Ordinal);
                    Assert.Empty(All<TextBox>(notice));
                    Assert.Contains(All<Button>(notice), b => Equals(b.Content, "Copiar detalle"));
                    LookTests.Save(notice, "139-office-con-contrasena");
                    seen = true;
                }
                finally
                {
                    notice.Close();
                }
            });
            WpfThread.Wait((Task)typeof(MainWindow).GetMethod("OfficeToPdfAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, [path])!);
            Assert.True(seen);
            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFiles(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    /// <summary>La pregunta de otro programa no queda debajo de THOR, aunque THOR vuelva a ponerse encima, y tampoco si no se sabe qué proceso la abrió.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AQuestionOfOffice_StaysAboveThor(bool known) => WpfThread.Run(() =>
    {
        using var other = Process.Start(new ProcessStartInfo("powershell", "-NoProfile -Command \"(New-Object -ComObject WScript.Shell).Popup('Pregunta ficticia', 60, 'Ficticio')\"") { CreateNoWindow = true, UseShellExecute = false })!;
        var thor = new Window { Width = 500, Height = 400, ShowActivated = false };
        try
        {
            thor.Show();
            var handle = new System.Windows.Interop.WindowInteropHelper(thor).Handle;
            WpfThread.PumpUntil(() => OfficeWatch.OnScreen("powershell").Count > 0);
            var question = OfficeWatch.OnScreen("powershell").Single();
            void Cover()
            {
                foreach (int level in new[] { -1, -2 }) SetWindowPos(handle, level, 0, 0, 0, 0, 0x13);
                Assert.True(OfficeWatch.IsCovered(question));
            }
            var watch = known ? new OfficeWatch(other.Id, OfficeApp.Word) : new OfficeWatch(OfficeWatch.Unknown, OfficeApp.Word, new HashSet<IntPtr>(), "powershell");
            for (int i = 0; i < 3; i++) // la primera vez pasa adelante; las otras, porque THOR la volvió a tapar
            {
                Cover();
                Assert.Equal(OfficeState.NeedsAnswer, watch.Look(bringForward: false));
                Assert.True(OfficeWatch.IsCovered(question));
                Assert.Equal(OfficeState.NeedsAnswer, watch.Look());
                Assert.False(OfficeWatch.IsCovered(question), $"Vuelta {i + 1}");
            }
            // Una que ya estaba antes de empezar es de la persona.
            Assert.Equal(OfficeState.Working, new OfficeWatch(OfficeWatch.Unknown, OfficeApp.Word, new HashSet<IntPtr> { question }, "powershell").Look());
        }
        finally
        {
            thor.Close();
            if (!other.HasExited) other.Kill(); // es el que abrió esta prueba
        }
    });

    /// <summary>
    /// Como en un equipo de verdad: THOR es el programa que se está usando, y la pregunta del otro es de un tipo de ventana que no se conoce. Hasta la beta.7 no se la veía, y por
    /// eso tampoco se avisaba ni se la traía adelante.
    /// </summary>
    [Theory]
    [InlineData(true, "")]
    [InlineData(true, "minimizada")]
    [InlineData(true, "fuera")]
    [InlineData(false, "")]
    public void AQuestionOfAnUnknownKind_ComesForward_WhileThorIsInUse(bool known, string where)
    {
        const string Script = "Add-Type -AssemblyName System.Windows.Forms; $o=New-Object System.Windows.Forms.Form; [void]$o.Handle; $d=New-Object System.Windows.Forms.Form; $d.Text='Microsoft Word'; "
            + "$d.Width=360; $d.Height=220; $d.StartPosition='CenterScreen'; $d.ShowInTaskbar=$false; [void]$d.ShowDialog($o)";
        using var other = Process.Start(new ProcessStartInfo("powershell", $"-NoProfile -Command \"{Script}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        Window thor = null!;
        Point middle = default;
        try
        {
            var clock = Stopwatch.StartNew();
            while (OfficeWatch.OnScreen("powershell").Count == 0)
            {
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(40), "No apareció la pregunta.");
                Thread.Sleep(50);
            }
            var question = OfficeWatch.OnScreen("powershell").Single();
            WpfThread.Run(() =>
            {
                thor = new Window { Title = "THOR ficticio", Width = 900, Height = 650, WindowStartupLocation = WindowStartupLocation.CenterScreen };
                thor.Show();
                WpfThread.Pump();
                middle = thor.PointToScreen(new Point(60, 200));
            });
            void Use()
            {
                RealInput.Click(middle);
                WaitFor(() => RealInput.ActiveProcess() == Environment.ProcessId, "THOR no quedó activo.");
            }
            void WaitFor(Func<bool> done, string what)
            {
                var since = Stopwatch.StartNew();
                while (!done())
                {
                    Assert.True(since.Elapsed < TimeSpan.FromSeconds(10), what);
                    Thread.Sleep(50);
                }
            }
            var watch = known ? new OfficeWatch(other.Id, OfficeApp.Word) : new OfficeWatch(OfficeWatch.Unknown, OfficeApp.Word, new HashSet<IntPtr>(), "powershell");
            OfficeState Look() { var state = OfficeState.Working; WpfThread.Run(() => state = watch.Look()); return state; }

            Use();
            Assert.True(OfficeWatch.IsCovered(question)); // lo que se veía en la beta.7
            WaitFor(() => Look() == OfficeState.NeedsAnswer, "No se vio la pregunta.");
            WaitFor(() => RealInput.ActiveProcess() == other.Id, "La pregunta no recibió el teclado la primera vez.");
            Assert.False(OfficeWatch.IsCovered(question));

            // Volver a THOR: la pregunta queda a la vista, pero no se le quita el teclado a nadie una y otra vez.
            Use();
            for (int i = 0; i < 4; i++)
            {
                Assert.Equal(OfficeState.NeedsAnswer, Look());
                Assert.False(OfficeWatch.IsCovered(question));
                Assert.Equal(Environment.ProcessId, RealInput.ActiveProcess());
                Thread.Sleep(100);
            }

            if (where == "minimizada") ShowWindow(question, 6);
            if (where == "fuera") SetWindowPos(question, 0, -20000, -20000, 0, 0, 0x15);
            Use();
            bool shown = false;
            WpfThread.Run(() => shown = watch.Show()); // el botón «Mostrar ventana de Word»
            Assert.True(shown);
            WaitFor(() => RealInput.ActiveProcess() == other.Id, "El botón no llevó a la pregunta.");
            Assert.False(OfficeWatch.IsCovered(question));
            Assert.True(IsWindowOnScreen(question));

            // Cancelar desde THOR la contesta, sin cerrar el programa a la fuerza.
            Assert.False(watch.Close());
            Assert.False(other.HasExited);
            watch.DismissQuestions();
            Assert.True(other.WaitForExit(20_000), "La pregunta sigue abierta.");
            WpfThread.Run(() => shown = watch.Show());
            Assert.False(shown); // ya no está
        }
        finally
        {
            WpfThread.Run(() => thor?.Close());
            if (!other.HasExited) other.Kill(); // es el que abrió esta prueba
        }
    }

    /// <summary>
    /// Una ventana cerrada no sigue trabajando. Seguían su revisión de la memoria y su recolección después de cada trabajo grande, y también la lista de recientes: en las pruebas se juntaban cientos,
    /// y la que viniera después de una conversión larga tardaba casi cuatro minutos en abrir su documento.
    /// </summary>
    [Fact]
    public void AClosedWindow_StopsWorking() => With(Document(1), (_, _) =>
    {
        var closed = new MainWindow { ShowActivated = false };
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        bool Runs(string timer) => ((DispatcherTimer)typeof(MainWindow).GetField(timer, Hidden)!.GetValue(closed)!).IsEnabled;
        bool Listens(Type type, string notice) => ((Delegate?)type.GetField(notice, Hidden)!.GetValue(null))?.GetInvocationList().Any(d => HeldBy(d.Target)) == true;
        // Según lo que use, el aviso apunta a la ventana o a lo que el compilador arma para guardarla.
        bool HeldBy(object? target) => target == closed || target?.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance).Any(f => f.GetValue(target) == closed) == true;
        closed.Show();
        WpfThread.Pump();
        Assert.True(Runs("_memoryTimer") && Listens(typeof(MainWindow), "AfterLargeWork") && Listens(typeof(RecentFiles), "Changed"));
        typeof(MainWindow).GetMethod("ScheduleCollect", Hidden)!.Invoke(closed, [false]);
        Assert.True(Runs("_collectTimer"));
        closed.Close();
        Assert.False(Runs("_memoryTimer") || Runs("_collectTimer") || Listens(typeof(MainWindow), "AfterLargeWork") || Listens(typeof(RecentFiles), "Changed"));
    });

    /// <summary>Lo último, si no se reconoce la pregunta: un programa detenido con una ventana que no parece un diálogo se puede mostrar igual con el botón, y no se cierra.</summary>
    [Fact]
    public void AStalledProgram_OffersItsWindow_EvenIfItIsNotAQuestion()
    {
        const string Script = "Add-Type -AssemblyName System.Windows.Forms; $f=New-Object System.Windows.Forms.Form; $f.Text='Ficticio'; [void]$f.ShowDialog()";
        using var other = Process.Start(new ProcessStartInfo("powershell", $"-NoProfile -Command \"{Script}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            // Sin saber cuál abrió THOR, una ventana que no es un diálogo puede ser un documento de la persona.
            var watch = new OfficeWatch(OfficeWatch.Unknown, OfficeApp.Word, new HashSet<IntPtr>(), "powershell");
            var clock = Stopwatch.StartNew();
            while (OfficeWatch.OnScreen("powershell").Count == 0 && clock.Elapsed < TimeSpan.FromSeconds(40)) Thread.Sleep(50);
            var window = OfficeWatch.OnScreen("powershell").Single();
            var state = watch.Look();
            while ((state = watch.Look()) == OfficeState.Working)
            {
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(70), "No se notó que está detenido.");
                Thread.Sleep(200);
            }
            Assert.Equal(OfficeState.MayNeedAnswer, state);
            Assert.True(watch.Show());
            Assert.False(OfficeWatch.IsCovered(window));
            watch.DismissQuestions();
            Assert.False(other.WaitForExit(1500), "Se cerró una ventana que puede ser de la persona.");
        }
        finally
        {
            if (!other.HasExited) other.Kill(); // es el que abrió esta prueba
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint otherwise);
    private static bool IsWindowOnScreen(IntPtr window) => !IsIconic(window) && MonitorFromWindow(window, 0) != IntPtr.Zero;

    /// <summary>Un diálogo que ya estaba al empezar es de la persona: no se lo trae ni se lo cierra.</summary>
    [Fact]
    public void AQuestionThatWasAlreadyThere_IsLeftAlone()
    {
        using var other = Process.Start(new ProcessStartInfo("powershell", "-NoProfile -Command \"(New-Object -ComObject WScript.Shell).Popup('Pregunta ficticia', 60, 'Microsoft Word')\"") { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            var clock = Stopwatch.StartNew();
            while (OfficeWatch.OnScreen("powershell").Count == 0 && clock.Elapsed < TimeSpan.FromSeconds(40)) Thread.Sleep(50);
            var before = OfficeWatch.OnScreen("powershell");
            Assert.Single(before);
            var watch = new OfficeWatch(OfficeWatch.Unknown, OfficeApp.Word, before, "powershell");
            for (int i = 0; i < 3; i++) Assert.Equal(OfficeState.Working, watch.Look());
            Assert.False(watch.Show());
            watch.DismissQuestions();
            Assert.False(other.WaitForExit(1500), "Se cerró un diálogo de la persona.");
        }
        finally
        {
            if (!other.HasExited) other.Kill(); // es el que abrió esta prueba
        }
    }

    // ---------------------------------------------------------------- Imprimir

    private static (PrintWindow Window, List<CommentThread> Threads) Print(MainWindow w, DocumentViewModel doc)
    {
        var threads = new List<CommentThread>();
        var window = MainWindow.CreatePrintWindow(doc, doc.Client!, new Size(600, 800), true, threads);
        (window.Owner, window.ShowActivated) = (w, false);
        window.Show();
        WpfThread.Wait(window.Shown);
        return (window, threads);
    }

    [Fact]
    public void Printing_ChoosesPages_OfEveryKind() => With(Document(12), (w, doc) =>
    {
        var (window, _) = Print(w, doc);
        WpfThread.Wait(window.Shown);
        foreach (var (pages, parity, expected) in new (string?, int, int[])[]
        {
            (null, 0, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]), ("actual", 0, [1]), ("2-4", 0, [2, 3, 4]), ("8,11", 0, [8, 11]), ("1-5,8,11", 0, [1, 2, 3, 4, 5, 8, 11]),
            (null, 1, [1, 3, 5, 7, 9, 11]), (null, 2, [2, 4, 6, 8, 10, 12]), ("1-5,8,11", 2, [2, 4, 8]),
        })
        {
            window.Choose(pages, parity);
            Assert.Equal(expected, window.Choice!.Pages.Select(p => p + 1));
            Assert.Equal("", window.Problem);
        }
        foreach (string bad in new[] { "13", "0", "a", "3-x", "8,,11x" })
        {
            window.Choose(bad);
            Assert.Null(window.Choice);
            Assert.NotEqual("", window.Problem);
        }
        // La vista previa recorre solo las elegidas.
        window.Choose("8,11");
        WpfThread.Wait(window.Shown);
        Assert.Equal("Hoja 1 de 2: página 8", window.Where);
        window.Turn(1);
        WpfThread.Wait(window.Shown);
        Assert.Equal("Hoja 2 de 2: página 11", window.Where);
        Assert.NotNull(window.Sheet);
        LookTests.Save(window, "139-imprimir-paginas");
        window.Close();
    });

    /// <summary>Solo las páginas con comentarios, y su texto en hojas aparte al final. El documento no cambia por imprimirlo.</summary>
    [Fact]
    public void Printing_CanTakeTheCommentedPages_AndASummary()
    {
        byte[] commented = [];
        With(Document(6), (_, doc) =>
        {
            WpfThread.Wait(doc.AddNoteAsync(doc.Pages[1], 0.3, 0.3, "Falta la firma", 0xFFE600));
            WpfThread.Wait(doc.AddNoteAsync(doc.Pages[4], 0.3, 0.3, "Un comentario largo. " + string.Concat(Enumerable.Repeat("Texto inventado para llenar más de una hoja. ", 400)), 0xFFE600));
            commented = WpfThread.Wait(doc.Client!.SaveWithChangesAsync(CancellationToken.None));
            WpfThread.Wait(doc.UndoAnnotationAsync());
            WpfThread.Wait(doc.UndoAnnotationAsync());
        });
        With(commented, (w, doc) =>
        {
            var (window, threads) = Print(w, doc);
            WpfThread.PumpUntil(() => threads.Count == 2);
            WpfThread.Pump();
            window.Choose("comentarios");
            Assert.Equal([1, 4], window.Choice!.Pages);
            window.Choose("comentarios", summary: true);
            WpfThread.Wait(window.Shown);
            window.Turn(2);
            WpfThread.Wait(window.Shown);
            Assert.Contains("resumen", window.Where, StringComparison.Ordinal);
            LookTests.Save(window, "139-imprimir-resumen");
            window.Choose("1-3", comments: false, summary: true); // solo los de esas páginas
            Assert.False(window.Choice!.Comments);

            var sheets = CommentSummary.Draw("Ficticio", threads, new Size(600, 800));
            string text = string.Concat(sheets.SelectMany(Words));
            Assert.InRange(sheets.Count, 3, 12);
            Assert.Contains("Falta la firma", text, StringComparison.Ordinal);
            Assert.Equal(400, System.Text.RegularExpressions.Regex.Count(text, "Texto inventado")); // entero, repartido entre hojas
            Assert.All(sheets, s => Assert.True(s.Bounds.Right <= 600 && s.Bounds.Bottom <= 800, $"Se sale del papel: {s.Bounds}"));
            Assert.Empty(CommentSummary.Draw("Ficticio", [], new Size(600, 800)));

            var paginator = new PdfPaginator(doc.Client!, doc.Pages, [1, 4], new Size(600, 800), null, true, sheets);
            Assert.Equal(2 + sheets.Count, paginator.PageCount);
            Assert.NotNull(paginator.GetPage(2).Visual);
            window.Close();
        });

        static IEnumerable<string> Words(Drawing drawing) => drawing switch
        {
            DrawingGroup group => group.Children.SelectMany(Words),
            GlyphRunDrawing run => [string.Concat(run.GlyphRun.Characters)],
            _ => [],
        };
    }

    [Fact]
    public void AnAuthorWhoForbidsPrinting_IsRespected()
    {
        byte[] pdf = [];
        With(Document(2), (_, doc) => pdf = WpfThread.Wait(doc.Client!.ProtectAsync(new ProtectRequest("", "permisos", false, true, true, true, true, true), CancellationToken.None)));
        With(pdf, (w, doc) =>
        {
            string? told = null;
            w.Converted = t => told = t;
            Assert.False(doc.CanPrint);
            ApplicationCommands.Print.Execute(null, w);
            WpfThread.Pump();
            Assert.Contains("no permite imprimirlo", told!, StringComparison.Ordinal);
            Assert.Empty(w.OwnedWindows);
        });
    }

    // ---------------------------------------------------------------- Campos de números

    /// <summary>
    /// Al escribir, el tema de Windows pone una «×» dentro del campo. En los angostos tapaba lo escrito: tiene que verse entero, con la «×» puesta, en los dos idiomas y con
    /// las escalas de Windows de 100 a 200 %.
    /// </summary>
    [Fact]
    public void ShortFields_ShowTheirWholeValue_WhileTyping() => With(Document(3), (w, doc) =>
    {
        foreach (var language in new[] { AppLanguage.Spanish, AppLanguage.English })
        {
            Preferences.Language = language;
            Localization.Install();
            ThorTheme.Refresh(Application.Current);
            var bad = new List<string>();
            int looked = 0;
            Check(w, "ventana");
            foreach (var (name, create) in new (string, Func<Window>)[]
            {
                ("recortar", () => new PageShapeDialog([new OrganizerItem(0, 0, "", 612, 792, 0) { Position = 1 }])), ("en blanco", () => new BlankPageDialog(new OrganizerItem(0, 0, "", 612, 792, 0) { Position = 1 }, true)),
                ("comprimir", () => new CompressDialog("Contrato.pdf", 18_400_000, null!)), ("dividir", () => new OrganizeDialog("Contrato", 48, 3, OrganizeOperation.Split, [])),
                ("imágenes", () => new ExportImagesDialog([(595, 842)], 0)), ("fotos", () => new ImagesToPdfWindow([Dot()], _ => { })), ("lote", () => new BatchWindow([])),
            })
            {
                var window = create();
                window.Show();
                WpfThread.Pump();
                Check(window, name);
                if ((name is "recortar" or "comprimir") && language == AppLanguage.Spanish) Photograph(window, "139-campos-" + name);
                window.Close();
            }
            Assert.True(looked >= 5 * 14, $"Se miraron {looked} campos.");
            Assert.True(bad.Count == 0, string.Join(Environment.NewLine, bad));

            void Check(Window window, string where)
            {
                foreach (var box in All<TextBox>(window).Where(b => b.Width is > 0 and < 130).ToList())
                {
                    string name = $"{where} ({System.Windows.Automation.AutomationProperties.GetName(box)}";
                    if (box.IsVisible && box.ActualWidth < box.Width - 0.5) bad.Add($"{name}): pide {box.Width:0} y le dan {box.ActualWidth:0}");
                    string longest = box.MaxLength switch { 3 => "100", 4 => "1000", 5 => "88,88", 6 => "88888", 7 => "1999,88", _ => box.Width < 70 ? "100" : "1888,8" };
                    foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2 })
                    {
                        looked++;
                        // Un campo igual, solo: cambiar la escala de la ventana entera la mueve y la agranda mientras se la mide.
                        var copy = new TextBox
                        {
                            Style = box.Style, Width = box.Width, MinWidth = box.MinWidth, Padding = box.Padding, BorderThickness = box.BorderThickness, FontSize = box.FontSize, FontFamily = box.FontFamily,
                            TextWrapping = box.TextWrapping, TextAlignment = box.TextAlignment, HorizontalContentAlignment = box.HorizontalContentAlignment, Text = longest,
                        };
                        var root = new Border { Child = copy };
                        VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
                        Lay();
                        if (copy.Template?.FindName("DeleteButton", copy) is not Button clear)
                        {
                            bad.Add($"{name}): la plantilla del campo cambió y ya no se sabe dónde está la «×»");
                            continue;
                        }
                        if (copy.TextWrapping == TextWrapping.NoWrap) ShowClear(clear);
                        else Assert.NotEqual(Visibility.Visible, clear.Visibility); // en las barras no hay lugar, y al entrar se elige todo lo escrito
                        Lay();
                        if (copy.ExtentWidth > copy.ViewportWidth + 0.5) bad.Add($"{name}, {scale:0%}): «{longest}» pide {copy.ExtentWidth:0} y hay {copy.ViewportWidth:0}");

                        void Lay()
                        {
                            root.Measure(new Size(400, 100));
                            root.Arrange(new Rect(root.DesiredSize));
                            root.UpdateLayout();
                        }
                    }
                }
            }
        }

        // Sin ninguna imagen, esa ventana abre sola el selector de archivos de Windows, que nadie cerraría.
        string Dot()
        {
            string path = Path.Combine(_dir, "punto.png");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(new WriteableBitmap(8, 8, 96, 96, PixelFormats.Bgr24, null)));
            using var file = File.Create(path);
            encoder.Save(file);
            return path;
        }

        static void ShowClear(Button clear) => (clear.Visibility, clear.Margin) = (Visibility.Visible, new Thickness(0, 4, 4, 4));

        // Como se ve al escribir: con el número y la «×» en todos a la vez.
        static void Photograph(Window window, string file)
        {
            foreach (var box in All<TextBox>(window).Where(b => b.IsVisible && b.Width is > 0 and < 130).ToList())
            {
                box.Text = box.MaxLength is 5 or 7 ? "20,5" : "100";
                if (box.Template.FindName("DeleteButton", box) is Button clear) ShowClear(clear);
            }
            window.UpdateLayout();
            LookTests.Save(window, file);
        }
    });
}
