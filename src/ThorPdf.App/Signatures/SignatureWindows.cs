using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ThorPdf.App.Signatures;

/// <summary>Dibuja los trazos de una firma (0–1) dentro de un recuadro de tamaño fijo.</summary>
internal static class SignaturePreview
{
    public static FrameworkElement Create(SavedSignature signature, double width, double height, Brush brush)
    {
        double w = width, h = width / signature.Aspect;
        if (h > height)
        {
            h = height;
            w = height * signature.Aspect;
        }
        var canvas = new Canvas { Width = w, Height = h };
        foreach (var stroke in signature.Strokes)
        {
            var line = new Polyline
            {
                Stroke = brush,
                StrokeThickness = Math.Max(1.2, w / 110),
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Points = new PointCollection(stroke.Select(p => new Point(p.X * w, p.Y * h))),
            };
            if (stroke.Count == 1) line.Points.Add(new Point(stroke[0].X * w + 0.5, stroke[0].Y * h));
            canvas.Children.Add(line);
        }
        return new Border { Width = width, Height = height, Child = canvas, HorizontalAlignment = HorizontalAlignment.Center };
    }
}

/// <summary>Panel para dibujar una firma nueva con el ratón, un lápiz o el dedo.</summary>
public sealed class SignaturePadWindow : Window
{
    // Lienzo propio con eventos del ratón (el lápiz y el dedo llegan también como ratón). Se evita InkCanvas porque su
    // entrada de lápiz puede desplazarse respecto del puntero con ciertas escalas de pantalla (p. ej. en Windows Sandbox).
    private readonly Canvas _ink = new() { Width = 560, Height = 220, Background = Brushes.White, ClipToBounds = true, Cursor = System.Windows.Input.Cursors.Pen };
    private readonly List<List<Point>> _strokes = [];
    private Polyline? _current;
    private static readonly Brush InkBrush = new SolidColorBrush(Color.FromRgb(0x1F, 0x3A, 0x93));
    private readonly TextBox _name = new() { Width = 260, Text = L.T("Mi firma") };

    public SavedSignature? Result { get; private set; }

