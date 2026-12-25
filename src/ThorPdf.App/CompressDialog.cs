using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ThorPdf.Core;
using ThorPdf.Core.Imaging;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App;

/// <summary>Niveles de compresión: resolución máxima de las imágenes y calidad JPEG.</summary>
public static class CompressLevels
{
    public static (string Label, string Detail, CompressRequest Request)[] All =>
    [
        (L.T("Alta calidad"), L.T("Imágenes hasta 200 ppp, JPEG calidad 85. Para imprimir."), new CompressRequest(200, 85)),
        (L.T("Equilibrada (recomendada)"), L.T("Imágenes hasta 150 ppp, JPEG calidad 75. Para leer en pantalla y compartir."), new CompressRequest(150, 75)),
        (L.T("Máxima reducción"), L.T("Imágenes hasta 100 ppp, JPEG calidad 60. También vuelve a comprimir las fotos que ya venían comprimidas. Para enviar por correo."), new CompressRequest(100, 60, Again: true)),
    ];

    public static CompressRequest Balanced => All[1].Request;
}

/// <summary>Lo que se pidió: unos valores fijos o un tamaño máximo.</summary>
/// <param name="MaxBytes">Tamaño que no se debe pasar; 0 si no se pidió.</param>
/// <param name="Lowest">Hasta qué paso de <see cref="CompressPlan.Steps"/> se puede bajar para llegar a ese tamaño.</param>
public sealed record CompressChoice(CompressRequest Request, long MaxBytes = 0, int Lowest = 0)
{
    /// <summary>Lo que se le pide al motor. Con un tamaño máximo, los valores son los más bajos permitidos: el motor usa los mejores con que cabe.</summary>
    public CompressRequest Wanted => MaxBytes == 0 ? Request : CompressPlan.Steps[Lowest] with { MaxBytes = MaxBytes };
}

