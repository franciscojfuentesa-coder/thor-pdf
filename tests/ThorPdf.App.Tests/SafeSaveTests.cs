using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using System.Windows.Threading;
using ThorPdf.App;
using ThorPdf.App.Engine;
using ThorPdf.App.ViewModels;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Xunit;

namespace ThorPdf.App.Tests;

/// <summary>
/// Guardar sin perder nada: otro programa que toca el archivo, un disco lleno o desconectado, un archivo bloqueado, un motor que
/// cae a la mitad y un resultado dañado. El disco es uno virtual y pequeño, creado para la prueba: nunca se llena el del equipo.
/// </summary>
[Collection("Preferencias")]
public sealed class SafeSaveTests : IDisposable
{
    private readonly string _previousPreferences = Preferences.FilePath, _previousRecent = RecentFiles.FilePath;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-guardar-{Guid.NewGuid():N}");

    public SafeSaveTests()
    {
        Directory.CreateDirectory(_dir);
        Preferences.FilePath = Path.Combine(_dir, "preferencias.json");
        RecentFiles.FilePath = Path.Combine(_dir, "recientes.json");
        Preferences.Reset();
        RecentFiles.Reset();
        Preferences.Language = AppLanguage.Spanish;
        Preferences.Theme = AppTheme.Light;
    }

    public void Dispose()
    {
        SafeFile.Reached = null;
        WpfThread.Run(() =>
        {
            Preferences.FilePath = _previousPreferences;
            RecentFiles.FilePath = _previousRecent;
            Preferences.Reset();
            RecentFiles.Reset();
            L.Use(null);
            LiveText.Instance.Refresh();
        });
        Directory.Delete(_dir, recursive: true);
    }

    private sealed class Scene(MainWindow window)
    {
        public MainWindow Window { get; } = window;
        public List<SaveProblem> Problems { get; } = [];

        /// <summary>Qué responder a cada aviso, en orden. Un aviso de más hace fallar la prueba.</summary>
        public Queue<Func<SaveChoice>> Answers { get; } = new();

        /// <summary>El texto del último aviso de error con detalle técnico; la prueba lo cierra.</summary>
        public string? Error { get; set; }

        public DocumentViewModel Open(string path)
        {
            WpfThread.Wait(Window.OpenFileAsync(path));
            var doc = Documents(Window).Last(d => d.FilePath == path);
            Assert.True(doc.IsLoaded, doc.Error);
            WpfThread.PumpUntil(() => doc.Pages[0].Image is not null);
            return doc;
        }

        public bool Save(DocumentViewModel doc, string target)
        {
            Window.ChooseTarget = _ => target;
            var save = (Task<bool>)typeof(MainWindow).GetMethod("SaveAnnotatedAsync", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(Window, [doc])!;
            WpfThread.Wait(save);
            return save.Result;
        }

        public SaveChoice Elsewhere(string target)
        {
            Window.ChooseTarget = _ => target;
            return SaveChoice.Elsewhere;
        }
    }

    private static ObservableCollection<DocumentViewModel> Documents(MainWindow w) =>
        (ObservableCollection<DocumentViewModel>)typeof(MainWindow).GetField("_documents", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(w)!;

    private static void WithWindow(Action<Scene> test) => WpfThread.Run(() =>
    {
        Localization.Install();
        ThorTheme.Refresh(Application.Current);
        var w = new MainWindow { ShowActivated = false, AskBeforeReopening = _ => MessageBoxResult.Yes };
        var scene = new Scene(w);
        w.AskSaveProblem = problem =>
        {
            scene.Problems.Add(problem);
            return scene.Answers.TryDequeue(out var answer) ? answer() : SaveChoice.Cancel;
        };
        var closer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Normal, (_, _) =>
        {
            if (Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.Title == "THOR PDF — Error") is not { } error) return;
            scene.Error = string.Join('\n', Texts(error));
            error.Close();
        }, Dispatcher.CurrentDispatcher);
        try
        {
            w.Show();
            WpfThread.Pump();
            test(scene);
        }
        finally
        {
            closer.Stop();
            SafeFile.Reached = null;
            foreach (var doc in Documents(w).ToList()) WpfThread.Wait(doc.DisposeAsync().AsTask());
            Documents(w).Clear();
            w.Close();
            WpfThread.Pump();
        }
    }, minutes: 5);

