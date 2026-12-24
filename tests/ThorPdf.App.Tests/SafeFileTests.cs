using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using ThorPdf.App;
using Xunit;
using Xunit.Abstractions;

namespace ThorPdf.App.Tests;

/// <summary>
/// El reemplazo del archivo, solo: otro programa que lo cambia entre la última comprobación y el momento en que por fin se puede
/// reemplazar. Sin ventana ni motor.
/// </summary>
[Collection("Preferencias")]
public sealed class SafeFileTests : IDisposable
{
    private static readonly byte[] Original = Bytes(1), Mine = Bytes(2), Theirs = Bytes(3);

    private readonly ITestOutputHelper _output;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"thor-reemplazo-{Guid.NewGuid():N}");
    private readonly string _target;

    public SafeFileTests(ITestOutputHelper output)
    {
        _output = output;
        Directory.CreateDirectory(_dir);
        _target = Path.Combine(_dir, "Informe.pdf");
        File.WriteAllBytes(_target, Original);
    }

    public void Dispose()
    {
        SafeFile.Reached = null;
        Directory.Delete(_dir, recursive: true);
    }

    private static byte[] Bytes(int seed)
    {
        byte[] data = new byte[50_000];
        new Random(seed).NextBytes(data);
        return data;
    }

    private Task<FileStamp> Save(bool known)
    {
        FileStamp before;
        using (var file = SafeFile.OpenExisting(_target)) before = file is null ? default : FileStamp.Of(file);
        return SafeFile.WriteAsync(_target, async file => await file.WriteAsync(Mine), null,
            known ? now => Task.FromResult<bool?>(FileStamp.Of(now) == before) : null);
    }

    /// <summary>Pone otro archivo en ese lugar, con el tamaño y la fecha del que había.</summary>
    private void ReplaceOutside(string path)
    {
        var date = File.GetLastWriteTimeUtc(path);
        string aside = Path.Combine(_dir, "otro.pdf");
        File.WriteAllBytes(aside, Theirs);
        File.SetLastWriteTimeUtc(aside, date);
        File.Delete(path);
        File.Move(aside, path);
    }

    private void AssertTheirsIsIntact()
    {
        Assert.Equal(Theirs, File.ReadAllBytes(_target));
        Assert.Equal([_target], Directory.GetFiles(_dir));
    }

    /// <summary>
    /// El archivo está ocupado y THOR insiste. Entretanto el otro programa termina, lo suelta y deja su propia versión.
    /// </summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 3)]
    [InlineData(false, 1)]
    [InlineData(false, 3)]
    public async Task ReplacedWhileRetrying_IsNotOverwritten(bool known, int attempt)
    {
        var busy = new FileStream(_target, FileMode.Open, FileAccess.Read, FileShare.Read); // no deja reemplazarlo
        int retries = 0;
        SafeFile.Reached = (step, _) =>
        {
            if (step != "reintentar" || ++retries != attempt) return;
            busy.Dispose();
            ReplaceOutside(_target);
        };
        await Assert.ThrowsAsync<ChangedOutsideException>(() => Save(known));
        Assert.Equal(attempt, retries);
        AssertTheirsIsIntact();
    }

    [Fact]
    public async Task ReleasedWithoutChanges_IsReplaced()
    {
        var busy = new FileStream(_target, FileMode.Open, FileAccess.Read, FileShare.Read);
        int retries = 0;
        SafeFile.Reached = (step, _) =>
        {
            if (step == "reintentar" && ++retries == 2) busy.Dispose();
        };
        await Save(known: true);
        Assert.Equal(Mine, File.ReadAllBytes(_target));
        Assert.Equal([_target], Directory.GetFiles(_dir));
    }

    /// <summary>Al empezar no había nada, o había otra cosa: lo que aparezca mientras se escribe es de otro programa.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatAppearsWhileWriting_IsNotOverwritten(bool existed)
    {
        if (!existed) File.Delete(_target);
        SafeFile.Reached = (step, _) =>
        {
            if (step != "escrito") return;
            if (existed) ReplaceOutside(_target);
            else File.WriteAllBytes(_target, Theirs);
        };
        await Assert.ThrowsAsync<ChangedOutsideException>(() => Save(known: false));
        AssertTheirsIsIntact();
    }

    /// <summary>
    /// Cuando hay que apartar el anterior para poner el nuevo, lo apartado tiene que ser lo que se comprobó: si no, vuelve a su lugar.
    /// </summary>
    [Fact]
    public async Task SettingAsideAnotherFile_PutsItBack()
    {
        bool aside = false;
        SafeFile.Reached = (step, old) =>
        {
            if (step != "apartado") return;
            aside = true;
            File.Move(old, Path.Combine(_dir, "comprobado.pdf"));
            File.WriteAllBytes(old, Theirs);
        };
        // Asignado a la memoria de un programa: Windows deja cambiarle el nombre, pero no reemplazarlo.
        using (var file = new FileStream(_target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        using (var map = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: true))
        using (map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
        {
            await Assert.ThrowsAsync<ChangedOutsideException>(() => Save(known: true));
        }
        Assert.True(aside);
        Assert.Equal(Theirs, File.ReadAllBytes(_target));
        Assert.DoesNotContain(Directory.GetFiles(_dir), f => f.Contains(".thor-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AReadOnlyFile_IsRefusedAtOnce()
    {
        File.SetAttributes(_target, FileAttributes.ReadOnly);
        bool retried = false;
        SafeFile.Reached = (step, _) => retried |= step == "reintentar";
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Save(known: true));
        File.SetAttributes(_target, FileAttributes.Normal);
        Assert.False(retried);
        Assert.Equal(Original, File.ReadAllBytes(_target));
    }

    /// <summary>
    /// Por qué THOR mantiene abierto el archivo: mientras lo esté, nadie escribe en él. Si no, un cambio en el mismo archivo que
    /// conserve el tamaño y reponga la fecha no se distingue sin leerlo entero.
    /// </summary>
    [Fact]
    public void AnInPlaceChangeWithTheSameSizeAndDate_IsOnlyPossibleIfNobodyHasItOpen()
    {
        var date = File.GetLastWriteTimeUtc(_target);
        FileStamp before;
        using (var held = SafeFile.OpenExisting(_target)!)
        {
            before = FileStamp.Of(held);
            Assert.ThrowsAny<IOException>(() => File.WriteAllBytes(_target, Theirs));
            Assert.ThrowsAny<IOException>(() => new FileStream(_target, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete).Dispose());
        }
        using (var file = new FileStream(_target, FileMode.Open, FileAccess.Write)) file.Write(Theirs);
        File.SetLastWriteTimeUtc(_target, date);
        using var now = SafeFile.OpenExisting(_target)!;
        Assert.Equal(before, FileStamp.Of(now));
    }

    /// <summary>Volver a mirar el destino en cada intento no depende del tamaño del archivo.</summary>
    [Fact]
    public void LookingAgain_DoesNotReadTheFile()
    {
        using (var file = new FileStream(_target, FileMode.Open, FileAccess.Write)) file.SetLength(400L << 20);
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < 200; i++)
        {
            using var file = SafeFile.OpenExisting(_target)!;
            _ = FileStamp.Of(file);
        }
        _output.WriteLine($"Mirar un archivo de 400 MB: {clock.Elapsed.TotalMilliseconds / 200:0.000} ms por vez");
        Assert.True(clock.ElapsedMilliseconds < 4_000, $"{clock.ElapsedMilliseconds} ms");
    }

    /// <summary>Las cifras se redondean sin quedar cortas, y la resta cuadra con lo que se lee.</summary>
    [Theory]
    [InlineData(325_600_000L, 125_900_000L, 120.0, 310.6, 190.6)]
    [InlineData(1L, 0L, 0.0, 0.1, 0.1)]
    [InlineData(1048577L, 1048576L, 1.0, 1.1, 0.1)]
    public void TheMissingSpace_AddsUp(long needed, long available, double free, double total, double missing) =>
        Assert.Equal($"Disponible: {free:N1} MB  ·  Necesario: {total:N1} MB  ·  Falta liberar: {missing:N1} MB", SaveProblem.Space(needed, available));

    /// <summary>El disco dice que no cabe, pero hay espacio de sobra: otra causa, o alguien lo liberó. No se inventan cifras.</summary>
    [Fact]
    public async Task WithoutReliableFigures_NoneAreShown()
    {
        var full = new IOException("", unchecked((int)0x80070070));
        var error = await Assert.ThrowsAsync<IOException>(() => SafeFile.WriteAsync(_target, async file =>
        {
            await file.WriteAsync(Mine);
            throw full;
        }));
        Assert.Same(full, error);
        Assert.Null(SaveProblem.From(error)!.Figures);
        Assert.Equal(Original, File.ReadAllBytes(_target));

        full.Data[ThorPdf.Core.Ipc.FrameIO.NeededBytes] = long.MaxValue;
        var known = await Assert.ThrowsAsync<DiskFullException>(() => SafeFile.WriteAsync(_target, _ => throw full));
        Assert.True(known.Available > 0);
        Assert.NotNull(SaveProblem.From(known)!.Figures);
    }
}