/// <summary>Cuánto comprimir: tres niveles, valores a mano o un tamaño máximo. Mientras se elige, dice más o menos cuánto pesaría.</summary>
public sealed class CompressDialog : Window
{
    private readonly RadioButton[] _levels;
    private readonly RadioButton _custom = new() { GroupName = "level", Margin = new Thickness(0, 12, 0, 0) };
    private readonly RadioButton _target = new() { GroupName = "level", Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBox _dpi = PageDialogParts.Number("150", 4, 4), _quality = PageDialogParts.Number("75", 3, 3), _megabytes = PageDialogParts.Number("5", 7, 7);
    private readonly ComboBox _lowest = new() { Width = 260 };
    private readonly TextBlock _estimated = PageDialogParts.Note("");
    private readonly TextBlock _error = PageDialogParts.Error();
    private readonly Button _ok = new() { Content = L.T("Comprimir"), IsDefault = true };
    private readonly long _fileSize;
    private readonly Func<CompressRequest, Task<CompressEstimate>>? _estimate;
    private readonly System.Windows.Threading.DispatcherTimer _wait = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private bool _estimating;

    /// <summary>Pasos hasta los que se puede bajar al buscar un tamaño, con su nombre.</summary>
    private static readonly int[] LowestSteps = [1, 3, 5];

    internal string Estimated => _estimated.Text;
    internal string Problem => _error.Text;

    internal CompressDialog(string title, long fileSize = 0, Func<CompressRequest, Task<CompressEstimate>>? estimate = null)
    {
        _fileSize = fileSize;
        _estimate = estimate;
        PageDialogParts.Prepare(this, L.T("Comprimir PDF"));

        _levels = [.. CompressLevels.All.Select(l => Option(new RadioButton { GroupName = "level", Margin = new Thickness(0, 8, 0, 0) }, l.Label, l.Detail))];
        Option(_custom, L.T("Personalizada"), L.T("Usted elige la resolución y la calidad. También vuelve a comprimir las fotos que ya venían comprimidas."));
        Option(_target, L.T("Que pese menos de…"), L.T("Baja la calidad solo lo necesario, midiendo cada intento. Nunca convierte páginas en fotos."));
        _levels[1].IsChecked = true;
        foreach (string name in new[] { L.T("Equilibrada (150 ppp)"), L.T("Máxima reducción (100 ppp)"), L.T("La más baja (72 ppp): se nota") }) _lowest.Items.Add(name);
        _lowest.SelectedIndex = 1;

        var customRows = Rows(PageDialogParts.Row(L.T("Resolución:"), _dpi, L.F($"ppp, de {Limits.MinCompressDpi} a {Limits.MaxCompressDpi}")),
            PageDialogParts.Row(L.T("Calidad JPEG:"), _quality, L.F($"de {Limits.MinCompressQuality} a {Limits.MaxCompressQuality}")));
        var targetRows = Rows(PageDialogParts.Row(L.T("Tamaño máximo:"), _megabytes, "MB"), PageDialogParts.Row(L.T("Sin bajar de:"), _lowest));

        _ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true };

        var panel = new StackPanel { Margin = new Thickness(20), MaxWidth = 500 };
        panel.Children.Add(new TextBlock { Text = fileSize > 0 ? $"«{title}» · {MainWindow.FormatSize(fileSize)}" : $"«{title}»", FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        foreach (var o in _levels) panel.Children.Add(o);
        panel.Children.Add(_custom);
        panel.Children.Add(customRows);
        panel.Children.Add(_target);
        panel.Children.Add(targetRows);
        AutomationProperties.SetLiveSetting(_estimated, AutomationLiveSetting.Polite);
        panel.Children.Add(_estimated);
        panel.Children.Add(_error);
        panel.Children.Add(PageDialogParts.Note(
            L.T("Solo cambian las fotos; el texto y los dibujos quedan igual. Antes de guardar podrá comparar cómo se ve. El original no se modifica.")));
        panel.Children.Add(PageDialogParts.Buttons(_ok, cancel));
        Content = panel;

        foreach (var option in _levels.Append(_custom).Append(_target)) option.Checked += (_, _) => Update();
        foreach (var box in new[] { _dpi, _quality, _megabytes })
        {
            box.TextChanged += (_, _) => Update();
            box.GotKeyboardFocus += (_, _) => (box == _megabytes ? _target : _custom).IsChecked = true;
        }
        _lowest.GotKeyboardFocus += (_, _) => _target.IsChecked = true;
        _wait.Tick += (_, _) => { _wait.Stop(); _ = EstimateAsync(); };
        Closed += (_, _) => _wait.Stop();
        Update();

        static StackPanel Rows(params FrameworkElement[] rows)
        {
            var group = new StackPanel { Margin = new Thickness(24, 0, 0, 0) };
            foreach (var row in rows) group.Children.Add(row);
            return group;
        }
    }

    private static RadioButton Option(RadioButton option, string label, string detail)
    {
        option.Content = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = label, FontWeight = FontWeights.SemiBold },
                new TextBlock { Text = detail, Opacity = 0.75, TextWrapping = TextWrapping.Wrap },
            },
        };
        AutomationProperties.SetName(option, label + ". " + detail);
        return option;
    }

    /// <summary>Lo elegido, o null con el motivo por el que no sirve.</summary>
    internal CompressChoice? Read(out string error)
    {
        error = "";
        if (_target.IsChecked == true)
        {
            if (!PageDialogParts.TryNumber(_megabytes.Text, out double mb) || mb is < 0.1 or > 2000)
            {
                error = L.T("Escriba un tamaño entre 0,1 y 2000 MB.");
                return null;
            }
            long max = (long)(mb * 1024 * 1024);
            if (_fileSize > 0 && max >= _fileSize)
            {
                error = L.F($"El documento ya pesa menos que eso: {MainWindow.FormatSize(_fileSize)}.");
                return null;
            }
            return new CompressChoice(CompressPlan.Steps[0], max, LowestSteps[Math.Max(0, _lowest.SelectedIndex)]);
        }
        if (_custom.IsChecked == true)
        {
            if (!int.TryParse(_dpi.Text.Trim(), out int dpi) || dpi is < Limits.MinCompressDpi or > Limits.MaxCompressDpi)
            {
                error = L.F($"La resolución va de {Limits.MinCompressDpi} a {Limits.MaxCompressDpi} ppp.");
                return null;
            }
            if (!int.TryParse(_quality.Text.Trim(), out int quality) || quality is < Limits.MinCompressQuality or > Limits.MaxCompressQuality)
            {
                error = L.F($"La calidad va de {Limits.MinCompressQuality} a {Limits.MaxCompressQuality}.");
                return null;
            }
            return new CompressChoice(new CompressRequest(dpi, quality, Again: true));
        }
        return new CompressChoice(CompressLevels.All[Math.Max(0, Array.FindIndex(_levels, o => o.IsChecked == true))].Request);
    }

    private void Update()
    {
        var choice = Read(out string error);
        _error.Text = error;
        _ok.IsEnabled = choice is not null;
        _estimated.Text = "";
        _wait.Stop();
        if (choice is not { MaxBytes: 0 } || _estimate is null) return; // con un tamaño máximo no hay qué estimar
        _estimated.Text = L.T("Calculando cuánto pesaría…");
        _wait.Start(); // se espera a que termine de escribir
    }

    /// <summary>De a una estimación por vez. Si mientras tanto cambió lo elegido, se descarta y se pide la nueva.</summary>
    private async Task EstimateAsync()
    {
        if (_estimating || _estimate is null) return;
        _estimating = true;
        try
        {
            while (Read(out _) is { MaxBytes: 0 } choice)
            {
                var estimate = await _estimate(choice.Request);
                if (Read(out _) != choice) continue;
                _estimated.Text = estimate.Images == 0
                    ? L.T("Estimación: casi no se reduciría. No hay fotos que convenga comprimir así.")
                    : L.F($"Estimación: alrededor de {MainWindow.FormatSize(_fileSize - estimate.Saved)} en vez de {MainWindow.FormatSize(_fileSize)}. El tamaño real se mide al comprimir.");
                return;
            }
        }
        catch (Exception ex) when (ex is Engine.EngineErrorException or Engine.EngineFaultedException or TimeoutException or ObjectDisposedException or OperationCanceledException)
        {
            _estimated.Text = ""; // solo era una ayuda
        }
        finally
        {
            _estimating = false;
        }
    }

    /// <summary>Deja puesto lo que se había elegido antes.</summary>
    internal void Restore(CompressChoice choice)
    {
        if (choice.MaxBytes > 0)
        {
            _megabytes.Text = (choice.MaxBytes / 1024.0 / 1024).ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);
            _lowest.SelectedIndex = Math.Max(0, Array.IndexOf(LowestSteps, choice.Lowest));
            _target.IsChecked = true;
        }
        else if (Array.FindIndex(CompressLevels.All, l => l.Request == choice.Request) is >= 0 and var level)
        {
            _levels[level].IsChecked = true;
        }
        else
        {
            (_dpi.Text, _quality.Text) = (choice.Request.MaxDpi.ToString(System.Globalization.CultureInfo.CurrentCulture), choice.Request.Quality.ToString(System.Globalization.CultureInfo.CurrentCulture));
            _custom.IsChecked = true;
        }
    }

    /// <param name="last">Lo que se eligió la vez anterior, si se vuelve para ajustarlo.</param>
    internal static CompressChoice? Ask(Window owner, string title, long fileSize, Func<CompressRequest, Task<CompressEstimate>> estimate, CompressChoice? last = null)
    {
        var dialog = new CompressDialog(title, fileSize, estimate) { Owner = owner };
        if (last is not null) dialog.Restore(last);
        return dialog.ShowDialog() == true ? dialog.Read(out _) : null;
    }
}