    public SignaturePadWindow()
    {
        Title = L.T("Nueva firma");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        System.Windows.Automation.AutomationProperties.SetName(_ink, L.T("Área para dibujar la firma"));
        System.Windows.Automation.AutomationProperties.SetName(_name, L.T("Nombre de la firma"));

        var clear = new Button { Content = L.T("Borrar y empezar de nuevo"), Padding = new Thickness(10, 3, 10, 3) };
        clear.Click += (_, _) =>
        {
            _ink.Children.Clear();
            _strokes.Clear();
        };
        _ink.MouseLeftButtonDown += (_, e) =>
        {
            var p = e.GetPosition(_ink);
            _strokes.Add([p]);
            _current = new Polyline
            {
                Stroke = InkBrush, StrokeThickness = 2.5,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Points = [p, new Point(p.X + 0.1, p.Y)],
            };
            _ink.Children.Add(_current);
            _ink.CaptureMouse();
            e.Handled = true;
        };
        _ink.MouseMove += (_, e) =>
        {
            if (_current is null || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
            var p = e.GetPosition(_ink);
            p = new Point(Math.Clamp(p.X, 0, _ink.Width), Math.Clamp(p.Y, 0, _ink.Height));
            var stroke = _strokes[^1];
            if ((p - stroke[^1]).Length < 0.75) return;
            if (stroke.Count == 1) _current.Points.Clear();
            if (_current.Points.Count == 0) _current.Points.Add(stroke[0]);
            stroke.Add(p);
            _current.Points.Add(p);
        };
        _ink.MouseLeftButtonUp += (_, _) =>
        {
            _current = null;
            _ink.ReleaseMouseCapture();
        };
        var save = new Button { Content = L.T("Guardar firma"), IsDefault = true, MinWidth = 110, Margin = new Thickness(0, 0, 8, 0) };
        save.Click += (_, _) => Accept();
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true, MinWidth = 88 };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = L.T("Firme dentro del recuadro con el ratón, un lápiz o el dedo:"), Margin = new Thickness(0, 0, 0, 8) },
                new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Child = _ink },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(0, 10, 0, 0),
                    Children = { new TextBlock { Text = L.T("Nombre:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, _name, new Border { Width = 16 }, clear },
                },
                new TextBlock
                {
                    Text = L.T("La firma se guarda solo en este equipo, cifrada para su usuario de Windows. Es una imagen de su firma, no una firma digital con certificado."),
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 560, Opacity = 0.7, Margin = new Thickness(0, 10, 0, 0),
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 14, 0, 0),
                    Children = { save, cancel },
                },
            },
        };
    }

    private void Accept()
    {
        var strokes = _strokes.Where(s => s.Count > 0).ToList();
        if (strokes.Count == 0)
        {
            MessageBox.Show(this, L.T("Primero dibuje su firma en el recuadro."), L.T("Nueva firma"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var all = strokes.SelectMany(s => s).ToList();
        double minX = all.Min(p => p.X), maxX = all.Max(p => p.X), minY = all.Min(p => p.Y), maxY = all.Max(p => p.Y);
        double w = Math.Max(1, maxX - minX), h = Math.Max(1, maxY - minY);
        // Se recorta al contenido y se reduce el número de puntos (cada trazo, como máximo uno cada 0,5 px).
        var normalized = strokes.Select(s =>
        {
            var list = new List<Point>();
            foreach (var p in s)
            {
                var q = new Point((p.X - minX) / w, (p.Y - minY) / h);
                if (list.Count == 0 || Math.Abs(q.X - list[^1].X) * w + Math.Abs(q.Y - list[^1].Y) * h >= 0.5) list.Add(q);
            }
            return list;
        }).ToList();
        string name = _name.Text.Trim();
        Result = new SavedSignature(Guid.NewGuid(), name.Length > 0 ? name[..Math.Min(name.Length, 60)] : L.T("Firma"), w / h, normalized, DateTime.Now);
        DialogResult = true;
    }
}

/// <summary>Elección para firmar: qué firma, en qué color y con qué ancho (cm) por defecto.</summary>
public sealed record SignatureChoice(SavedSignature Signature, uint Rgb, double WidthCm);

/// <summary>Firmas guardadas: crear, eliminar y elegir una para firmar, con color y tamaño.</summary>
public sealed class SignaturesWindow : Window
{
    private readonly ListBox _list = new() { Height = 260, Width = 420 };
    private readonly RadioButton _blue = new() { Content = L.T("Azul"), IsChecked = true, Margin = new Thickness(0, 0, 12, 0) };
    private readonly RadioButton _black = new() { Content = L.T("Negro") };
    private readonly Slider _size = new() { Minimum = 2, Maximum = 12, Value = 5, Width = 200, TickFrequency = 0.5, IsSnapToTickEnabled = true };
    private readonly TextBlock _sizeText = new() { Width = 60, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private List<SavedSignature> _signatures = [];

    public SignatureChoice? Choice { get; private set; }

    public SignaturesWindow()
    {
        Title = L.T("Firmar");
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        System.Windows.Automation.AutomationProperties.SetName(_list, L.T("Firmas guardadas"));
        System.Windows.Automation.AutomationProperties.SetName(_size, L.T("Ancho de la firma en centímetros"));
        _size.ValueChanged += (_, _) => _sizeText.Text = $"{_size.Value:0.#} cm";
        _sizeText.Text = $"{_size.Value:0.#} cm";
        _blue.Checked += (_, _) => Reload();
        _black.Checked += (_, _) => Reload();

        var add = new Button { Content = L.T("Nueva firma…"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0) };
        add.Click += (_, _) => AddNew();
        var delete = new Button { Content = L.T("Eliminar"), Padding = new Thickness(10, 3, 10, 3) };
        delete.Click += (_, _) => DeleteSelected();
        var use = new Button { Content = L.T("Firmar el documento"), IsDefault = true, MinWidth = 150, Margin = new Thickness(0, 0, 8, 0) };
        use.Click += (_, _) => Accept();
        var cancel = new Button { Content = L.T("Cancelar"), IsCancel = true, MinWidth = 88 };
        _list.MouseDoubleClick += (_, _) => Accept();

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                new TextBlock { Text = L.T("Sus firmas guardadas:"), Margin = new Thickness(0, 0, 0, 6) },
                _list,
                new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Children = { add, delete } },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0),
                    Children = { new TextBlock { Text = "Color:", Width = 70, VerticalAlignment = VerticalAlignment.Center }, _blue, _black },
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0),
                    Children = { new TextBlock { Text = L.T("Ancho:"), Width = 70, VerticalAlignment = VerticalAlignment.Center }, _size, _sizeText },
                },
                new TextBlock
                {
                    Text = L.T("Después haga clic en la página para poner la firma con ese ancho, o arrastre un recuadro para darle el tamaño exacto."),
                    TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Opacity = 0.75, Margin = new Thickness(0, 10, 0, 0),
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0),
                    Children = { use, cancel },
                },
            },
        };
        Reload();
        if (_signatures.Count == 0) Loaded += (_, _) => AddNew();
    }

    private uint Rgb => _black.IsChecked == true ? 0x000000u : 0x1F3A93u;

    private void Reload()
    {
        if (_list is null) return;
        var selected = (_list.SelectedItem as FrameworkElement)?.Tag as SavedSignature;
        _signatures = SignatureStore.LoadAll();
        var brush = new SolidColorBrush(Color.FromRgb((byte)(Rgb >> 16), (byte)(Rgb >> 8), (byte)Rgb));
        _list.Items.Clear();
        foreach (var s in _signatures)
        {
            var item = new StackPanel { Tag = s, Margin = new Thickness(4) };
            item.Children.Add(new TextBlock { Text = s.Name, FontWeight = FontWeights.SemiBold });
            item.Children.Add(SignaturePreview.Create(s, 360, 70, brush));
            System.Windows.Automation.AutomationProperties.SetName(item, s.Name);
            _list.Items.Add(item);
            if (selected?.Id == s.Id) _list.SelectedItem = item;
        }
        if (_list.SelectedIndex < 0 && _list.Items.Count > 0) _list.SelectedIndex = _list.Items.Count - 1;
    }

    private void AddNew()
    {
        if (_signatures.Count >= SignatureStore.MaxSignatures)
        {
            MessageBox.Show(this, L.F($"Puede guardar hasta {SignatureStore.MaxSignatures} firmas. Elimine alguna para agregar otra."), L.T("Firmar"));
            return;
        }
        var pad = new SignaturePadWindow { Owner = this };
        if (pad.ShowDialog() != true || pad.Result is not { } signature) return;
        try
        {
            SignatureStore.Save(signature);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or CryptographicFailure)
        {
            MessageBox.Show(this, L.T("No se pudo guardar la firma: ") + ex.Message, L.T("Firmar"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Reload();
        _list.SelectedIndex = _list.Items.Count - 1;
    }

    private void DeleteSelected()
    {
        if ((_list.SelectedItem as FrameworkElement)?.Tag is not SavedSignature s) return;
        if (MessageBox.Show(this, L.F($"¿Eliminar la firma «{s.Name}» de este equipo?"), L.T("Eliminar firma"),
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            SignatureStore.Delete(s.Id);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, L.T("No se pudo eliminar: ") + ex.Message, L.T("Eliminar firma"));
        }
        Reload();
    }

    private void Accept()
    {
        if ((_list.SelectedItem as FrameworkElement)?.Tag is not SavedSignature s)
        {
            MessageBox.Show(this, L.T("Elija una firma, o cree una con «Nueva firma…»."), L.T("Firmar"));
            return;
        }
        Choice = new SignatureChoice(s, Rgb, _size.Value);
        DialogResult = true;
    }
}