    private static IEnumerable<string> Texts(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is System.Windows.Controls.TextBlock block) yield return block.Text;
            if (child is System.Windows.Controls.TextBox box) yield return box.Text;
            foreach (string text in Texts(child)) yield return text;
        }
    }

    private string Document(string name = "Informe.pdf", int pages = 3)
    {
        string path = Path.Combine(_dir, name);
        EngineMemoryExperiment.WriteIllustrated(path, pages, withText: true);
        return path;
    }

    private static void Note(DocumentViewModel doc, string text) => WpfThread.Wait(doc.AddNoteAsync(doc.Pages[0], 0.5, 0.5, text, 0xFFE600));

    private static string[] Notes(DocumentViewModel doc)
    {
        var list = doc.Client!.ListAnnotationsAsync(CancellationToken.None);
        WpfThread.Wait(list);
        return [.. list.Result.Items.Select(i => i.Contents)];
    }

    /// <summary>El archivo tiene esas notas, visto por un motor nuevo.</summary>
    private static void AssertHas(Scene s, string path, params string[] notes)
    {
        string look = Path.Combine(Path.GetDirectoryName(path)!, $"mirar-{Guid.NewGuid():N}.pdf");
        File.Copy(path, look);
        Assert.Equal(notes, Notes(s.Open(look)));
    }

    /// <summary>No se guardó: el documento sigue abierto, con su cambio, y no quedan temporales.</summary>
    private static void AssertStillPending(DocumentViewModel doc, string folder, params string[] notes)
    {
        Assert.True(doc.HasUnsavedChanges);
        Assert.False(doc.EngineStopped);
        Assert.Equal(notes, Notes(doc));
        AssertNoLeftovers(folder);
    }

    private static void AssertNoLeftovers(string folder) => Assert.DoesNotContain(Directory.GetFiles(folder), f => f.Contains(".thor-", StringComparison.Ordinal));

    /// <summary>Lo que hacen muchos programas al guardar: escribir aparte y poner el nuevo en lugar del anterior.</summary>
    private static void ReplaceOutside(string path, byte[] content, DateTime? written = null)
    {
        string aside = path + ".otro";
        File.WriteAllBytes(aside, content);
        if (written is { } when) File.SetLastWriteTimeUtc(aside, when);
        File.Move(path, path + ".anterior");
        File.Move(aside, path);
        File.Delete(path + ".anterior");
    }

    // ---------------------------------------------------------------- Otro programa cambia el archivo

    [Fact]
    public void SomeoneElseReplacedTheFile_IsNotOverwritten_EvenWithTheSameSizeAndDate() => WithWindow(s =>
    {
        string path = Document();
        byte[] original = File.ReadAllBytes(path);
        var date = File.GetLastWriteTimeUtc(path);
        var doc = s.Open(path);
        Note(doc, "Mi nota");
        Assert.ThrowsAny<IOException>(() => File.WriteAllBytes(path, original)); // mientras está abierto nadie escribe encima

        byte[] theirs = (byte[])original.Clone();
        theirs[original.Length / 2] ^= 1;
        ReplaceOutside(path, theirs, date);
        s.Answers.Enqueue(() => SaveChoice.Cancel);
        Assert.False(s.Save(doc, path));
        Assert.Contains("Otro programa cambió", s.Problems.Single().Text, StringComparison.Ordinal);
        Assert.False(s.Problems[0].CanRetry);
        Assert.Equal(theirs, File.ReadAllBytes(path));
        AssertStillPending(doc, _dir, "Mi nota");

        string other = Path.Combine(_dir, "Mi versión.pdf");
        s.Answers.Enqueue(() => s.Elsewhere(other));
        Assert.True(s.Save(doc, path));
        Assert.False(doc.HasUnsavedChanges);
        Assert.Equal(theirs, File.ReadAllBytes(path));
        AssertHas(s, other, "Mi nota");

        // Desde ahora el documento también vigila la copia, y puede seguir guardando en ella.
        Note(doc, "Otra más");
        Assert.True(s.Save(doc, other));
        AssertHas(s, other, "Mi nota", "Otra más");
        Note(doc, "La tercera");
        ReplaceOutside(other, original);
        Assert.False(s.Save(doc, other));
        Assert.Equal(original, File.ReadAllBytes(other));
        Assert.Equal(3, s.Problems.Count);
        Assert.Null(s.Error);
    });

    [Fact]
    public void AnIdenticalCopy_AndANewName_AreSavedWithoutAsking() => WithWindow(s =>
    {
        string path = Document();
        byte[] original = File.ReadAllBytes(path);
        var doc = s.Open(path);
        Note(doc, "Uno");
        ReplaceOutside(path, original); // una carpeta sincronizada que lo volvió a bajar igual
        Assert.True(s.Save(doc, path));
        AssertHas(s, path, "Uno");

        // Otro archivo que THOR no conoce: reemplazarlo ya lo confirmó el cuadro de Windows.
        string unknown = Path.Combine(_dir, "Ya existía.pdf");
        File.WriteAllBytes(unknown, original);
        Note(doc, "Dos");
        Assert.True(s.Save(doc, unknown));
        AssertHas(s, unknown, "Uno", "Dos");

        // Y uno que no existe, aunque THOR ya no encuentre el original.
        File.Delete(path);
        string fresh = Path.Combine(_dir, "Nuevo.pdf");
        Note(doc, "Tres");
        Assert.True(s.Save(doc, fresh));
        AssertHas(s, fresh, "Uno", "Dos", "Tres");
        Assert.Empty(s.Problems);
        AssertNoLeftovers(_dir);
    });

    /// <summary>El recorrido completo: el motor se cae, se recupera, se guarda, se cierra y al volver a abrir el archivo está todo.</summary>
    [Fact]
    public void AfterRecoveringTheEngine_WhatIsSavedIsInTheFile() => WithWindow(s =>
    {
        string path = Document();
        var doc = s.Open(path);
        Note(doc, "Antes de la caída");
        int first = doc.EngineProcessId!.Value;
        using (var engine = System.Diagnostics.Process.GetProcessById(first)) { engine.Kill(); engine.WaitForExit(); }
        WpfThread.Wait(doc.LoadCommentsAsync()); // cualquier pedido descubre la caída
        WpfThread.PumpUntil(() => doc.EngineStopped);
        var reopen = s.Window.ReopenDocumentAsync(doc);
        WpfThread.Wait(reopen);
        Assert.True(reopen.Result);
        Assert.NotEqual(first, doc.EngineProcessId);
        Assert.True(doc.HasUnsavedChanges);
        Note(doc, "Después de recuperar");
        Assert.True(s.Save(doc, path));
        Assert.False(doc.HasUnsavedChanges);
        Documents(s.Window).Remove(doc);
        WpfThread.Wait(doc.DisposeAsync().AsTask());
        AssertHas(s, path, "Antes de la caída", "Después de recuperar");
        Assert.Empty(s.Problems);
        AssertNoLeftovers(_dir);
    });

    // ---------------------------------------------------------------- El original ya no está

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IfTheOriginalIsGone_ItAsksBeforeCreatingItAgain(bool renamed) => WithWindow(s =>
    {
        string path = Document(), moved = Path.Combine(_dir, "Otro nombre.pdf"), other = Path.Combine(_dir, "Mi versión.pdf");
        byte[] original = File.ReadAllBytes(path);
        var doc = s.Open(path);
        Note(doc, "Uno");
        if (renamed) File.Move(path, moved);
        else File.Delete(path);
        // Reemplazar el original se pregunta solo si hay algo que reemplazar: antes salían dos avisos seguidos y contradictorios.
        int questions = 0;
        s.Window.AskReplace = _ => ++questions > 0;

        // Cancelar: no aparece ningún archivo y nada se pierde.
        bool wrote = false;
        SafeFile.Reached = (_, _) => wrote = true;
        Assert.False(s.Save(doc, path));
        Assert.False(wrote); // se pregunta antes de generar el documento, no después
        SafeFile.Reached = null;
        var problem = s.Problems.Single();
        Assert.True(problem.CanRecreate);
        Assert.False(problem.CanRetry);
        Assert.False(File.Exists(path));
        AssertStillPending(doc, _dir, "Uno");

        // Con otro nombre.
        s.Answers.Enqueue(() => s.Elsewhere(other));
        Assert.True(s.Save(doc, path));
        Assert.False(File.Exists(path));
        Assert.False(doc.HasUnsavedChanges);
        AssertHas(s, other, "Uno");

        // Volver a crearlo; después se sigue guardando en él sin preguntar.
        Note(doc, "Dos");
        s.Answers.Enqueue(() => SaveChoice.Recreate);
        Assert.True(s.Save(doc, path));
        AssertHas(s, path, "Uno", "Dos");
        Assert.Equal(0, questions);
        Note(doc, "Tres");
        Assert.True(s.Save(doc, path));
        Assert.Equal(1, questions); // ya existe otra vez
        AssertHas(s, path, "Uno", "Dos", "Tres");
        s.Window.AskReplace = _ => false;
        Assert.False(s.Save(doc, path));
        Assert.Equal(3, s.Problems.Count);
        if (renamed) Assert.Equal(original, File.ReadAllBytes(moved));
        Assert.Null(s.Error);
        AssertNoLeftovers(_dir);
    });

    [Fact]
    public void IfTheOriginalDisappearsWhileSaving_ItAlsoAsks() => WithWindow(s =>
    {
        string path = Document();
        byte[] theirs = File.ReadAllBytes(Document("Otro.pdf", pages: 2));
        var doc = s.Open(path);
        Note(doc, "Mi nota");
        SafeFile.Reached = (step, _) =>
        {
            if (step == "reemplazar") File.Delete(path);
        };
        Assert.False(s.Save(doc, path));
        Assert.True(s.Problems.Single().CanRecreate);
        Assert.False(File.Exists(path));
        AssertStillPending(doc, _dir, "Mi nota");

        // Se acepta crearlo, pero justo antes aparece ahí otro archivo: tampoco se reemplaza.
        SafeFile.Reached = (step, _) =>
        {
            if (step == "reemplazar") File.WriteAllBytes(path, theirs);
        };
        s.Answers.Enqueue(() => SaveChoice.Recreate);
        Assert.False(s.Save(doc, path));
        SafeFile.Reached = null;
        Assert.Equal(3, s.Problems.Count);
        Assert.Contains("Otro programa cambió", s.Problems[2].Text, StringComparison.Ordinal);
        Assert.Equal(theirs, File.ReadAllBytes(path));
        AssertStillPending(doc, _dir, "Mi nota");
    });

    [Fact]
    public void AChangeJustBeforeReplacing_IsAlsoSeen() => WithWindow(s =>
    {
        string path = Document();
        var doc = s.Open(path);
        Note(doc, "Mi nota");
        byte[] theirs = File.ReadAllBytes(Document("Otro.pdf", pages: 2));
        SafeFile.Reached = (step, _) =>
        {
            if (step == "reemplazar") ReplaceOutside(path, theirs);
        };
        Assert.False(s.Save(doc, path));
        SafeFile.Reached = null;
        Assert.Contains("Otro programa cambió", s.Problems.Single().Text, StringComparison.Ordinal);
        Assert.Equal(theirs, File.ReadAllBytes(path));
        AssertStillPending(doc, _dir, "Mi nota");
    });

    [Fact]
    public void WhatChangesWhileSaving_StaysPending() => WithWindow(s =>
    {
        string path = Document();
        var doc = s.Open(path);
        Note(doc, "Antes");
        Task? late = null;
        SafeFile.Reached = (step, _) =>
        {
            if (step == "escrito") late ??= doc.AddNoteAsync(doc.Pages[1], 0.5, 0.5, "Mientras se guardaba", 0xFFE600);
        };
        Assert.True(s.Save(doc, path));
        SafeFile.Reached = null;
        WpfThread.Wait(late!);
        Assert.True(doc.HasUnsavedChanges);
        AssertHas(s, path, "Antes");
        Assert.True(s.Save(doc, path));
        Assert.False(doc.HasUnsavedChanges);
        AssertHas(s, path, "Antes", "Mientras se guardaba");
        Assert.Empty(s.Problems);
    });

    /// <summary>
    /// Con contraseña, tras una caída nadie más lee el archivo hasta que se vuelve a escribir la contraseña. THOR lo mantiene abierto:
    /// así no se le puede cambiar el contenido conservando identidad, tamaño y fecha, que no se notaría.
    /// </summary>
    [Fact]
    public void WithAPassword_TheFileStaysProtected_EvenIfTheEngineStops() => WithWindow(s =>
    {
        const string password = "Clave de prueba";
        string path = Path.Combine(_dir, "Con contraseña.pdf");
        var plain = s.Open(Document());
        var locked = plain.Client!.ProtectAsync(new ProtectRequest(password, "", true, true, true, true, true, true), CancellationToken.None);
        WpfThread.Wait(locked);
        File.WriteAllBytes(path, locked.Result);
        var typist = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Normal, (_, _) =>
        {
            if (Application.Current.Windows.OfType<PasswordDialog>().FirstOrDefault(d => d.IsLoaded) is not { } dialog) return;
            ((System.Windows.Controls.PasswordBox)typeof(PasswordDialog).GetField("_box", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(dialog)!).Password = password;
            dialog.DialogResult = true;
        }, Dispatcher.CurrentDispatcher);
        try
        {
            var doc = s.Open(path);
            Note(doc, "Mi nota");
            using (var engine = Process.GetProcessById(doc.EngineProcessId!.Value))
            {
                engine.Kill();
                engine.WaitForExit();
            }
            WpfThread.PumpUntil(() => doc.EngineStopped);
            Assert.ThrowsAny<IOException>(() => File.WriteAllBytes(path, locked.Result));
            Assert.True(s.Save(doc, path));
            Assert.False(doc.HasUnsavedChanges);
            Assert.Equal(["Mi nota"], Notes(s.Open(path)));
            Assert.Empty(s.Problems);
        }
        finally
        {
            typist.Stop();
        }
    });

    // ---------------------------------------------------------------- No se puede escribir

    [Fact]
    public void ALockedFile_CanBeRetried() => WithWindow(s =>
    {
        string path = Document(), target = Path.Combine(_dir, "En uso.pdf");
        byte[] before = File.ReadAllBytes(path);
        File.WriteAllBytes(target, before);
        var doc = s.Open(path);
        Note(doc, "Mi nota");
        var other = new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        s.Answers.Enqueue(() =>
        {
            AssertStillPending(doc, _dir, "Mi nota");
            other.Dispose(); // «cierre el otro programa»
            Assert.Equal(before, File.ReadAllBytes(target));
            other = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read); // ahora solo lo lee, pero no deja reemplazarlo
            return SaveChoice.Retry;
        });
        s.Answers.Enqueue(() =>
        {
            other.Dispose();
            Assert.Equal(before, File.ReadAllBytes(target));
            return SaveChoice.Retry;
        });
        Assert.True(s.Save(doc, target));
        Assert.Equal(2, s.Problems.Count);
        Assert.All(s.Problems, p => Assert.True(p.CanRetry));
        Assert.Contains("Otro programa tiene abierto", s.Problems[0].Text, StringComparison.Ordinal);
        AssertHas(s, target, "Mi nota");
        AssertNoLeftovers(_dir);
    });

    [Fact]
    public void ReadOnlyFiles_AndForbiddenFolders_AreRespected() => WithWindow(s =>
    {
        string path = Document();
        byte[] original = File.ReadAllBytes(path);
        var doc = s.Open(path);
        Note(doc, "Mi nota");
        string fixedFile = Path.Combine(_dir, "Solo lectura.pdf");
        File.WriteAllBytes(fixedFile, original);
        File.SetAttributes(fixedFile, FileAttributes.ReadOnly);
        Assert.False(s.Save(doc, fixedFile));
        Assert.Equal(original, File.ReadAllBytes(fixedFile));
        AssertStillPending(doc, _dir, "Mi nota");
        File.SetAttributes(fixedFile, FileAttributes.Normal);

        var folder = Directory.CreateDirectory(Path.Combine(_dir, "Prohibida"));
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories, AccessControlType.Deny);
        var security = folder.GetAccessControl();
        security.AddAccessRule(rule);
        folder.SetAccessControl(security);
        try
        {
            string allowed = Path.Combine(_dir, "Permitida.pdf");
            s.Answers.Enqueue(() => s.Elsewhere(allowed));
            Assert.True(s.Save(doc, Path.Combine(folder.FullName, "Informe.pdf")));
            Assert.Empty(folder.GetFiles());
            AssertHas(s, allowed, "Mi nota");
        }
        finally
        {
            security.RemoveAccessRule(rule);
            folder.SetAccessControl(security);
        }
        Note(doc, "Segunda");
        Assert.False(s.Save(doc, Path.Combine(_dir, "No existe", "Informe.pdf")));
        Assert.Equal(3, s.Problems.Count);
        Assert.All(s.Problems.Take(2), p => Assert.Contains("no permite escribir", p.Text, StringComparison.Ordinal));
        Assert.Contains("ya no existe", s.Problems[2].Text, StringComparison.Ordinal);
        Assert.Null(s.Error);
    });

    [Fact]
    public void OldTemporaries_AreRemoved_AndNothingElse() => WithWindow(s =>
    {
        string path = Document();
        var doc = s.Open(path);
        Note(doc, "Mi nota");
        string Leftover(string name, int days)
        {
            string file = Path.Combine(_dir, name);
            File.WriteAllText(file, "resto");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-days));
            return file;
        }
        string old = Leftover($".Informe.pdf.{Guid.NewGuid():N}.thor-tmp", 2);
        string[] kept =
        [
            Leftover($".Informe.pdf.{Guid.NewGuid():N}.thor-tmp", 0), // puede ser de otra ventana que está guardando
            Leftover($".Otro.pdf.{Guid.NewGuid():N}.thor-tmp", 2),
            Leftover($".Informe.pdf.{Guid.NewGuid():N}.thor-old", 2), // podría ser la única copia
            Leftover(".Informe.pdf.notas.thor-tmp", 2),
        ];
        Assert.True(s.Save(doc, path));
        Assert.False(File.Exists(old));
        Assert.All(kept, file => Assert.True(File.Exists(file), file));
    });

    // ---------------------------------------------------------------- El motor falla o el resultado está dañado

    [Theory]
    [InlineData("escribir")]
    [InlineData("escrito")]
    public void IfTheEngineFallsWhileSaving_NothingIsLost(string moment) => WithWindow(s =>
    {
        string path = Document(), otherPath = Document("Otro.pdf", pages: 2);
        byte[] original = File.ReadAllBytes(path);
        var other = s.Open(otherPath);
        Note(other, "En el otro documento");
        var doc = s.Open(path);
        Note(doc, "Mi nota");
        SafeFile.Reached = (step, _) =>
        {
            if (step != moment) return;
            using var engine = Process.GetProcessById(doc.EngineProcessId!.Value);
            engine.Kill();
            engine.WaitForExit();
        };
        Assert.False(s.Save(doc, path));
        SafeFile.Reached = null;
        Assert.NotNull(s.Error);
        Assert.Equal(original, File.ReadAllBytes(path));
        AssertNoLeftovers(_dir);

        // El otro documento ni se enteró; este se recupera y se guarda.
        Assert.False(other.EngineStopped);
        Assert.Equal(["En el otro documento"], Notes(other));
        WpfThread.PumpUntil(() => doc.EngineStopped);
        Assert.True(s.Save(doc, path));
        AssertHas(s, path, "Mi nota");
        Assert.True(s.Save(other, otherPath));
        AssertHas(s, otherPath, "En el otro documento");
    });

    [Fact]
    public void ADamagedResult_NeverReplacesTheOriginal() => WithWindow(s =>
    {
        string path = Document(), review = Path.Combine(_dir, "Para revisar.pdf"), existing = Path.Combine(_dir, "Existente.pdf");
        byte[] original = File.ReadAllBytes(path);
        File.WriteAllBytes(existing, original);
        var doc = s.Open(path);
        Note(doc, "Mi nota");
        SafeFile.Reached = (step, temp) =>
        {
            if (step != "escrito") return;
            using var file = new FileStream(temp, FileMode.Open, FileAccess.Write); // el final no llegó al disco
            file.Seek(original.Length, SeekOrigin.Begin);
            file.Write(new byte[file.Length - original.Length]);
        };
        Assert.False(s.Save(doc, path));
        Assert.True(s.Problems.Single().Unverified);
        Assert.Contains("comprobación", s.Problems[0].Text, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(path));
        AssertStillPending(doc, _dir, "Mi nota");

        // Sin comprobar, solo donde no haya nada.
        s.Answers.Enqueue(() => s.Elsewhere(existing));
        Assert.False(s.Save(doc, path));
        Assert.Contains("un nombre que no exista", s.Error, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(existing));
        s.Answers.Enqueue(() =>
        {
            SafeFile.Reached = null;
            return s.Elsewhere(review);
        });
        // La copia queda, pero no cuenta como guardar: el original, igual, y los cambios, pendientes.
        Assert.False(s.Save(doc, path));
        Assert.Equal(original, File.ReadAllBytes(path));
        AssertStillPending(doc, _dir, "Mi nota");
        AssertHas(s, review, "Mi nota");
        Assert.True(s.Save(doc, path));
        Assert.False(doc.HasUnsavedChanges);
        AssertHas(s, path, "Mi nota");
    });

    /// <summary>Con contraseña para abrir no se puede mirar por dentro el archivo escrito: lo que lo asegura es su huella.</summary>
    [Fact]
    public void OneBitChangedOnDisk_IsSeen_AlsoWithAPassword() => WithWindow(s =>
    {
        string path = Path.Combine(_dir, "Con contraseña.pdf");
        var plain = s.Open(Document());
        SafeFile.Reached = (step, temp) =>
        {
            if (step != "escrito") return;
            using var file = new FileStream(temp, FileMode.Open, FileAccess.ReadWrite);
            file.Seek(file.Length / 2, SeekOrigin.Begin);
            int value = file.ReadByte();
            file.Seek(-1, SeekOrigin.Current);
            file.WriteByte((byte)(value ^ 1));
        };
        var locked = plain.Client!.ProtectAsync(new ProtectRequest("Clave de prueba", "", true, true, true, true, true, true), CancellationToken.None);
        WpfThread.Wait(locked);
        var write = MainWindow.WriteAtomicAsync(path, locked.Result, plain.Client);
        WpfThread.PumpUntil(() => write.IsCompleted);
        Assert.Equal(WorkerErrorCode.VerificationFailed, Assert.IsType<EngineErrorException>(write.Exception?.InnerException).Code);
        Assert.False(File.Exists(path));
        SafeFile.Reached = null;
        WpfThread.Wait(MainWindow.WriteAtomicAsync(path, locked.Result, plain.Client));
        Assert.Equal(locked.Result, File.ReadAllBytes(path));
    });

    // ---------------------------------------------------------------- Un disco de verdad: lleno, desconectado, con formato de memoria USB

    /// <summary>Disco virtual pequeño, visible en una carpeta de la prueba. Necesita permisos de administrador, como los de GitHub.</summary>
    private sealed class SmallDisk : IDisposable
    {
        private readonly string _file;
        public string Folder { get; }
        private bool _attached;

        private SmallDisk(string dir, string name)
        {
            _file = Path.Combine(dir, name + ".vhdx");
            Folder = Directory.CreateDirectory(Path.Combine(dir, name)).FullName;
        }

        public static SmallDisk? Create(string dir, string name, int megabytes, string format)
        {
            var disk = new SmallDisk(dir, name);
            var (ok, output) = Run($"create vdisk file=\"{disk._file}\" maximum={megabytes} type=expandable", $"select vdisk file=\"{disk._file}\"", "attach vdisk",
                "create partition primary", $"format fs={format} quick label=PRUEBA", $"assign mount=\"{disk.Folder}\"");
            disk._attached = ok;
            if (ok) return disk;
            disk._attached = File.Exists(disk._file);
            disk.Dispose();
            // En un equipo sin permisos no se puede crear; en GitHub sí, y ahí tiene que correr.
            Assert.True(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is null, "No se pudo crear el disco de prueba: " + output);
            return null;
        }

        public void Detach()
        {
            if (!_attached) return;
            _attached = false;
            var (ok, output) = Run($"select vdisk file=\"{_file}\"", "detach vdisk");
            Assert.True(ok, output);
        }

        public void Dispose()
        {
            try { Detach(); }
            catch (Xunit.Sdk.XunitException) { }
            // La carpeta es un punto de montaje: se quita sin seguirlo.
            if (Directory.Exists(Folder)) Directory.Delete(Folder);
            File.Delete(_file);
        }

        private static (bool Ok, string Output) Run(params string[] commands)
        {
            string script = Path.GetTempFileName();
            try
            {
                File.WriteAllLines(script, commands);
                using var process = Process.Start(new ProcessStartInfo("diskpart.exe", $"/s \"{script}\"") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return (process.ExitCode == 0, output);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                return (false, ex.Message);
            }
            finally
            {
                File.Delete(script);
            }
        }
    }

    private static string Fill(string folder, long leave)
    {
        string filler = Path.Combine(folder, "relleno.bin");
        using var file = File.Create(filler);
        file.SetLength(Free(folder) - leave);
        return filler;
    }

    private static long Free(string folder)
    {
        Assert.True(GetDiskFreeSpaceEx(folder + "\\", out ulong free, out _, out _));
        return (long)free;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDiskFreeSpaceEx(string folder, out ulong available, out ulong total, out ulong free);

    [Fact]
    public void AFullDisk_KeepsTheOriginal_AndLetsYouMakeRoom()
    {
        using var disk = SmallDisk.Create(_dir, "Disco lleno", 96, "ntfs");
        if (disk is null) return;
        WithWindow(s =>
        {
            string path = Path.Combine(disk.Folder, "Informe.pdf");
            File.Copy(Document(pages: 8), path);
            byte[] original = File.ReadAllBytes(path);
            Assert.True(original.Length > 4 << 20);
            var doc = s.Open(path);
            Note(doc, "Mi nota");

            // Sin espacio desde el principio.
            string filler = Fill(disk.Folder, 2 << 20);
            s.Answers.Enqueue(() =>
            {
                Assert.Equal(original, File.ReadAllBytes(path));
                AssertStillPending(doc, disk.Folder, "Mi nota");
                File.Delete(filler);
                return SaveChoice.Retry;
            });
            Assert.True(s.Save(doc, path));
            Assert.Contains("No hay espacio", s.Problems.Single().Text, StringComparison.Ordinal);
            // Las cifras son las de ese intento: quedaban unos 2 MB y hacía falta el documento entero más lo agregado, que en cada
            // guardado puede medir distinto (hasta 4 MB, IncrementalLimit).
            double[] megabytes = [.. System.Text.RegularExpressions.Regex.Matches(s.Problems[0].Figures!, @"[\d.,]+(?= MB)").Select(m => double.Parse(m.Value, System.Globalization.CultureInfo.CurrentCulture))];
            Assert.InRange(megabytes[0], 1, 2.1);
            Assert.InRange(megabytes[1] - (original.Length / 1048576.0), 0, 4);
            Assert.Equal(megabytes[1] - megabytes[0], megabytes[2], 0.05);
            AssertNoLeftovers(disk.Folder);

            // Otro programa ocupa lo que quedaba justo antes de escribir; se guarda en otra unidad.
            byte[] saved = File.ReadAllBytes(path);
            Note(doc, "Segunda");
            string elsewhere = Path.Combine(_dir, "En otra unidad.pdf");
            SafeFile.Reached = (step, _) =>
            {
                if (step == "escribir" && !File.Exists(filler)) Fill(disk.Folder, 1 << 20);
            };
            s.Answers.Enqueue(() => s.Elsewhere(elsewhere));
            Assert.True(s.Save(doc, path));
            SafeFile.Reached = null;
            Assert.Contains("No hay espacio", s.Problems[1].Text, StringComparison.Ordinal);
            Assert.Equal(saved, File.ReadAllBytes(path));
            AssertNoLeftovers(disk.Folder);
            AssertHas(s, elsewhere, "Mi nota", "Segunda");
            Assert.False(doc.HasUnsavedChanges);
            Assert.Null(s.Error);
        });
    }

    [Fact]
    public void ADriveUnpluggedWhileSaving_KeepsTheChanges()
    {
        using var disk = SmallDisk.Create(_dir, "Desconectada", 96, "ntfs");
        if (disk is null) return;
        WithWindow(s =>
        {
            var doc = s.Open(Document());
            Note(doc, "Mi nota");
            SafeFile.Reached = (step, _) =>
            {
                if (step == "escrito") disk.Detach();
            };
            string elsewhere = Path.Combine(_dir, "En el disco.pdf");
            s.Answers.Enqueue(() =>
            {
                Assert.True(doc.HasUnsavedChanges);
                Assert.Equal(["Mi nota"], Notes(doc));
                return s.Elsewhere(elsewhere);
            });
            Assert.True(s.Save(doc, Path.Combine(disk.Folder, "Informe.pdf")), s.Error);
            Assert.Contains("desconectada", s.Problems.Single().Text, StringComparison.Ordinal);
            AssertHas(s, elsewhere, "Mi nota");
        });
    }

    /// <summary>FAT32, como una memoria USB: la identidad del archivo y su fecha funcionan de otra manera.</summary>
    [Fact]
    public void AUsbDrive_SavesRepeatedly_AndSeesOutsideChanges()
    {
        using var disk = SmallDisk.Create(_dir, "Memoria USB", 128, "fat32");
        if (disk is null) return;
        WithWindow(s =>
        {
            string path = Path.Combine(disk.Folder, "Informe.pdf");
            File.Copy(Document(), path);
            var doc = s.Open(path);
            Note(doc, "Uno");
            Assert.True(s.Save(doc, path));
            Note(doc, "Dos");
            Assert.True(s.Save(doc, path));
            Assert.Empty(s.Problems);
            AssertHas(s, path, "Uno", "Dos");

            byte[] theirs = File.ReadAllBytes(Document("Otro.pdf", pages: 2));
            Note(doc, "Tres");
            ReplaceOutside(path, theirs);
            Assert.False(s.Save(doc, path));
            Assert.Contains("Otro programa cambió", s.Problems.Single().Text, StringComparison.Ordinal);
            Assert.Equal(theirs, File.ReadAllBytes(path));

            // Aquí Windows no quita el nombre de un archivo borrado mientras alguien lo lee: el motor aún tiene el original. Al cerrar, sí.
            foreach (var open in Documents(s.Window).ToList()) WpfThread.Wait(open.DisposeAsync().AsTask());
            WpfThread.PumpUntil(() => !Directory.GetFiles(disk.Folder).Any(f => f.Contains(".thor-", StringComparison.Ordinal)), "Quedaron archivos temporales.");
        });
    }
}
