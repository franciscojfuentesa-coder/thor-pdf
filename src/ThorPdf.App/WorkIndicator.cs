using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using ThorPdf.Core;

namespace ThorPdf.App;

/// <summary>Cómo un trabajo cuenta por dónde va. Se puede usar desde cualquier hilo.</summary>
internal sealed class WorkReport(WorkIndicator view, int run)
{
    /// <summary>Se está trabajando, pero no hay cómo saber cuánto falta: no se inventa un porcentaje.</summary>
    public void Say(string text) => view.Post(run, () => view.Show(text, 0, 0, last: false, waiting: false));

    /// <param name="done">Cuántas ya están terminadas.</param>
    /// <param name="last">Si es la última etapa: solo entonces lo que falta de ella es lo que falta en total.</param>
    public void Say(string text, int done, int total, bool last = true) => view.Post(run, () => view.Show(text, done, total, last, waiting: false));

    /// <summary>Lo último: ya no se puede dejar a medias, así que tampoco cancelar.</summary>
    public void Finish(string text) => view.Post(run, () => view.ShowLast(text));

    /// <summary>El trabajo está detenido hasta que la persona responda algo en otra ventana.</summary>
    /// <param name="open">El texto del botón que lleva a esa ventana, por si quedó detrás; null si no hay cómo.</param>
    public void NeedsAnswer(string text, string? open = null, Action? show = null) => view.Post(run, () =>
    {
        view.Show(text, 0, 0, last: false, waiting: true);
        view.Offer(open, show);
    });
}

/// <summary>
/// El avance de un trabajo largo, igual en todo el programa: qué se hace, cuánto va de verdad, cuánto lleva, cuánto falta (solo si se sabe) y cómo cancelarlo. En la
/// ventana principal va en la barra de estado, abajo a la izquierda, y se puede seguir leyendo mientras tanto.
/// </summary>
public sealed class WorkIndicator : ContentControl
{
    private readonly bool _inline, _withCancel;
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _percent = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _text = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _times = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _cancel = new() { Content = L.T("Cancelar"), FontSize = 12, Padding = new Thickness(10, 0, 10, 0), Height = 22, MinHeight = 0, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _open = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Padding = new Thickness(10, 0, 10, 0), Height = 22, MinHeight = 0, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private Action? _opens;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Stopwatch _elapsed = new();
    private CancellationTokenSource? _stop;
    private WorkPace _pace = new();
    private double _paceStart;
    private string _title = "", _said = "";
    private (int Done, int Total, bool Last) _count;
    private int _run;
    private bool _late;

    public WorkIndicator() : this(inline: true)
    {
    }

    /// <param name="inline">En una sola línea (barra de estado), o en varias dentro de otra ventana, que puede tener su propio botón para cancelar.</param>
    internal WorkIndicator(bool inline, bool withCancel = false)
    {
        (_inline, _withCancel) = (inline, inline || withCancel);
        Focusable = false;
        Visibility = Visibility.Collapsed;
        VerticalContentAlignment = VerticalAlignment.Center;
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
        _text.SetResourceReference(TextBlock.ForegroundProperty, "Thor.Text");
        _times.SetResourceReference(TextBlock.ForegroundProperty, "Thor.SubText");
        _percent.SetResourceReference(TextBlock.ForegroundProperty, "Thor.Text");
        _clock.Tick += (_, _) => UpdateTimes();
        _cancel.Click += (_, _) => Cancel();
        _open.Click += (_, _) => _opens?.Invoke();
        if (inline)
        {
            (_bar.Width, _bar.Height, _bar.Margin) = (130, 6, new Thickness(0, 0, 8, 0));
            (_percent.MinWidth, _percent.Margin) = (36, new Thickness(0, 0, 8, 0));
            _text.TextTrimming = TextTrimming.CharacterEllipsis;
            _times.Margin = new Thickness(10, 0, 0, 0);
            var row = new DockPanel { LastChildFill = true };
            foreach (var part in new FrameworkElement[] { _bar, _percent, _open, _cancel }) DockPanel.SetDock(part, Dock.Left);
            DockPanel.SetDock(_times, Dock.Right);
            foreach (var part in new UIElement[] { _bar, _percent, _open, _cancel, _times, _text }) row.Children.Add(part);
            Content = row;
        }
        else
        {
            _bar.Height = 8;
            (_text.TextWrapping, _text.Margin) = (TextWrapping.Wrap, new Thickness(0, 0, 0, 8));
            _times.Margin = new Thickness(0, 6, 0, 0);
            _percent.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(_percent, Dock.Right);
            _cancel.Margin = new Thickness(0, 8, 0, 0);
            _open.Margin = new Thickness(0, 8, 8, 0);
            Content = new StackPanel { Children = { _text, new DockPanel { Children = { _percent, _bar } }, _times, new WrapPanel { Children = { _open, _cancel } } } };
        }
    }

    internal bool IsRunning { get; private set; }
    internal bool IsWaiting { get; private set; }
    internal string Text => _text.Text;
    internal string Times => _times.Text;
    internal double? Fraction => _count.Total > 0 ? (double)_count.Done / _count.Total : null;
    internal ProgressBar Bar => _bar;
    internal Button CancelButton => _cancel;
    internal Button OpenButton => _open;

    /// <summary>Hace el trabajo mostrando su avance. Los errores, y la cancelación, llegan a quien lo pidió.</summary>
    /// <param name="canCancel">Falso si a medias no se puede dejar.</param>
    /// <param name="inMemory">Lo hecho todavía no está en ningún archivo: cancelar vale hasta el último momento, aunque ya haya terminado.</param>
    /// <param name="after">Cuánto esperar antes de mostrarse: algo que casi siempre es instantáneo no debe parpadear.</param>
    internal async Task<T> RunAsync<T>(string title, string first, Func<WorkReport, CancellationToken, Task<T>> work, bool canCancel = true, TimeSpan after = default, bool inMemory = false)
    {
        if (IsRunning) throw new InvalidOperationException("Ya hay un trabajo en curso.");
        IsRunning = true;
        int run = ++_run;
        using var stop = _stop = new CancellationTokenSource();
        _title = title;
        _late = !canCancel;
        AutomationProperties.SetName(_bar, title);
        _cancel.IsEnabled = true;
        _cancel.Visibility = canCancel && _withCancel ? Visibility.Visible : Visibility.Collapsed;
        _elapsed.Restart();
        (_count, _said) = ((0, 0, false), "");
        Show(first, 0, 0, last: false, waiting: false);
        _clock.Start();
        if (after == default) Visibility = Visibility.Visible;
        else _ = AppearAsync(run, after);
        try
        {
            var done = await work(new WorkReport(this, run), stop.Token);
            if (inMemory) stop.Token.ThrowIfCancellationRequested();
            return done;
        }
        finally
        {
            _run++; // un aviso atrasado ya no cuenta
            _stop = null;
            _clock.Stop();
            _elapsed.Stop();
            _bar.IsIndeterminate = false; // escondida, la animación seguiría gastando
            Visibility = Visibility.Collapsed;
            Offer(null, null);
            IsRunning = IsWaiting = false;
        }
    }

    private async Task AppearAsync(int run, TimeSpan after)
    {
        await Task.Delay(after);
        if (_run == run) Visibility = Visibility.Visible;
    }

    internal void Cancel()
    {
        if (_late || _stop is not { IsCancellationRequested: false } stop) return;
        _cancel.IsEnabled = false;
        Show(L.T("Cancelando…"), 0, 0, last: false, waiting: false);
        stop.Cancel();
    }

    internal void ShowLast(string text)
    {
        _cancel.Visibility = Visibility.Collapsed;
        _late = true;
        Show(text, 0, 0, last: false, waiting: false);
    }

    internal void Post(int run, Action show)
    {
        if (Dispatcher.CheckAccess()) Now();
        else Dispatcher.BeginInvoke(DispatcherPriority.Background, Now);

        void Now()
        {
            if (_run == run && _stop is { IsCancellationRequested: false }) show();
        }
    }

    /// <summary>El botón que lleva a la ventana que espera a la persona. Mientras está, la barra sobra: no hay avance que mostrar.</summary>
    internal void Offer(string? text, Action? open)
    {
        _opens = open;
        _open.Content = _open.ToolTip = text;
        _open.Visibility = open is null ? Visibility.Collapsed : Visibility.Visible;
        if (_inline) _bar.Visibility = open is null ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void Show(string text, int done, int total, bool last, bool waiting)
    {
        if (_opens is not null) Offer(null, null);
        if (total != _count.Total || last != _count.Last || done < _count.Done) (_pace, _paceStart) = (new WorkPace(), _elapsed.Elapsed.TotalSeconds);
        _count = (Math.Clamp(done, 0, Math.Max(0, total)), total, last);
        if (total > 0) _pace.Add(_elapsed.Elapsed.TotalSeconds - _paceStart, done);
        IsWaiting = waiting;
        _bar.IsIndeterminate = total <= 0 && !waiting;
        _bar.Value = Fraction ?? 0;
        _percent.Text = Fraction is { } f ? ((int)Math.Floor(f * 100)).ToString(CultureInfo.CurrentCulture) + " %" : "";
        if (_said != text)
        {
            _said = text;
            _text.Text = _inline && !text.StartsWith(_title, StringComparison.Ordinal) ? $"{_title}: {text}" : text;
            _text.ToolTip = _inline ? _text.Text : null;
            _text.FontWeight = waiting ? FontWeights.SemiBold : FontWeights.Normal;
            _text.SetResourceReference(TextBlock.ForegroundProperty, waiting ? "Thor.Danger" : "Thor.Text");
        }
        UpdateTimes();
    }

    private void UpdateTimes()
    {
        var elapsed = _elapsed.Elapsed;
        string text = elapsed.TotalSeconds < 1 ? "" : elapsed.TotalHours >= 1 ? elapsed.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : elapsed.ToString(@"m\:ss", CultureInfo.InvariantCulture);
        if (_count is { Last: true, Total: > 0 } && _pace.Remaining(elapsed.TotalSeconds - _paceStart, _count.Total) is { } left)
        {
            text += " · " + (left < 50 ? L.T("queda menos de un minuto") : left < 90 ? L.T("queda alrededor de 1 minuto") : L.F($"quedan unos {Math.Round(left / 60):0} minutos"));
        }
        if (_times.Text != text) _times.Text = text;
    }
}
