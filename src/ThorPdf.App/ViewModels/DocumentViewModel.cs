using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThorPdf.App.Engine;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App.ViewModels;

public enum ViewMode
{
    Continuous = 0,
    SinglePage = 1,
    TwoPage = 2,

    /// <summary>Como un libro abierto: la portada sola y después las páginas de a dos (2-3, 4-5…).</summary>
    Book = 3,
}

/// <summary>Fila del visor: una página o, en doble página, dos lado a lado.</summary>
public sealed class PageRow(IReadOnlyList<PageViewModel> pages)
{
    /// <summary>Margen horizontal de cada página en la plantilla (16 + 16 DIP).</summary>
    public const double PageMargin = 32;

    public IReadOnlyList<PageViewModel> Pages { get; } = pages;
    public double Height => Pages.Max(p => p.DisplayHeight);
}

public sealed record AttachmentEntry(int Index, string Name, long Size)
{
    public string SizeText => Size < 0 ? L.T("tamaño desconocido") : Size < 1024 ? $"{Size} bytes" :
        Size < 1024 * 1024 ? $"{Size / 1024.0:0.#} KB" : $"{Size / (1024.0 * 1024.0):0.##} MB";
}

/// <summary>Un campo del formulario en el panel lateral. Los botones de opción del mismo nombre forman un grupo.</summary>
public sealed class FormFieldEntry : ObservableObject
{
    private string _text;
    private bool _checked;
    private int _selectedIndex;

    public FormFieldEntry(FormFieldInfo first, List<FormFieldInfo> widgets, bool documentAllowsFilling = true)
    {
        DocumentAllowsFilling = documentAllowsFilling;
        Info = first;
        Widgets = widgets;
        _text = first.Value;
        _checked = first.IsChecked;
        if (first.Type == FormFieldType.RadioButton)
        {
            Options = [.. widgets.Select((w, i) => w.ExportValue.Length > 0 ? w.ExportValue : L.F($"Opción {i + 1}"))];
            _selectedIndex = widgets.FindIndex(w => w.IsChecked);
        }
        else
        {
            Options = first.Options;
            _selectedIndex = first.SelectedIndex;
        }
    }

    public FormFieldInfo Info { get; set; }
    public List<FormFieldInfo> Widgets { get; }
    public string[] Options { get; }

    /// <summary>Nombre para mostrar: el nombre descriptivo del campo o, si no tiene, la última parte de su nombre interno.</summary>
    public string Label
    {
        get
        {
            if (Info.Label.Trim().Length > 0) return Info.Label.Trim();
            string name = Info.Name;
            int dot = name.LastIndexOf('.');
            if (dot >= 0) name = name[(dot + 1)..];
            int bracket = name.IndexOf('[', StringComparison.Ordinal);
            if (bracket > 0) name = name[..bracket];
            return name.Length > 0 ? name : L.T("(campo sin nombre)");
        }
    }

    /// <summary>Falso si el autor protegió el PDF sin permiso de rellenar: los controles se muestran bloqueados.</summary>
    public bool DocumentAllowsFilling { get; }

    public bool IsReadOnly => (Info.Flags & 1) != 0 || !DocumentAllowsFilling;
    public bool IsRequired => (Info.Flags & 2) != 0;
    public bool IsMultiline => (Info.Flags & 4096) != 0;
    public bool IsEditable => !IsReadOnly && Info.Type != FormFieldType.Signature;

    public string Header => L.F($"{Label}{(IsRequired ? " *" : "")} · pág. {Info.PageIndex + 1}{((Info.Flags & 1) != 0 ? L.T(" · solo lectura") : "")}");

    public bool IsText => Info.Type == FormFieldType.Text;
    public bool ShowsMultilineHint => IsText && IsMultiline && !IsReadOnly;
    public bool IsCheck => Info.Type == FormFieldType.CheckBox;
    public bool IsChoice => Info.Type is FormFieldType.ComboBox or FormFieldType.ListBox or FormFieldType.RadioButton;
    public bool IsSignature => Info.Type == FormFieldType.Signature;

    public string Text { get => _text; set => Set(ref _text, value); }
    public bool Checked { get => _checked; set => Set(ref _checked, value); }
    public int SelectedIndex { get => _selectedIndex; set => Set(ref _selectedIndex, value); }

    public string AccessibleName => $"{Label}{(IsRequired ? L.T(", obligatorio") : "")}";

    public void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(AccessibleName));
    }
}

/// <summary>Un comentario en el panel lateral.</summary>
public sealed record CommentEntry(AnnotationInfo Info)
{
    public string Kind => Info.Subtype switch
    {
        1 => L.T("Nota"),
        3 => L.T("Cuadro de texto"),
        4 => L.T("Línea"),
        5 => L.T("Rectángulo"),
        6 => L.T("Elipse"),
        7 => L.T("Polígono"),
        8 => L.T("Polilínea"),
        9 => L.T("Resaltado"),
        10 => L.T("Subrayado"),
        11 => L.T("Subrayado ondulado"),
        12 => L.T("Tachado"),
        13 => Info.Contents == "Firma" ? L.T("Firma") : L.T("Sello"),
        14 => L.T("Marca de inserción"),
        15 => L.T("Dibujo"),
        17 => L.T("Archivo adjunto"),
        18 => L.T("Sonido"),
        19 => L.T("Película"),
        22 => L.T("Marca de impresora"),
        25 => L.T("Marca de agua"),
        28 => L.T("Redacción"),
        _ => L.T("Comentario"),
    };

    public string Header => L.F($"{Kind} · pág. {Info.PageIndex + 1}");

    public string Text => Info.Contents.Length > 160 ? Info.Contents[..160] + "…" : Info.Contents;

    public bool HasText => Info.Contents.Trim().Length > 0;

    public System.Windows.Media.Brush ColorBrush => Info.Rgb < 0
        ? System.Windows.Media.Brushes.Transparent
        : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb((byte)(Info.Rgb >> 16), (byte)(Info.Rgb >> 8), (byte)Info.Rgb));

    public string AccessibleName => HasText ? $"{Header}: {Text}" : Header;
}

public sealed record OutlineEntry(string Title, int PageIndex, int Level)
{
    /// <summary>El PDF no le puso nombre: el texto es de la interfaz.</summary>
    public bool Untitled { get; init; }

    public Thickness Indent => new(Level * 14, 2, 4, 2);
    public string ToolTipText => PageIndex >= 0 ? L.F($"{Title} — página {PageIndex + 1}") : Title;
}

/// <summary>Un documento abierto en una pestaña, con su propio motor aislado.</summary>
public sealed class DocumentViewModel : ObservableObject, IAsyncDisposable
{
    public static readonly double[] ZoomSteps = [0.25, 0.33, 0.5, 0.67, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0, 4.0, 6.0, 8.0];
    public const double MinZoom = 0.1;
    public const double MaxZoom = 8.0;

    private readonly SemaphoreSlim _renderGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<(int Page, int Match)> _matches = [];

    // Caché de páginas que salieron de pantalla: volver atrás no exige dibujarlas de nuevo.

    // Las páginas principales tienen prioridad sobre las miniaturas.
    private int _pendingMainRenders;

    private readonly Stopwatch _sinceLoad = new();
    private bool _firstPageReported;
    private CancellationTokenSource? _searchCts;
    private RenderClient? _client;
    private double _zoom = 1.0;
    private int _rotation;
    private int _currentPage = 1;
    private int _currentMatch = -1;
    private string _status = L.T("Abriendo…");
    private string? _error;
    private bool _isLoaded;
    private bool _isSidePanelOpen = Preferences.SidePanelOpen;
    private bool _isSearchOpen;
    private bool _matchCase;
    private string _searchStatus = "";
    private bool _hasOutline;

    public DocumentViewModel(string filePath, long fileSize)
    {
        FilePath = filePath;
        FileSize = fileSize;
        Title = Path.GetFileName(filePath);
        Changes.ProtectionLost += () => System.Windows.Application.Current?.Dispatcher.InvokeAsync(() => OnPropertyChanged(nameof(ShowsRecoveryLost)));
    }

    public string FilePath { get; }
    public long FileSize { get; }
    public string Title { get; }
    public ObservableCollection<PageViewModel> Pages { get; } = [];
    public ObservableCollection<OutlineEntry> Outline { get; } = [];
    public ObservableCollection<AttachmentEntry> Attachments { get; } = [];
    public ObservableCollection<CommentEntry> Comments { get; } = [];
    public ObservableCollection<FormFieldEntry> FormFields { get; } = [];

    private string _formStatus = "";

    /// <summary>Texto bajo la lista de campos.</summary>
    public string FormStatus { get => _formStatus; private set => Set(ref _formStatus, value); }

    public bool CanFillForms { get; private set; } = true;
    public bool IsEncrypted { get; private set; }

    /// <summary>Tiene firmas digitales: cualquier copia modificada las invalida.</summary>
    public bool IsSigned { get; private set; }
    private FormKind _formKind;

    public FormKind FormKind
    {
        get => _formKind;
        private set { if (Set(ref _formKind, value)) OnPropertyChanged(nameof(ShowIdentifyForms)); }
    }

    /// <summary>Sin formulario: el panel «Formulario» ofrece identificar campos a partir de los cuadros dibujados.</summary>
    public bool ShowIdentifyForms => _formKind == FormKind.None;

    private bool _commentsPanelOpen;
    private string _commentsStatus = "";

    /// <summary>Texto bajo la lista de comentarios (vacía, truncada…).</summary>
    public string CommentsStatus { get => _commentsStatus; private set => Set(ref _commentsStatus, value); }

    // Panel «Traducir» (el estado es por documento; el traductor es uno solo para toda la aplicación).
    private int _translateDirection;
    private string _translationText = "";
    private string _translationStatus = L.T("Seleccione texto o use «Traducir página». Todo ocurre en este equipo, sin conexión.");
    private bool _isTranslating;

    /// <summary>0 = inglés → español, 1 = español → inglés.</summary>
    public int TranslateDirection { get => _translateDirection; set => Set(ref _translateDirection, value); }
    public string TranslationText { get => _translationText; set => Set(ref _translationText, value); }
    public string TranslationStatus { get => _translationStatus; set => Set(ref _translationStatus, value); }
    public bool IsTranslating { get => _isTranslating; set { if (Set(ref _isTranslating, value)) OnPropertyChanged(nameof(CanTranslate)); } }
    public bool CanTranslate => !_isTranslating;

    /// <summary>Filas que muestra el visor según el modo de vista.</summary>
    public ObservableCollection<PageRow> Rows { get; } = [];
    public ViewMode Mode { get; private set; } = ViewMode.Continuous;

    /// <summary>La vista se mantiene encajada (página o par completo) al cambiar el área visible.</summary>
    public bool AutoFitView { get; set; }

    public void SetMode(ViewMode mode)
    {
        if (mode == Mode) return;
        Mode = mode;
        RebuildRows();
    }

    private void RebuildRows()
    {
        Rows.Clear();
        if (Pages.Count == 0) return;
        switch (Mode)
        {
            case ViewMode.SinglePage:
                Rows.Add(new PageRow([Pages[Math.Clamp(CurrentPage - 1, 0, Pages.Count - 1)]]));
                break;
            case ViewMode.TwoPage:
                for (int i = 0; i < Pages.Count; i += 2)
                {
                    Rows.Add(new PageRow(i + 1 < Pages.Count ? [Pages[i], Pages[i + 1]] : [Pages[i]]));
                }
                break;
            case ViewMode.Book:
                Rows.Add(new PageRow([Pages[0]]));
                for (int i = 1; i < Pages.Count; i += 2)
                {
                    Rows.Add(new PageRow(i + 1 < Pages.Count ? [Pages[i], Pages[i + 1]] : [Pages[i]]));
                }
                break;
            default:
                foreach (var p in Pages) Rows.Add(new PageRow([p]));
                break;
        }
    }

    /// <summary>Vista de a dos páginas (con o sin la portada sola).</summary>
    public bool IsSpread => Mode is ViewMode.TwoPage or ViewMode.Book;

    /// <summary>Fila que contiene una página (en modo página individual siempre es la 0).</summary>
    public int RowIndexOf(int pageIndex) => Mode switch
    {
        ViewMode.TwoPage => pageIndex / 2,
        ViewMode.Book => (pageIndex + 1) / 2,
        ViewMode.SinglePage => 0,
        _ => pageIndex,
    };

    /// <summary>En modo página individual, cambia la página mostrada.</summary>
    public void ShowSinglePage(int pageIndex)
    {
        if (Mode != ViewMode.SinglePage || pageIndex < 0 || pageIndex >= Pages.Count) return;
        if (Rows.Count == 1 && Rows[0].Pages[0].Index == pageIndex) return;
        Rows.Clear();
        Rows.Add(new PageRow([Pages[pageIndex]]));
    }

    private bool _hasAttachments;
    public bool HasAttachments { get => _hasAttachments; private set => Set(ref _hasAttachments, value); }

    /// <summary>Texto seleccionado con el ratón (vacío si no hay selección).</summary>
    public string SelectedText { get; private set; } = string.Empty;
    private PageViewModel? _selectionPage;
    private (PageViewModel Page, double X1, double Y1, double X2, double Y2)? _pendingSelection;
    private bool _selecting;

    /// <summary>Factor de escala de píxeles físicos por DIP del monitor actual.</summary>
    public double DpiScale { get; set; } = 1.0;

    public int PageCount => Pages.Count;

    public bool IsLoaded { get => _isLoaded; private set => Set(ref _isLoaded, value); }
    public bool HasOutline { get => _hasOutline; private set => Set(ref _hasOutline, value); }
    public bool IsSidePanelOpen { get => _isSidePanelOpen; set => Set(ref _isSidePanelOpen, value); }
    public bool IsSearchOpen { get => _isSearchOpen; set => Set(ref _isSearchOpen, value); }
    public bool MatchCase { get => _matchCase; set => Set(ref _matchCase, value); }
    public string SearchStatus { get => _searchStatus; private set => Set(ref _searchStatus, value); }
    public string? SearchQuery { get; private set; }
    public bool SearchMatchCase { get; private set; }

    public double Zoom
    {
        get => _zoom;
        private set
        {
            if (Set(ref _zoom, value)) OnPropertyChanged(nameof(ZoomText));
        }
    }

    public string ZoomText => $"{Math.Round(_zoom * 100)} %";

    /// <summary>Rotación de la vista en cuartos de vuelta horarios. No modifica el documento.</summary>
    public int Rotation => _rotation;

    public int CurrentPage
    {
        get => _currentPage;
        set { if (Set(ref _currentPage, Math.Clamp(value, 1, Math.Max(1, PageCount)))) OnPropertyChanged(nameof(CurrentPageItem)); }
    }

    /// <summary>La página actual: su miniatura queda marcada en el panel lateral.</summary>
    public PageViewModel? CurrentPageItem => _currentPage <= Pages.Count ? Pages[_currentPage - 1] : null;

    public string Status { get => _status; set => Set(ref _status, value); }

    public string? Error
    {
        get => _error;
        set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); }
    }

    public bool HasError => _error is not null;

    /// <summary>El motor aislado de este documento se detuvo (fallo, tiempo excedido o respuesta inválida).</summary>
    public bool EngineStopped
    {
        get => _engineStopped;
        private set
        {
            if (!Set(ref _engineStopped, value)) return;
            OnPropertyChanged(nameof(ShowsRecoveryLost));
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    private bool _engineStopped;

    /// <summary>Marca el motor como detenido y explica cómo seguir. La pestaña ofrece reabrir el documento.</summary>
    public void MarkEngineStopped(string reason)
    {
        if (EngineStopped) return;
        EngineStopped = true;
        Error = reason + (!HasUnsavedChanges ? L.T(" Pulse «Reabrir documento» para seguir con un motor nuevo.")
            : CanRecoverChanges ? L.T(" Los cambios sin guardar siguen en la memoria de THOR: pulse «Reabrir documento» para recuperarlos.")
            : L.T(" Los cambios sin guardar ocupaban demasiado para conservarlos en memoria y se perdieron. Pulse «Reabrir documento» para seguir con un motor nuevo."));
    }

    /// <summary>Se está escribiendo un párrafo que el documento todavía no tiene (para ofrecer copiarlo si el motor se detiene).</summary>
    public bool HasOpenParagraph { get => _hasOpenParagraph; set => Set(ref _hasOpenParagraph, value); }
    private bool _hasOpenParagraph;

    public RenderClient? Client => _client;

    /// <summary>Se dispara una vez, cuando la primera página está visible: milisegundos desde la apertura y tamaño en píxeles.</summary>
    public event Action<long, int, int>? FirstPageRendered;

    /// <summary>Tiempos medidos al abrir (ms, -1 = sin medir), para Ayuda → Medir rendimiento.</summary>
    public long OpenMilliseconds { get; set; } = -1;
    public long FirstPageMilliseconds { get; set; } = -1;
    public (long Read, long Engine, long Parse) OpenDetail { get; set; }
    public (int Width, int Height) FirstPagePixels { get; set; }

    /// <summary>Estadísticas de render: cantidad y tiempo medio por página, para diagnosticar rendimiento.</summary>
    public int RenderCount { get; private set; }
    public double AverageRenderMs => RenderCount == 0 ? 0 : _totalRenderMs / RenderCount;
    private double _totalRenderMs;

    /// <summary>El autor permite reorganizar las páginas (sin cifrar o con permiso de modificar/ensamblar).</summary>
    public bool CanAssemble { get; private set; } = true;

    /// <summary>El autor permite añadir comentarios.</summary>
    public bool CanAnnotate { get; private set; } = true;

    // Operaciones de comentarios que se pueden deshacer en esta sesión y cuántas faltan por guardar.
    private int _undoDepth;
    private int _unsavedAnnotations;

    // Puntos de la selección actual (relativos, página sin girar): el motor ajusta el marcado al texto.
    private (PageViewModel Page, double X1, double Y1, double X2, double Y2)? _selectionPoints;

    public bool HasUnsavedChanges => _unsavedAnnotations > 0;
    public bool CanUndoAnnotation => _undoDepth > 0;

    /// <summary>Letras del principio del nombre que se repiten en otra pestaña (0: ninguna se parece).</summary>
    public int SharedTitleStart { get => _sharedTitleStart; set => Set(ref _sharedTitleStart, value); }
    private int _sharedTitleStart;

    /// <summary>Nombre de la pestaña para los lectores de pantalla: dice si hay cambios sin guardar (en pantalla, un punto).</summary>
    public string TabTitle => HasUnsavedChanges ? Title + L.T(", con cambios sin guardar") : Title;

    public string TabToolTip => HasUnsavedChanges ? FilePath + Environment.NewLine + L.T("Tiene cambios sin guardar") : FilePath ?? "";

    private void UnsavedChanged()
    {
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(TabTitle));
        OnPropertyChanged(nameof(TabToolTip));
        OnPropertyChanged(nameof(ShowsRecoveryLost));
    }

    public void Load(RenderClient client, DocumentInfo info)
    {
        AttachClient(client);
        ApplyInfo(info);
        Status = L.F($"{info.PageCount} páginas");
        IsLoaded = true;
        OnPropertyChanged(nameof(CurrentPageItem));
        _sinceLoad.Restart();
    }

    private void AttachClient(RenderClient client)
    {
        _client = client;
        client.Changed += Changes.Add;
        client.Faulted += () => System.Windows.Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (_client == client) MarkEngineStopped(L.T("El motor aislado de este documento se detuvo (por un fallo, un tiempo excedido o una respuesta inválida). " +
                                                     "El resto de THOR sigue funcionando."));
        });
    }

    // ---------------------------------------------------------------- Pestañas en reposo

    /// <summary>
    /// El archivo del documento, abierto en solo lectura mientras dure la pestaña. Mientras el contenido del motor sea
    /// exactamente este archivo, la pestaña puede ponerse en reposo: se cierra su motor (y la memoria que usa) y al
    /// volver se abre uno nuevo con el mismo archivo, en la misma página. Si hay cambios sin guardar, no se duerme.
    /// </summary>
    private FileStream? _sourceFile;
    private bool _contentIsSource;
    private int _searching;

    /// <summary>Proceso del motor de esta pestaña (null si está en reposo).</summary>
    public int? EngineProcessId => _client?.ProcessId;

    /// <summary>La pestaña está en reposo: sin motor hasta que se vuelva a mirar.</summary>
    public bool IsHibernated { get; private set; }

    /// <summary>Cuándo se dejó de mirar (para decidir cuándo ponerla en reposo).</summary>
    public DateTime InactiveSince { get; set; } = DateTime.UtcNow;

    /// <summary>Último dibujo pedido al motor y último reinicio (null si nunca se reinició).</summary>
    public DateTime LastRender { get; private set; } = DateTime.UtcNow;
    public DateTime? LastWake { get; private set; }

    /// <summary>Para la prueba de memoria: motores reiniciados en esta sesión y lo que tardó cada uno en volver (ms).</summary>
    internal static List<double> WakeTimes { get; } = [];

    private long _sourceLength;
    private DateTime _sourceWritten;

    /// <summary>La pestaña se queda con el archivo abierto (solo lectura) para poder despertar su motor más tarde.</summary>
    public void KeepSource(FileStream file)
    {
        KeepFile(file);
        _contentIsSource = true;
        Changes.Clear();
    }

    private void KeepFile(FileStream file)
    {
        if (_sourceFile != file) _sourceFile?.Dispose();
        _sourceFile = file;
        _sourceLength = file.Length;
        _sourceWritten = File.GetLastWriteTimeUtc(file.SafeFileHandle);
    }

    /// <summary>
    /// Puede ponerse en reposo sin perder nada: motor sano, contenido idéntico a su archivo, sin cambios sin guardar ni
    /// deshacer pendiente, sin contraseña y sin búsqueda en curso. No mira si hay un dibujo en curso (eso lo decide
    /// <see cref="CanHibernate"/> y, ya con el turno tomado, <see cref="HibernateAsync"/>).
    /// </summary>
    private bool IsRestEligible =>
        !IsHibernated && IsLoaded && _client is { IsFaulted: false } && _sourceFile is not null && _contentIsSource &&
        !HasUnsavedChanges && _undoDepth == 0 && _textUndoDepth == 0 && !IsEncrypted && _searching == 0 && !IsSelecting &&
        !IsTranslating && !_lifetime.IsCancellationRequested;

    /// <summary>Se puede poner en reposo ahora: cumple las condiciones y no hay nada en curso con el motor.</summary>
    public bool CanHibernate => IsRestEligible && _transition.CurrentCount > 0 && _renderGate.CurrentCount > 0 && _client!.IsIdle;

    /// <summary>Dormir y despertar van de a uno: nunca dos a la vez sobre el mismo documento.</summary>
    private readonly SemaphoreSlim _transition = new(1, 1);

    /// <summary>
    /// Errores que pueden ocurrir al cerrar o abrir un motor y de los que la pestaña se recupera: disco o red, archivo
    /// cambiado, el propio motor, Windows sin recursos, o el documento cerrado mientras tanto.
    /// </summary>
    internal static bool IsRecoverable(Exception ex) =>
        ex is EngineErrorException or EngineFaultedException or ProtocolException or TimeoutException or OperationCanceledException or ObjectDisposedException
            or IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException;

    /// <summary>
    /// Cierra el motor de esta pestaña (la memoria vuelve al sistema). Las páginas, la posición y el zoom se conservan.
    /// Devuelve si quedó en reposo; nunca lanza por errores recuperables.
    /// </summary>
    public async Task<bool> HibernateAsync()
    {
        if (!CanHibernate) return false;
        try
        {
            await _transition.WaitAsync(_lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        try
        {
            await _renderGate.WaitAsync(_lifetime.Token); // ninguna página a medio dibujar
            try
            {
                // Con el turno de dibujo ya tomado: se vuelven a comprobar las condiciones, pero no el turno (que es nuestro).
                if (!IsRestEligible || _client is not { IsIdle: true } client) return false;
                _client = null;
                IsHibernated = true;
                RenderCache.Invalidate(this);
                _textBlocks.Clear();
                foreach (var p in Pages)
                {
                    if (!p.IsRealized) p.Image = null;
                    if (!p.IsThumbRealized) p.Thumb = null;
                }
                await client.DisposeAsync();
                return true;
            }
            finally
            {
                _renderGate.Release();
            }
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            // Cerrar el motor falló a medias: la pestaña ya no lo usa y su Job Object lo termina.
            return IsHibernated;
        }
        finally
        {
            _transition.Release();
        }
    }

    /// <summary>
    /// Vuelve a abrir el motor de una pestaña en reposo, con el mismo archivo (sin leerlo entero). Si falla por algo
    /// pasajero, lo intenta una vez más. Si aun así no se puede, la pestaña lo explica y ofrece «Reabrir documento»; al
    /// volver a elegirla también se intenta de nuevo. Devuelve si tiene motor; nunca lanza por errores recuperables.
    /// </summary>
    public async Task<bool> WakeAsync()
    {
        try
        {
            await _transition.WaitAsync(_lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        try
        {
            if (!IsHibernated) return _client is not null;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    await StartEngineAgainAsync();
                    return true;
                }
                catch (Exception ex) when (IsRecoverable(ex))
                {
                    if (_lifetime.IsCancellationRequested) return false; // se cerró la pestaña
                    // Un archivo distinto o dañado no se arregla insistiendo.
                    if (attempt == 1 && ex is not (InvalidDataException or EngineErrorException))
                    {
                        await Task.Delay(400);
                        continue;
                    }
                    MarkEngineStopped(L.F($"No se pudo reanudar este documento: {L.M(ex.Message)}"));
                    return false;
                }
            }
        }
        finally
        {
            _transition.Release();
        }
    }

    /// <summary>Los cambios sin guardar, en memoria, por si el motor se detiene.</summary>
    internal ChangeLog Changes { get; } = new();

    /// <summary>Los cambios sin guardar se pueden repetir en un motor nuevo.</summary>
    public bool CanRecoverChanges => !Changes.IsIncomplete;

    /// <summary>
    /// Hay cambios sin guardar que THOR ya no podría recuperar si el motor se detiene (ocupan demasiado): se recomienda guardar.
    /// </summary>
    public bool ShowsRecoveryLost => HasUnsavedChanges && Changes.IsIncomplete && !_recoveryLostHidden && !EngineStopped;
    private bool _recoveryLostHidden;

    public void HideRecoveryLost()
    {
        _recoveryLostHidden = true;
        OnPropertyChanged(nameof(ShowsRecoveryLost));
    }

    /// <summary>Tras una caída del motor: cuántos cambios había y cuántos se repitieron en el nuevo.</summary>
    public sealed record Recovery(int Applied, int Total);

    /// <summary>
    /// Vuelve a abrir el documento con un motor nuevo, en esta misma pestaña, y repite los cambios sin guardar. Las páginas, la
    /// posición, el zoom y el párrafo que se esté escribiendo siguen donde estaban. Si un cambio no se puede repetir, se detiene
    /// ahí: lo anterior queda aplicado. Lanza si no se pudo abrir (la pestaña sigue detenida y los cambios, en memoria).
    /// </summary>
    /// <param name="password">Pide la contraseña de un documento protegido (no se guarda); null si se prefirió no seguir.</param>
    /// <returns>Null si se canceló la contraseña.</returns>
    public async Task<Recovery?> ReviveAsync(Func<bool, string?> password)
    {
        await _transition.WaitAsync(_lifetime.Token);
        try
        {
            if (_client is { IsFaulted: false }) return new Recovery(0, 0);
            var steps = Changes.Steps;
            int usable = steps.Length;
            while (true)
            {
                RenderClient? client = null;
                try
                {
                    client = await RenderClient.StartAsync(probeDirectory: null, _lifetime.Token);
                    if (await OpenAgainAsync(client, password) is not { } info) return null;
                    if (info.PageCount != Pages.Count) throw new InvalidDataException(L.T("El archivo cambió desde que se abrió."));
                    var sizes = info.Pages.ToArray();
                    int applied = 0;
                    try
                    {
                        for (; applied < usable; applied++)
                        {
                            if (await client.ReplayAsync(steps[applied], _lifetime.Token) is { } turned) sizes[turned.Page] = turned.Size;
                        }
                    }
                    catch (EngineErrorException)
                    {
                        // El motor rechazó este cambio y sigue bien: queda lo anterior.
                    }
                    catch (EngineFaultedException) when (applied < usable)
                    {
                        // Justo este cambio lo detiene: otro motor, solo con los anteriores.
                        usable = applied;
                        continue;
                    }
                    _lifetime.Token.ThrowIfCancellationRequested();
                    Adopt(client, sizes, new Recovery(applied, steps.Length));
                    var adopted = client;
                    client = null;
                    await RepeatFieldsAsync(adopted);
                    return new Recovery(applied, steps.Length);
                }
                finally
                {
                    if (client is not null) await client.DisposeAsync();
                }
            }
        }
        finally
        {
            _transition.Release();
        }
    }

    private async Task<DocumentInfo?> OpenAgainAsync(RenderClient client, Func<bool, string?> password)
    {
        if (Changes is { Content: { } whole, FromFile: 0 }) return await client.OpenAsync(whole, null, _lifetime.Token);
        if (_sourceFile is not { } file || file.SafeFileHandle.IsClosed)
        {
            if (FilePath is null) throw new IOException(L.T("El archivo ya no está disponible."));
            KeepFile(new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.None));
            file = _sourceFile!;
            if (file.Length != FileSize) throw new InvalidDataException(L.T("El archivo cambió desde que se abrió."));
        }
        if (file.Length != _sourceLength || File.GetLastWriteTimeUtc(file.SafeFileHandle) != _sourceWritten)
        {
            throw new InvalidDataException(L.T("El archivo cambió desde que se abrió."));
        }
        if (Changes is { Content: { } added, FromFile: > 0 and var start })
        {
            // El archivo del disco más lo que se le había agregado.
            byte[] pdf = new byte[start + added.LongLength];
            for (long at = 0; at < start;)
            {
                int read = await RandomAccess.ReadAsync(file.SafeFileHandle, pdf.AsMemory((int)at, (int)(start - at)), at, _lifetime.Token);
                if (read == 0) throw new InvalidDataException(L.T("El archivo cambió desde que se abrió."));
                at += read;
            }
            added.CopyTo(pdf, start);
            return await client.OpenAsync(pdf, null, _lifetime.Token);
        }
        string? typed = null;
        while (true)
        {
            try
            {
                return await client.OpenFileAsync(file.SafeFileHandle, file.Length, typed, _lifetime.Token);
            }
            catch (EngineErrorException ex) when (ex.Code == WorkerErrorCode.PasswordRequired)
            {
                typed = password(typed is not null);
                if (string.IsNullOrEmpty(typed)) return null;
            }
        }
    }

    /// <summary>El motor nuevo pasa a ser el de esta pestaña.</summary>
    private void Adopt(RenderClient client, PageSize[] sizes, Recovery recovery)
    {
        AttachClient(client);
        IsHibernated = false;
        LastWake = LastRender = DateTime.UtcNow;
        if (recovery.Applied < recovery.Total)
        {
            Changes.KeepFirst(recovery.Applied);
            _undoDepth = _textUndoDepth = 0;
            _unsavedAnnotations = recovery.Applied + (Changes.Content is null ? 0 : 1);
        }
        else if (Changes.IsIncomplete)
        {
            _undoDepth = _textUndoDepth = _unsavedAnnotations = 0;
            _contentIsSource = true; // el motor volvió a abrir el archivo tal como está
            Changes.Clear();
        }
        EngineStopped = false;
        Error = null;
        _textBlocks.Clear();
        _pageAnnotations.Clear();
        ClearImageCache();
        foreach (var page in Pages)
        {
            if (page.WidthPt != sizes[page.Index].WidthPt || page.HeightPt != sizes[page.Index].HeightPt)
            {
                page.ReplaceSize(sizes[page.Index].WidthPt, sizes[page.Index].HeightPt);
                page.ApplyZoom(_zoom, _rotation);
            }
            page.RenderedZoom = -1;
            if (page.IsRealized) RequestRender(page);
            page.Thumb = null;
            if (page.IsThumbRealized) RequestThumbnail(page);
        }
        UnsavedChanged();
        OnPropertyChanged(nameof(CanUndoAnnotation));
        OnPropertyChanged(nameof(CanUndoTextEdit));
        if (_commentsPanelOpen) _ = LoadCommentsAsync();
    }

    private async Task StartEngineAgainAsync()
    {
        var clock = Stopwatch.StartNew();
        RenderClient? client = null;
        try
        {
            if (_sourceFile is not { } file || file.SafeFileHandle.IsClosed) throw new IOException(L.T("El archivo ya no está disponible."));
            if (file.Length != _sourceLength || File.GetLastWriteTimeUtc(file.SafeFileHandle) != _sourceWritten)
            {
                throw new InvalidDataException(L.T("El archivo cambió mientras la pestaña estaba en reposo."));
            }
            client = await RenderClient.StartAsync(probeDirectory: null, _lifetime.Token);
            var info = await client.OpenFileAsync(file.SafeFileHandle, file.Length, null, _lifetime.Token);
            if (info.PageCount != Pages.Count) throw new InvalidDataException(L.T("El archivo cambió mientras la pestaña estaba en reposo."));
            _lifetime.Token.ThrowIfCancellationRequested(); // cerrada mientras tanto: el motor nuevo no queda huérfano
            AttachClient(client);
            client = null;
            IsHibernated = false;
            LastWake = LastRender = DateTime.UtcNow;
            if (EngineStopped)
            {
                EngineStopped = false;
                Error = null;
            }
            Changes.Clear();
            WakeTimes.Add(clock.Elapsed.TotalMilliseconds);
            foreach (var p in Pages)
            {
                if (p.IsRealized) RequestRender(p);
                if (p.IsThumbRealized) RequestThumbnail(p);
            }
        }
        finally
        {
            if (client is not null) await client.DisposeAsync();
        }
    }

    private void ApplyInfo(DocumentInfo info)
    {
        CanAssemble = info.CanAssemble;
        CanAnnotate = info.CanAnnotate;
        CanFillForms = info.CanFillForms;
        IsEncrypted = info.IsEncrypted;
        IsSigned = info.IsSigned;
        FormKind = info.Form;
        Pages.Clear();
        for (int i = 0; i < info.PageCount; i++)
        {
            var p = new PageViewModel(i, info.PageCount, info.Pages[i].WidthPt, info.Pages[i].HeightPt) { Owner = this };
            p.ApplyZoom(_zoom, _rotation);
            Pages.Add(p);
        }
        OnPropertyChanged(nameof(PageCount));
        RebuildRows();
    }

    /// <summary>
    /// Reemplaza el contenido del documento abierto por una versión procesada (por ejemplo, con el texto del OCR),
    /// en el mismo motor y la misma pestaña. Queda como cambio pendiente: se guarda con Guardar, sin crear copias.
    /// </summary>
    public async Task ReplaceContentAsync(byte[] pdf)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        var info = await client.OpenAsync(pdf, null, _lifetime.Token);
        // Si es el mismo archivo con algo agregado al final (el OCR lo hace así), basta con conservar lo agregado.
        long same = _sourceFile is { SafeFileHandle.IsClosed: false } file ? await Task.Run(() => StartsWithFile(pdf, file)) : 0;
        Changes.Rebase(pdf, same);
        _contentIsSource = false; // el motor ya no tiene el archivo de disco, sino esta versión
        ReloadFrom(info);
        _unsavedAnnotations++;
        _textUndoDepth = 0; // el motor descartó las copias para deshacer texto
        OnPropertyChanged(nameof(CanUndoTextEdit));
        UnsavedChanged();
    }

    /// <returns>El tamaño del archivo si <paramref name="pdf"/> empieza exactamente con él; si no, 0.</returns>
    internal static long StartsWithFile(byte[] pdf, FileStream file)
    {
        try
        {
            long length = RandomAccess.GetLength(file.SafeFileHandle);
            if (length == 0 || length > pdf.LongLength) return 0;
            byte[] block = System.Buffers.ArrayPool<byte>.Shared.Rent(1 << 18);
            try
            {
                for (long at = 0; at < length;)
                {
                    int read = RandomAccess.Read(file.SafeFileHandle, block.AsSpan(0, (int)Math.Min(block.Length, length - at)), at);
                    if (read == 0 || !block.AsSpan(0, read).SequenceEqual(pdf.AsSpan((int)at, read))) return 0;
                    at += read;
                }
                return length;
            }
            finally
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(block, clearArray: true);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or UnauthorizedAccessException)
        {
            return 0; // no se pudo leer: se conserva entero
        }
    }

    /// <summary>
    /// Cambió el idioma con el documento abierto: se traducen los textos de la interfaz que ya estaban escritos. No toca el
    /// documento, la posición, los cambios pendientes, el deshacer ni lo escrito por el usuario.
    /// </summary>
    public void RefreshLanguage(Func<string, string> convert)
    {
        UnsavedChanged();
        Status = convert(Status);
        FormStatus = convert(FormStatus);
        CommentsStatus = convert(CommentsStatus);
        SearchStatus = convert(SearchStatus);
        TranslationStatus = convert(TranslationStatus);
        if (Error is { } error) Error = convert(error);
        foreach (var p in Pages) p.RefreshLanguage(_rotation, convert);
        foreach (var f in FormFields) f.RefreshLanguage();
        for (int i = 0; i < Comments.Count; i++) Comments[i] = Comments[i] with { };
        for (int i = 0; i < Attachments.Count; i++) Attachments[i] = Attachments[i] with { };
        for (int i = 0; i < Outline.Count; i++) Outline[i] = Outline[i] with { Title = Outline[i].Untitled ? L.T("(sin título)") : Outline[i].Title };
    }

    /// <summary>El motor cargó otro contenido (OCR, campos nuevos, deshacer texto): páginas, caché y paneles de nuevo.</summary>
    private void ReloadFrom(DocumentInfo info)
    {
        ClearSearch();
        ClearImageCache();
        _selectionPoints = null;
        ResetFormFields();
        _textBlocks.Clear();
        ApplyInfo(info);
        _undoDepth = 0; // el historial de deshacer era del contenido anterior
        OnPropertyChanged(nameof(CanUndoAnnotation));
        Status = L.F($"{info.PageCount} páginas");
        _ = LoadOutlineAsync();
        _ = LoadAttachmentsAsync();
        _ = LoadFormFieldsAsync();
    }

    /// <summary>Carga el índice. Un fallo aquí no impide leer el documento.</summary>
    public async Task LoadOutlineAsync()
    {
        if (_client is null) return;
        try
        {
            var outline = await _client.GetOutlineAsync(PageCount, _lifetime.Token);
            Outline.Clear();
            foreach (var item in outline.Items) Outline.Add(new OutlineEntry(item.Title == "(sin título)" ? L.T("(sin título)") : item.Title, item.PageIndex, item.Level) { Untitled = item.Title == "(sin título)" });
            HasOutline = Outline.Count > 0;
        }
        catch (Exception ex) when (ex is EngineErrorException or OperationCanceledException)
        {
            HasOutline = false;
        }
    }

    public async Task LoadAttachmentsAsync()
    {
        if (_client is null) return;
        try
        {
            var list = await _client.ListAttachmentsAsync(_lifetime.Token);
            Attachments.Clear();
            foreach (var a in list.Items) Attachments.Add(new AttachmentEntry(a.Index, a.Name, a.Size));
            HasAttachments = Attachments.Count > 0;
        }
        catch (Exception ex) when (ex is EngineErrorException or OperationCanceledException)
        {
            HasAttachments = false;
        }
    }

    // ---------------------------------------------------------------- Enlaces

    /// <summary>Pide los enlaces de una página una sola vez, cuando aparece en pantalla.</summary>
    public async void RequestLinks(PageViewModel page)
    {
        if (page.LinksRequested || _client is not { IsFaulted: false } client) return;
        page.LinksRequested = true;
        try
        {
            var links = await client.GetLinksAsync(page.Index, PageCount, _lifetime.Token);
            page.RawLinks = links.Links;
            page.RefreshLinks(_rotation);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or ObjectDisposedException)
        {
            // Sin enlaces para esta página: no impide leerla.
        }
    }

    // ---------------------------------------------------------------- Selección de texto

    /// <summary>
    /// Actualiza la selección entre dos puntos relativos de la vista rotada. Si hay una solicitud en curso,
    /// solo se guarda la última y se envía al terminar (no se acumulan peticiones al arrastrar).
    /// </summary>
    public async void UpdateSelection(PageViewModel page, double u1, double v1, double u2, double v2)
    {
        var (x1, y1) = PageViewModel.Unrotate(Math.Clamp(u1, 0, 1), Math.Clamp(v1, 0, 1), _rotation);
        var (x2, y2) = PageViewModel.Unrotate(Math.Clamp(u2, 0, 1), Math.Clamp(v2, 0, 1), _rotation);
        _pendingSelection = (page, x1, y1, x2, y2);
        if (_selecting) return;
        _selecting = true;
        try
        {
            while (_pendingSelection is { } req)
            {
                _pendingSelection = null;
                if (_client is not { IsFaulted: false } client) return;
                var sel = await client.SelectTextAsync(new SelectTextRequest(req.Page.Index,
                    (float)req.X1, (float)req.Y1, (float)req.X2, (float)req.Y2), _lifetime.Token);
                if (_selectionPage is not null && _selectionPage != req.Page) ClearSelection();
                _selectionPage = req.Page;
                _selectionPoints = sel.Rects.Length > 0 ? (req.Page, req.X1, req.Y1, req.X2, req.Y2) : null;
                req.Page.SelectionHits = sel.Rects;
                req.Page.RefreshSelection(_rotation);
                SelectedText = sel.Text;
            }
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            _selecting = false;
        }
    }

    /// <summary>Hay un cálculo de selección en curso o pendiente.</summary>
    public bool IsSelecting => _selecting || _pendingSelection is not null;

    public void ClearSelection()
    {
        if (_selectionPage is { } p)
        {
            p.SelectionHits = null;
            p.SelectionRects.Clear();
        }
        _selectionPage = null;
        _selectionPoints = null;
        SelectedText = string.Empty;
    }

    // ---------------------------------------------------------------- Comentarios

    /// <summary>Carga los campos del formulario (al abrir la pestaña «Formulario»).</summary>
    public async Task LoadFormFieldsAsync()
    {
        if (_client is not { IsFaulted: false } client) return;
        if (FormKind == FormKind.None)
        {
            FormStatus = L.T("Este documento no tiene formulario.");
            return;
        }
        try
        {
            var list = await client.ListFormFieldsAsync(_lifetime.Token);
            FormFields.Clear();
            var widgets = list.Items.Where(f => f.Type != FormFieldType.PushButton).ToList();
            foreach (var group in widgets.GroupBy(f => f.Type == FormFieldType.RadioButton ? "radio:" + f.Name : $"w:{f.PageIndex}:{f.Index}"))
            {
                var all = group.ToList();
                FormFields.Add(new FormFieldEntry(all[0], all, CanFillForms));
            }
            FormFieldsLoaded = true;
            FormStatus = FormFields.Count == 0
                ? FormKind == FormKind.Xfa
                    ? L.T("Este es un formulario dinámico (XFA). THOR PDF no puede rellenarlo: su motor se compila sin XFA por seguridad.")
                    : L.T("No se encontraron campos para rellenar.")
                : (CanFillForms ? "" : L.T("El autor de este PDF no permite rellenar el formulario. ")) +
                  L.F($"{FormFields.Count} campos. Los cambios se guardan con Ctrl+S.") + (list.Truncated ? L.T(" (Se muestran los primeros.)") : "");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or ObjectDisposedException)
        {
            FormStatus = L.T("No se pudo leer el formulario.");
        }
    }

    // ---------------------------------------------------------------- Ocultación permanente (redacción)

    private readonly List<PageViewModel> _redactionOrder = [];

    public int RedactionCount => Pages.Sum(p => p.RedactionHits.Count);

    /// <summary>Marca una zona (en 0..1 de la vista) para ocultar.</summary>
    public void AddRedaction(PageViewModel page, double u1, double v1, double u2, double v2)
    {
        var (ax, ay) = PageViewModel.Unrotate(Math.Clamp(u1, 0, 1), Math.Clamp(v1, 0, 1), _rotation);
        var (bx, by) = PageViewModel.Unrotate(Math.Clamp(u2, 0, 1), Math.Clamp(v2, 0, 1), _rotation);
        AddRedactionHit(page, new HitRect(0, (float)Math.Min(ax, bx), (float)Math.Min(ay, by), (float)Math.Abs(bx - ax), (float)Math.Abs(by - ay)));
    }

    /// <summary>Marca para ocultar las líneas del texto seleccionado (con un pequeño margen).</summary>
    public int AddRedactionFromSelection()
    {
        int added = 0;
        foreach (var page in Pages)
        {
            if (page.SelectionHits is not { Length: > 0 } hits) continue;
            foreach (var r in hits)
            {
                const float Pad = 0.002f;
                AddRedactionHit(page, new HitRect(0, Math.Max(0, r.X - Pad), Math.Max(0, r.Y - Pad),
                    Math.Min(1 - Math.Max(0, r.X - Pad), r.Width + 2 * Pad), Math.Min(1 - Math.Max(0, r.Y - Pad), r.Height + 2 * Pad)));
                added++;
            }
        }
        if (added > 0) ClearSelection();
        return added;
    }

    private void AddRedactionHit(PageViewModel page, HitRect hit)
    {
        if (hit.Width < 0.002f || hit.Height < 0.002f || RedactionCount >= Limits.MaxRedactAreas) return;
        page.RedactionHits.Add(hit);
        _redactionOrder.Add(page);
        page.RefreshRedactions(_rotation);
        OnPropertyChanged(nameof(RedactionCount));
    }

    public bool UndoLastRedaction()
    {
        if (_redactionOrder.Count == 0) return false;
        var page = _redactionOrder[^1];
        _redactionOrder.RemoveAt(_redactionOrder.Count - 1);
        if (page.RedactionHits.Count > 0) page.RedactionHits.RemoveAt(page.RedactionHits.Count - 1);
        page.RefreshRedactions(_rotation);
        OnPropertyChanged(nameof(RedactionCount));
        return true;
    }

    public void ClearRedactions()
    {
        foreach (var page in Pages)
        {
            page.RedactionHits.Clear();
            page.RedactionRects.Clear();
        }
        _redactionOrder.Clear();
        OnPropertyChanged(nameof(RedactionCount));
    }

    public RedactRequest BuildRedactRequest() => new([.. Pages.SelectMany(p => p.RedactionHits.Select(h =>
        new RedactArea(p.Index, h.X, h.Y, Math.Min(1, h.X + h.Width), Math.Min(1, h.Y + h.Height))))]);

    /// <summary>Los campos ya se leyeron (para rellenarlos con clic en la página).</summary>
    public bool FormFieldsLoaded { get; private set; }

    /// <summary>El contenido cambió (OCR, campos nuevos): el formulario se vuelve a leer.</summary>
    private void ResetFormFields()
    {
        FormFieldsLoaded = false;
        FormFields.Clear();
        FormStatus = "";
    }

    private Task? _formLoad;

    /// <summary>Lee los campos una sola vez, en segundo plano, la primera vez que hacen falta sobre la página.</summary>
    public void EnsureFormFields()
    {
        if (FormKind != FormKind.AcroForm || FormFieldsLoaded || _formLoad is { IsCompleted: false }) return;
        _formLoad = LoadFormFieldsAsync();
    }

    /// <summary>Campo (y control, para botones de opción) en un punto de la página sin girar (0..1).</summary>
    public (FormFieldEntry Entry, int Widget)? FormFieldAt(int pageIndex, double u, double v)
    {
        if (!FormFieldsLoaded) return null;
        foreach (var entry in FormFields)
        {
            for (int i = 0; i < entry.Widgets.Count; i++)
            {
                var w = entry.Widgets[i];
                var b = w.Bounds;
                if (w.PageIndex == pageIndex && u >= b.X && u <= b.X + b.Width && v >= b.Y && v <= b.Y + b.Height) return (entry, i);
            }
        }
        return null;
    }

    /// <summary>Envía al motor el valor que el usuario puso en el panel.</summary>
    public async Task SetFormFieldAsync(FormFieldEntry entry, FormFieldAction action)
    {
        if (_client is not { } client) return;
        FormFieldInfo target = entry.Info;
        var request = action switch
        {
            FormFieldAction.SetText => new SetFormFieldRequest(target.PageIndex, target.Index, action, entry.Text, false, -1),
            FormFieldAction.SetChecked => new SetFormFieldRequest(target.PageIndex, target.Index, action, "", entry.Checked, -1),
            _ when entry.Info.Type == FormFieldType.RadioButton && entry.SelectedIndex >= 0 && entry.SelectedIndex < entry.Widgets.Count =>
                new SetFormFieldRequest((target = entry.Widgets[entry.SelectedIndex]).PageIndex, target.Index, FormFieldAction.SetChecked, "", true, -1),
            _ => new SetFormFieldRequest(target.PageIndex, target.Index, FormFieldAction.SelectOption, "", false, entry.SelectedIndex),
        };
        try
        {
            await client.SetFormFieldAsync(request, _lifetime.Token);
        }
        catch (EngineFaultedException)
        {
            _fieldsToRepeat[(request.PageIndex, request.Index)] = request; // el motor cayó antes: se repite al reabrir
            throw;
        }
        catch (EngineErrorException ex) when (action == FormFieldAction.SetText && ex.Code == WorkerErrorCode.InvalidRequest)
        {
            await KeepAcceptedTextAsync(client, entry, request);
            throw;
        }
        if (action == FormFieldAction.SetText) entry.Info = entry.Info with { Value = entry.Text };
        _unsavedAnnotations++;
        UnsavedChanged();
        if (target.PageIndex < Pages.Count) RefreshPage(Pages[target.PageIndex]);
    }

    /// <summary>Valores que se dieron justo cuando el motor cayó (o ya caído): el documento todavía no los tiene.</summary>
    private readonly Dictionary<(int Page, int Index), SetFormFieldRequest> _fieldsToRepeat = [];

    /// <summary>
    /// El campo no aceptó todo el texto, pero pudo quedar con una parte (largo máximo): eso también es un cambio sin guardar, y
    /// la lista tiene que mostrar lo que quedó.
    /// </summary>
    private async Task KeepAcceptedTextAsync(RenderClient client, FormFieldEntry entry, SetFormFieldRequest request)
    {
        try
        {
            var list = await client.ListFormFieldsAsync(_lifetime.Token);
            if (list.Items.FirstOrDefault(f => f.PageIndex == request.PageIndex && f.Index == request.Index) is not { } now || now.Value == entry.Info.Value) return;
            await client.SetFormFieldAsync(request with { Text = now.Value }, _lifetime.Token); // el mismo valor: así queda anotado
            entry.Info = entry.Info with { Value = now.Value };
            entry.Text = now.Value;
            _unsavedAnnotations++;
            UnsavedChanged();
            if (request.PageIndex < Pages.Count) RefreshPage(Pages[request.PageIndex]);
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException)
        {
            // Se informa el error original.
        }
    }

    /// <summary>Con el motor nuevo: vuelve a dar los valores que no llegaron a aplicarse y lee otra vez el formulario.</summary>
    private async Task RepeatFieldsAsync(RenderClient client)
    {
        // También lo escrito en un campo del que todavía no se había salido.
        foreach (var entry in FormFields.Where(f => f.IsText && f.IsEditable && f.Text != f.Info.Value))
        {
            _fieldsToRepeat.TryAdd((entry.Info.PageIndex, entry.Info.Index),
                new SetFormFieldRequest(entry.Info.PageIndex, entry.Info.Index, FormFieldAction.SetText, entry.Text, false, -1));
        }
        var requests = _fieldsToRepeat.Values.ToList();
        _fieldsToRepeat.Clear(); // si uno de ellos es el que detiene al motor, no se insiste
        foreach (var request in requests)
        {
            try
            {
                await client.SetFormFieldAsync(request, _lifetime.Token);
                _unsavedAnnotations++;
                if (request.PageIndex < Pages.Count) RefreshPage(Pages[request.PageIndex]);
            }
            catch (EngineErrorException)
            {
                // El campo no lo acepta: queda como estaba.
            }
            catch (Exception ex) when (ex is EngineFaultedException or OperationCanceledException)
            {
                return;
            }
        }
        if (requests.Count > 0) UnsavedChanged();
        if (FormFieldsLoaded) await LoadFormFieldsAsync();
    }

    // Comentarios por página, para moverlos y ajustarlos sobre la página (se cargan al pasar el ratón).
    private readonly Dictionary<int, AnnotationInfo[]> _pageAnnotations = [];
    private readonly HashSet<int> _pageAnnotationsLoading = [];

    /// <summary>Comentarios de la página si ya están cargados; si no, empieza a cargarlos y devuelve null.</summary>
    public AnnotationInfo[]? PageAnnotations(PageViewModel page)
    {
        if (_pageAnnotations.TryGetValue(page.Index, out var cached)) return cached;
        if (_client is { IsFaulted: false } client && _pageAnnotationsLoading.Add(page.Index)) _ = LoadPageAnnotationsAsync(client, page.Index);
        return null;
    }

    private async Task LoadPageAnnotationsAsync(RenderClient client, int index)
    {
        try
        {
            var list = await client.ListPageAnnotationsAsync(index, _lifetime.Token);
            _pageAnnotations[index] = list.Items;
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            _pageAnnotationsLoading.Remove(index);
        }
    }

    public async Task MoveAnnotationAsync(PageViewModel page, AnnotationInfo info, double u1, double v1, double u2, double v2)
    {
        if (_client is not { } client) return;
        var (ax, ay) = PageViewModel.Unrotate(Math.Clamp(u1, 0, 1), Math.Clamp(v1, 0, 1), _rotation);
        var (bx, by) = PageViewModel.Unrotate(Math.Clamp(u2, 0, 1), Math.Clamp(v2, 0, 1), _rotation);
        await client.MoveAnnotationAsync(new MoveAnnotationRequest(page.Index, info.Index, info.Subtype,
            (float)Math.Min(ax, bx), (float)Math.Min(ay, by), (float)Math.Max(ax, bx), (float)Math.Max(ay, by)), _lifetime.Token);
        AnnotationAdded(page);
    }

    /// <summary>Carga la lista de comentarios de todo el documento (al abrir el panel y tras cada cambio).</summary>
    public async Task LoadCommentsAsync()
    {
        _commentsPanelOpen = true;
        if (_client is not { IsFaulted: false } client) return;
        try
        {
            var list = await client.ListAnnotationsAsync(_lifetime.Token);
            Comments.Clear();
            foreach (var item in list.Items) Comments.Add(new CommentEntry(item));
            CommentsStatus = list.Items.Length == 0 ? L.T("Este documento no tiene comentarios.")
                : list.Truncated ? L.F($"Se muestran los primeros {list.Items.Length} comentarios.")
                : L.F($"{list.Items.Length} comentarios.");
        }
        catch (Exception ex) when (ex is EngineErrorException or EngineFaultedException or OperationCanceledException or ObjectDisposedException)
        {
            CommentsStatus = L.T("No se pudo leer la lista de comentarios.");
        }
    }

    public async Task DeleteCommentAsync(CommentEntry entry)
    {
        if (_client is not { } client) return;
        await client.DeleteAnnotationAsync(new DeleteAnnotationRequest(entry.Info.PageIndex, entry.Info.Index, entry.Info.Subtype), _lifetime.Token);
        _undoDepth = 0; // el motor vacía el historial: la numeración de los comentarios cambió
        _unsavedAnnotations++;
        UnsavedChanged();
        if (entry.Info.PageIndex < Pages.Count) RefreshPage(Pages[entry.Info.PageIndex]);
        await LoadCommentsAsync();
    }

    public async Task AddInkAsync(PageViewModel page, IReadOnlyList<(double U, double V)> points, uint rgb, float width)
    {
        if (_client is not { } client || points.Count < 2) return;
        var stroke = points.Take(Limits.MaxInkPoints).Select(p =>
        {
            var (x, y) = PageViewModel.Unrotate(Math.Clamp(p.U, 0, 1), Math.Clamp(p.V, 0, 1), _rotation);
            return new RelPoint((float)x, (float)y);
        }).ToArray();
        await client.AddInkAsync(new AddInkRequest(page.Index, rgb, width, [stroke]), _lifetime.Token);
        AnnotationAdded(page);
    }

    public async Task AddShapeAsync(PageViewModel page, ShapeKind kind, double u1, double v1, double u2, double v2, uint rgb, float width)
    {
        if (_client is not { } client) return;
        var (x1, y1) = PageViewModel.Unrotate(Math.Clamp(u1, 0, 1), Math.Clamp(v1, 0, 1), _rotation);
        var (x2, y2) = PageViewModel.Unrotate(Math.Clamp(u2, 0, 1), Math.Clamp(v2, 0, 1), _rotation);
        await client.AddShapeAsync(new AddShapeRequest(page.Index, kind, rgb, width, (float)x1, (float)y1, (float)x2, (float)y2), _lifetime.Token);
        AnnotationAdded(page);
    }

    public async Task AddSignatureAsync(PageViewModel page, double u1, double v1, double u2, double v2,
        IReadOnlyList<List<System.Windows.Point>> strokes, uint rgb, float width)
    {
        if (_client is not { } client) return;
        var (ax, ay) = PageViewModel.Unrotate(Math.Clamp(u1, 0, 1), Math.Clamp(v1, 0, 1), _rotation);
        var (bx, by) = PageViewModel.Unrotate(Math.Clamp(u2, 0, 1), Math.Clamp(v2, 0, 1), _rotation);
        var request = new AddSignatureRequest(page.Index, rgb, width,
            (float)Math.Min(ax, bx), (float)Math.Min(ay, by), (float)Math.Max(ax, bx), (float)Math.Max(ay, by),
            [.. strokes.Take(Limits.MaxSignatureStrokes).Select(s => s.Select(p => new RelPoint((float)Math.Clamp(p.X, 0, 1), (float)Math.Clamp(p.Y, 0, 1))).ToArray())]);
        await client.AddSignatureAsync(request, _lifetime.Token);
        AnnotationAdded(page);
    }

    public async Task AddStampAsync(PageViewModel page, StampKind kind, double u, double v, uint rgb)
    {
        if (_client is not { } client) return;
        var (x, y) = PageViewModel.Unrotate(Math.Clamp(u, 0, 1), Math.Clamp(v, 0, 1), _rotation);
        await client.AddStampAsync(new AddStampRequest(page.Index, kind, rgb, (float)x, (float)y, L.IsTranslated), _lifetime.Token);
        AnnotationAdded(page);
    }

    /// <summary>Hay texto seleccionado que se puede marcar.</summary>
    public bool HasMarkableSelection => _selectionPoints is not null && !IsSelecting;

    public async Task AddMarkupAsync(MarkupKind kind, uint rgb)
    {
        if (_client is not { } client || _selectionPoints is not { } sel) return;
        await client.AddMarkupAsync(new AddMarkupRequest(sel.Page.Index, kind, rgb,
            (float)sel.X1, (float)sel.Y1, (float)sel.X2, (float)sel.Y2), _lifetime.Token);
        ClearSelection();
        AnnotationAdded(sel.Page);
    }

    /// <summary>Nota en el punto (u, v) relativo de la página tal como se ve (con giro de vista).</summary>
    public async Task AddNoteAsync(PageViewModel page, double u, double v, string text, uint rgb)
    {
        if (_client is not { } client) return;
        var (x, y) = PageViewModel.Unrotate(Math.Clamp(u, 0, 1), Math.Clamp(v, 0, 1), _rotation);
        await client.AddNoteAsync(new AddNoteRequest(page.Index, (float)x, (float)y, rgb, text), _lifetime.Token);
        AnnotationAdded(page);
    }

    /// <summary>Cuadro de texto: el ancho por defecto es un 40 % de la página, sin pasarse del borde derecho.</summary>
    /// <summary>
    /// Cambia el texto de un cuadro ya puesto: se agrega el nuevo en la misma esquina y con el mismo ancho, y luego se
    /// quita el anterior (agregar primero conserva la numeración del que se quita).
    /// </summary>
    public async Task ReplaceFreeTextAsync(PageViewModel page, AnnotationInfo old, string text, float fontSize, uint rgb)
    {
        if (_client is not { } client || old.Subtype != 3) return;
        float width = Math.Clamp(old.Bounds.Width, 0.05f, 1f - Math.Clamp(old.Bounds.X, 0f, 0.95f));
        await client.AddFreeTextAsync(new AddFreeTextRequest(page.Index, Math.Clamp(old.Bounds.X, 0f, 0.98f), Math.Clamp(old.Bounds.Y, 0f, 0.98f),
            Math.Max(0.02f, width), fontSize, rgb, text), _lifetime.Token);
        await client.DeleteAnnotationAsync(new DeleteAnnotationRequest(page.Index, old.Index, old.Subtype), _lifetime.Token);
        _undoDepth = 0; // al quitar un comentario el motor vacía el historial de deshacer
        _unsavedAnnotations++;
        UnsavedChanged();
        RefreshPage(page);
        await LoadCommentsAsync();
    }

    public async Task AddFreeTextAsync(PageViewModel page, double u, double v, string text, float fontSize, uint rgb)
    {
        if (_client is not { } client) return;
        var (x, y) = PageViewModel.Unrotate(Math.Clamp(u, 0, 0.98), Math.Clamp(v, 0, 0.98), _rotation);
        // Con la vista girada el ancho se mide sobre la página sin girar: se usa el mismo 40 % por simplicidad.
        double width = _rotation % 4 == 0 ? Math.Clamp(0.98 - x, 0.05, 0.4) : 0.4;
        await client.AddFreeTextAsync(new AddFreeTextRequest(page.Index, (float)x, (float)y, (float)width, fontSize, rgb, text), _lifetime.Token);
        AnnotationAdded(page);
    }

    public async Task UndoAnnotationAsync()
    {
        if (_client is not { } client || _undoDepth == 0) return;
        int index = await client.UndoAnnotationAsync(_lifetime.Token);
        _undoDepth--;
        _unsavedAnnotations = Math.Max(0, _unsavedAnnotations - 1);
        UnsavedChanged();
        if (index >= 0 && index < Pages.Count) RefreshPage(Pages[index]);
        if (_commentsPanelOpen) _ = LoadCommentsAsync();
    }

    public async Task<byte[]> SaveWithChangesAsync()
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        return await client.SaveWithChangesAsync(_lifetime.Token);
    }

    /// <summary>Los comentarios ya quedaron guardados en un archivo: dejan de contar como pendientes.</summary>
    public void MarkSaved(string? savedTo = null)
    {
        // Lo que tiene el motor ahora es exactamente el archivo guardado: la pestaña puede volver a dormirse con él.
        if (savedTo is not null)
        {
            try
            {
                KeepSource(new FileStream(savedTo, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.None));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _contentIsSource = false;
            }
        }
        _unsavedAnnotations = 0;
        _recoveryLostHidden = false;
        _undoDepth = 0; // lo guardado ya no se deshace desde aquí
        UnsavedChanged();
    }

    private void AnnotationAdded(PageViewModel page)
    {
        _undoDepth = Math.Min(_undoDepth + 1, 200); // el motor guarda las últimas 200 operaciones
        _unsavedAnnotations++;
        UnsavedChanged();
        RefreshPage(page);
        if (_commentsPanelOpen) _ = LoadCommentsAsync();
    }

    /// <summary>Vuelve a dibujar una página (y su miniatura) tras cambiar su contenido.</summary>
    private void RefreshPage(PageViewModel page)
    {
        _pageAnnotations.Remove(page.Index);
        RenderCache.Invalidate(this, page.Index);
        page.RenderedZoom = -1; // la imagen actual sigue visible hasta que llegue la nueva
        if (page.IsRealized) RequestRender(page);
        page.Thumb = null;
        if (page.IsThumbRealized) RequestThumbnail(page);
    }

    // ---------------------------------------------------------------- Zoom y rotación

    public void SetZoom(double zoom)
    {
        zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        if (Math.Abs(zoom - _zoom) < 0.001) return;
        Zoom = zoom;
        ClearImageCache();
        foreach (var p in Pages)
        {
            p.ApplyZoom(zoom, _rotation);
            if (p.IsRealized) RequestRender(p);
        }
    }

    /// <summary>
    /// Gira solo esta página en el documento abierto del motor. Queda como cambio pendiente (pestaña con «•»)
    /// y se guarda con Guardar, junto con los comentarios; no se crea ninguna copia.
    /// </summary>
    // ---------------------------------------------------------------- Editar texto

    private readonly Dictionary<int, TextBlockInfo[]> _textBlocks = [];
    private int _textUndoDepth;
    private int _textEditMark = -1;

    /// <summary>Se puede deshacer la última edición de texto si después no hubo otro cambio.</summary>
    public bool CanUndoTextEdit => _textUndoDepth > 0 && _textEditMark == _unsavedAnnotations;

    public async Task<TextBlockInfo[]> GetTextBlocksAsync(PageViewModel page)
    {
        if (_textBlocks.TryGetValue(page.Index, out var known)) return known;
        if (_client is not { IsFaulted: false } client) return [];
        var blocks = await client.GetTextBlocksAsync(page.Index, _lifetime.Token);
        _textBlocks[page.Index] = blocks;
        return blocks;
    }

    public async Task<TextEditResult> ReplaceTextAsync(PageViewModel page, TextBlockInfo block, string newText, bool pushBelow = true)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        // Fuente de Windows por si la del PDF no tiene alguna letra nueva (el motor aislado no puede leer archivos).
        bool needsFallback = block.MixedStyles || newText.Any(c => !char.IsWhiteSpace(c) && !block.Text.Contains(c, StringComparison.Ordinal));
        var (fallbackName, fallback) = needsFallback ? await LoadFallbackFontAsync(block.FontName, block.Bold, block.Italic) : ("", null);
        var result = await client.ReplaceTextBlockAsync(
            new ReplaceTextRequest(page.Index, block.Id, block.Text, newText, fallbackName, fallback, pushBelow), _lifetime.Token);
        _textBlocks.Remove(page.Index);
        _unsavedAnnotations++;
        _textUndoDepth = Math.Clamp(result.UndoDepth, 0, 30);
        _textEditMark = _unsavedAnnotations;
        UnsavedChanged();
        OnPropertyChanged(nameof(CanUndoTextEdit));
        RefreshPage(page);
        return result;
    }

    // Los cambios sin guardar conservan la fuente que se envió: que todos compartan la misma copia.
    private static readonly Dictionary<string, WeakReference<byte[]>> SharedFonts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Lee una fuente de Windows parecida (la ventana la lee: el motor aislado no tiene acceso a archivos).</summary>
    private async Task<(string Name, byte[]? Data)> LoadFallbackFontAsync(string fontName, bool bold, bool italic)
    {
        try
        {
            foreach (var (name, file) in ThorPdf.Core.Pdf.FontFallback.Candidates(fontName, bold, italic))
            {
                string path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file);
                if (!System.IO.File.Exists(path) || new System.IO.FileInfo(path).Length > Limits.MaxFontBytes) continue;
                if (SharedFonts.TryGetValue(path, out var shared) && shared.TryGetTarget(out byte[]? known)) return (name, known);
                byte[] data = await System.IO.File.ReadAllBytesAsync(path, _lifetime.Token);
                SharedFonts[path] = new WeakReference<byte[]>(data);
                return (name, data);
            }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // sin fuente de respaldo: el motor avisará si hace falta
        }
        return ("", null);
    }

    /// <summary>Mueve un párrafo a (x, y) (relativos); lo de abajo se corre si quedaría encimado.</summary>
    public async Task<PlaceResult> MoveTextAsync(PageViewModel page, TextBlockInfo block, float x, float y, bool pushBelow)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        var result = await client.MoveTextBlockAsync(new MoveTextRequest(page.Index, block.Id, block.Text, x, y, pushBelow), _lifetime.Token);
        AfterPageEdit(page, result.UndoDepth);
        return result;
    }

    /// <summary>Escribe texto nuevo con el estilo del párrafo <paramref name="style"/> (o Arial 11 negro si no hay).</summary>
    public async Task<PlaceResult> AddTextAsync(PageViewModel page, float x, float y, float w, string text, TextBlockInfo? style, bool pushBelow)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        bool needsFallback = style is null || style.MixedStyles || text.Any(c => !char.IsWhiteSpace(c) && !style.Text.Contains(c, StringComparison.Ordinal));
        var (fallbackName, fallback) = needsFallback
            ? await LoadFallbackFontAsync(style?.FontName ?? "Arial", style?.Bold ?? false, style?.Italic ?? false)
            : ("", null);
        var result = await client.AddTextAsync(new AddTextRequest(page.Index, x, y, w, text, style?.FontSize is > 4 and < 200 ? style.FontSize : 11,
            style?.Rgb ?? 0, style?.Id ?? -1, fallbackName, fallback, pushBelow), _lifetime.Token);
        AfterPageEdit(page, result.UndoDepth);
        return result;
    }

    public async Task<PlaceResult> AddImageAsync(PageViewModel page, float x, float y, float maxW, byte[] data, bool pushBelow)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        var result = await client.AddImageAsync(new AddImageRequest(page.Index, x, y, maxW, data, pushBelow), _lifetime.Token);
        AfterPageEdit(page, result.UndoDepth);
        return result;
    }

    // ---------------------------------------------------------------- Mover imágenes

    public async Task<PageImageInfo[]> GetImagesAsync(PageViewModel page)
    {
        if (_client is not { IsFaulted: false } client) return [];
        return await client.GetImagesAsync(page.Index, _lifetime.Token);
    }

    /// <summary>Mueve una imagen (cambio pendiente; se deshace con Ctrl+Z como las ediciones de texto).</summary>
    public async Task<PlaceResult> MoveImageAsync(PageViewModel page, PageImageInfo image, float x, float y, float w, float h, bool pushBelow)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        var result = await client.MoveImageAsync(new MoveImageRequest(page.Index, image.Id, image, x, y, w, h, pushBelow), _lifetime.Token);
        AfterPageEdit(page, result.UndoDepth);
        return result;
    }

    public async Task<bool> DeleteImageAsync(PageViewModel page, PageImageInfo image)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        int depth = await client.DeleteImageAsync(page.Index, image, _lifetime.Token);
        AfterPageEdit(page, depth);
        return depth > 0;
    }

    public async Task<bool> ReplaceImageAsync(PageViewModel page, PageImageInfo image, byte[] data)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        int depth = await client.ReplaceImageAsync(new ReplaceImageRequest(page.Index, image.Id, image, data), _lifetime.Token);
        AfterPageEdit(page, depth);
        return depth > 0;
    }

    private void AfterPageEdit(PageViewModel page, int undoDepth)
    {
        _textBlocks.Remove(page.Index);
        _unsavedAnnotations++;
        _textUndoDepth = Math.Clamp(undoDepth, 0, 30); // el motor dice cuántos pasos se pueden deshacer
        _textEditMark = _unsavedAnnotations;
        UnsavedChanged();
        OnPropertyChanged(nameof(CanUndoTextEdit));
        RefreshPage(page);
    }

    public async Task UndoTextEditAsync()
    {
        if (_client is not { } client || !CanUndoTextEdit) return;
        _ = await client.UndoTextEditAsync(_lifetime.Token);
        // El motor deshizo el paso en la misma página (sin volver a abrir el documento): las páginas se conservan y
        // solo se vuelven a dibujar. Así no se pierden los párrafos marcados ni el resto del estado de la pestaña.
        _textBlocks.Clear();
        foreach (var page in Pages) RefreshPage(page);
        _textUndoDepth--;
        _unsavedAnnotations = Math.Max(0, _unsavedAnnotations - 1);
        _textEditMark = _unsavedAnnotations;
        UnsavedChanged();
        OnPropertyChanged(nameof(CanUndoTextEdit));
    }

    public async Task RotatePageAsync(PageViewModel page, int quarterTurns)
    {
        if (_client is not { } client) throw new InvalidOperationException(L.T("Documento cerrado."));
        var size = await client.RotatePageAsync(new RotatePageRequest(page.Index, quarterTurns), _lifetime.Token);
        _textUndoDepth = 0; // el motor olvida el historial de Editar al girar
        OnPropertyChanged(nameof(CanUndoTextEdit));
        RenderCache.Invalidate(this, page.Index);
        if (_selectionPoints is { } sel && sel.Page == page) _selectionPoints = null;
        page.ReplaceSize(size.WidthPt, size.HeightPt);
        page.ApplyZoom(_zoom, _rotation);
        _unsavedAnnotations++;
        UnsavedChanged();
        if (page.IsRealized) RequestRender(page);
        if (page.IsThumbRealized) RequestThumbnail(page);
    }

    public void Rotate(int quarterTurns)
    {
        _rotation = ((_rotation + quarterTurns) % 4 + 4) % 4;
        ClearImageCache();
        OnPropertyChanged(nameof(Rotation));
        int current = _matches.Count > 0 && _currentMatch >= 0 ? _matches[_currentMatch].Match : -1;
        int currentPage = _matches.Count > 0 && _currentMatch >= 0 ? _matches[_currentMatch].Page : -1;
        foreach (var p in Pages)
        {
            p.ApplyZoom(_zoom, _rotation);
            p.Thumb = null;
            if (p.SearchHits is not null) p.RefreshHighlights(_rotation, p.Index == currentPage ? current : -1);
            if (p.SelectionHits is not null) p.RefreshSelection(_rotation);
            if (p.RedactionHits.Count > 0) p.RefreshRedactions(_rotation);
            if (p.RawLinks is not null) p.RefreshLinks(_rotation);
            if (p.IsRealized) RequestRender(p);
            if (p.IsThumbRealized) RequestThumbnail(p);
        }
    }

    public double NextZoomStep(bool larger)
    {
        // Enumerable.Reverse explícito: en C# 14 array.Reverse() se resuelve a la versión de Span, que no devuelve nada.
        IEnumerable<double> steps = larger ? ZoomSteps : Enumerable.Reverse(ZoomSteps);
        foreach (double step in steps)
        {
            if (larger ? step > _zoom + 0.001 : step < _zoom - 0.001) return step;
        }
        return _zoom;
    }

    // ---------------------------------------------------------------- Render de páginas y miniaturas

    /// <summary>Aspecto de las páginas en pantalla, igual para todos los documentos (Preferencias). No cambia el PDF.</summary>
    public static ReadingMode Reading { get; set; }

    /// <summary>Cambió el modo de lectura: las páginas y miniaturas visibles se dibujan de nuevo; lo guardado ya no sirve.</summary>
    public void RefreshReading()
    {
        ClearImageCache();
        foreach (var p in Pages)
        {
            if (p.IsRealized) RequestRender(p); // la imagen anterior sigue a la vista hasta que llega la nueva
            else p.Image = null;
            if (p.Thumb is null) continue;
            if (!p.IsThumbRealized || _client is null) p.Thumb = null;
            else if (!p.IsThumbRendering) _ = ThumbnailAsync(p);
        }
    }

    /// <summary>Pide la imagen de una página si falta o si cambió el zoom o la rotación. No bloquea la interfaz.</summary>
    public void RequestRender(PageViewModel page)
    {
        if (_client is null || page.IsRendering || IsCurrentImage(page)) return;
        if (page.Image is null && TakeFromCache(page)) return;
        _ = RenderLoopAsync(page);
    }

    /// <summary>La página salió de pantalla: su imagen pasa a la caché (si sigue vigente) en vez de descartarse.</summary>
    public void ReleaseImage(PageViewModel page)
    {
        if (page.Image is BitmapSource image && IsCurrentImage(page))
        {
            RenderCache.Put(this, false, page.Index, page.RenderedZoom, page.RenderedRotation, image);
        }
        page.Image = null;
    }

    /// <summary>La miniatura salió de pantalla: pasa a la caché (pequeña) para volver a mostrarla sin dibujarla otra vez.</summary>
    public void ReleaseThumb(PageViewModel page)
    {
        if (page.Thumb is BitmapSource thumb && page.ThumbRotation == _rotation)
        {
            RenderCache.Put(this, true, page.Index, 0, _rotation, thumb);
        }
        page.Thumb = null;
    }

    private bool TakeFromCache(PageViewModel page)
    {
        if (RenderCache.Take(this, false, page.Index, _zoom, _rotation) is not { } image) return false;
        page.Image = image;
        page.RenderedZoom = _zoom;
        page.RenderedRotation = _rotation;
        page.RenderedMode = Reading;
        return true;
    }

    private void ClearImageCache() => RenderCache.Invalidate(this);

    private bool IsCurrentImage(PageViewModel page) =>
        page.Image is not null && Math.Abs(page.RenderedZoom - _zoom) < 0.001 && page.RenderedRotation == _rotation && page.RenderedMode == Reading;

    private async Task RenderLoopAsync(PageViewModel page)
    {
        page.IsRendering = true;
        Interlocked.Increment(ref _pendingMainRenders);
        try
        {
            while (page.IsRealized && !IsCurrentImage(page))
            {
                await _renderGate.WaitAsync(_lifetime.Token);
                try
                {
                    // La comprobación se repite tras esperar el turno: la página pudo salir de pantalla.
                    if (!page.IsRealized || _client is not { IsFaulted: false } client) break;
                    double zoom = _zoom;
                    int rotation = _rotation;
                    var mode = Reading;
                    var (w, h) = PixelSize(page, page.WidthPt * 96.0 / 72.0 * zoom * DpiScale, page.HeightPt * 96.0 / 72.0 * zoom * DpiScale);
                    var timer = Stopwatch.StartNew();
                    LastRender = DateTime.UtcNow;
                    var bitmap = await client.RenderAsync(new RenderPageRequest(page.Index, w, h, rotation, mode), _lifetime.Token);
                    var image = ToBitmapSource(bitmap);
                    if (!page.IsRealized)
                    {
                        // La página salió de pantalla mientras se dibujaba (por ejemplo, al saltar lejos): la imagen
                        // va a la caché limitada. Antes quedaba colgada de la página y nunca se soltaba.
                        if (mode == Reading) RenderCache.Put(this, false, page.Index, zoom, rotation, image);
                        break;
                    }
                    page.Image = image;
                    page.RenderedZoom = zoom;
                    page.RenderedRotation = rotation;
                    page.RenderedMode = mode;
                    page.Error = null;
                    RenderCount++;
                    _totalRenderMs += timer.Elapsed.TotalMilliseconds;
                    if (!_firstPageReported)
                    {
                        _firstPageReported = true;
                        FirstPageRendered?.Invoke(_sinceLoad.ElapsedMilliseconds, bitmap.Width, bitmap.Height);
                    }
                }
                finally
                {
                    _renderGate.Release();
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // Documento cerrado mientras se dibujaba.
        }
        catch (EngineErrorException ex)
        {
            page.Error = ex.Message;
        }
        catch (EngineFaultedException ex)
        {
            MarkEngineStopped(ex.Message);
        }
        finally
        {
            page.IsRendering = false;
            Interlocked.Decrement(ref _pendingMainRenders);
        }
    }

    public void RequestThumbnail(PageViewModel page)
    {
        if (_client is null || page.IsThumbRendering || page.Thumb is not null) return;
        if (RenderCache.Take(this, true, page.Index, 0, _rotation) is { } cached)
        {
            page.Thumb = cached;
            page.ThumbRotation = _rotation;
            return;
        }
        _ = ThumbnailAsync(page);
    }

    private async Task ThumbnailAsync(PageViewModel page)
    {
        page.IsThumbRendering = true;
        bool again = false;
        try
        {
            // Ceder el paso a las páginas visibles: las miniaturas esperan a que no haya páginas pendientes.
            while (Volatile.Read(ref _pendingMainRenders) > 0)
            {
                await Task.Delay(40, _lifetime.Token);
                if (!page.IsThumbRealized) return;
            }
            await _renderGate.WaitAsync(_lifetime.Token);
            try
            {
                if (!page.IsThumbRealized || _client is not { IsFaulted: false } client) return;
                double s = PageViewModel.ThumbBox * DpiScale / Math.Max(page.WidthPt, page.HeightPt);
                var (w, h) = PixelSize(page, page.WidthPt * s, page.HeightPt * s);
                var mode = Reading;
                var bitmap = await client.RenderAsync(new RenderPageRequest(page.Index, w, h, _rotation, mode), _lifetime.Token);
                var thumb = ToBitmapSource(bitmap);
                if (mode != Reading)
                {
                    again = true; // cambió el modo de lectura mientras se dibujaba
                    return;
                }
                if (!page.IsThumbRealized)
                {
                    RenderCache.Put(this, true, page.Index, 0, _rotation, thumb); // ya no se ve: a la caché, no colgada de la página
                    return;
                }
                page.Thumb = thumb;
                page.ThumbRotation = _rotation;
            }
            finally
            {
                _renderGate.Release();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or EngineErrorException or EngineFaultedException)
        {
            // Una miniatura que falla no es crítica: la página principal informa del error.
        }
        finally
        {
            page.IsThumbRendering = false;
            if (again) _ = ThumbnailAsync(page);
        }
    }

    /// <summary>
    /// Miniatura sin girar para la ventana «Organizar páginas» (no toca las miniaturas del panel).
    /// Cede el paso a las páginas visibles. Devuelve null si el motor no puede dibujarla.
    /// </summary>
    public async Task<BitmapSource?> RenderOrganizerThumbAsync(int index, double box, CancellationToken ct)
    {
        if (index < 0 || index >= Pages.Count) return null;
        while (Volatile.Read(ref _pendingMainRenders) > 0) await Task.Delay(40, ct);
        await _renderGate.WaitAsync(ct);
        try
        {
            if (_client is not { IsFaulted: false } client) return null;
            var page = Pages[index];
            double s = box * DpiScale / Math.Max(page.WidthPt, page.HeightPt);
            var (w, h) = PixelSize(page, page.WidthPt * s, page.HeightPt * s);
            // Se usa el token de vida del documento: cancelar una solicitud en curso desincronizaría el canal.
            var bitmap = await client.RenderAsync(new RenderPageRequest(index, w, h, 0), _lifetime.Token);
            return ToBitmapSource(bitmap);
        }
        catch (EngineErrorException)
        {
            return null;
        }
        finally
        {
            _renderGate.Release();
        }
    }

    /// <summary>Miniatura de una página de otro PDF cargado para combinar o insertar.</summary>
    public async Task<BitmapSource?> RenderSourceThumbAsync(int source, int pageIndex, PageSize size, double box, CancellationToken ct)
    {
        while (Volatile.Read(ref _pendingMainRenders) > 0) await Task.Delay(40, ct);
        await _renderGate.WaitAsync(ct);
        try
        {
            if (_client is not { IsFaulted: false } client) return null;
            double s = box * DpiScale / Math.Max(size.WidthPt, size.HeightPt);
            int w = Math.Clamp((int)(size.WidthPt * s), 1, Limits.MaxBitmapDimension);
            int h = Math.Clamp((int)(size.HeightPt * s), 1, Limits.MaxBitmapDimension);
            var bitmap = await client.RenderSourcePageAsync(new SourceRenderRequest(source, new RenderPageRequest(pageIndex, w, h, 0)), _lifetime.Token);
            return ToBitmapSource(bitmap);
        }
        catch (EngineErrorException)
        {
            return null;
        }
        finally
        {
            _renderGate.Release();
        }
    }

    private BitmapSource ToBitmapSource(PageBitmap bitmap) => BitmapFactory.Create(bitmap, 96 * DpiScale, 96 * DpiScale);

    /// <summary>Tamaño en píxeles (sin rotar), reducido si excede los límites del motor.</summary>
    private static (int Width, int Height) PixelSize(PageViewModel page, double w, double h)
    {
        _ = page;
        double scale = 1.0;
        scale = Math.Min(scale, Limits.MaxBitmapDimension / Math.Max(w, h));
        scale = Math.Min(scale, Math.Sqrt(Limits.MaxBitmapPixels / (w * h)));
        return (Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
    }

    // ---------------------------------------------------------------- Búsqueda

    /// <summary>
    /// Busca página por página sin bloquear la interfaz. <paramref name="firstHit"/> se llama con la primera coincidencia.
    /// Cancelar una búsqueda no cancela la solicitud en curso al motor (eso desincronizaría el canal): se detiene entre páginas.
    /// </summary>
    public async Task SearchAsync(string query, bool matchCase, Action firstHit)
    {
        ClearSearch();
        query = query.Trim();
        if (query.Length == 0 || _client is null) return;
        if (query.Length > Limits.MaxSearchQueryChars) query = query[..Limits.MaxSearchQueryChars];

        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _searchCts = cts;
        SearchQuery = query;
        SearchMatchCase = matchCase;

        _searching++;
        try
        {
            for (int i = 0; i < Pages.Count; i++)
            {
                if (cts.IsCancellationRequested) return;
                SearchStatus = L.F($"Buscando… página {i + 1} de {Pages.Count} · {_matches.Count} coincidencias");
                if (_client is not { IsFaulted: false } client) return;
                var hits = await client.SearchPageAsync(new SearchPageRequest(i, query, matchCase, false), _lifetime.Token);
                if (cts.IsCancellationRequested) return;
                if (hits.MatchCount == 0) continue;

                var page = Pages[i];
                page.SearchHits = hits.Rects;
                for (int m = 0; m < hits.MatchCount; m++) _matches.Add((i, m));
                page.RefreshHighlights(_rotation, -1);
                if (_currentMatch < 0)
                {
                    SetCurrentMatch(0);
                    firstHit();
                }
            }
            SearchStatus = _matches.Count == 0 ? L.T("Sin coincidencias") : L.F($"{_currentMatch + 1} de {_matches.Count}");
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
        }
        catch (EngineErrorException ex)
        {
            SearchStatus = L.T("Error en la búsqueda: ") + ex.Message;
        }
        catch (EngineFaultedException ex)
        {
            MarkEngineStopped(ex.Message);
        }
        finally
        {
            _searching--;
        }
    }

    /// <summary>Avanza o retrocede entre coincidencias. Devuelve la página (base 0) y la posición vertical relativa, o null.</summary>
    public (int Page, double Top)? NavigateMatch(int delta)
    {
        if (_matches.Count == 0) return null;
        SetCurrentMatch(((_currentMatch + delta) % _matches.Count + _matches.Count) % _matches.Count);
        if (_searchCts is null || _searchCts.IsCancellationRequested || !SearchStatus.StartsWith(L.T("Buscando"), StringComparison.Ordinal))
        {
            SearchStatus = L.F($"{_currentMatch + 1} de {_matches.Count}");
        }
        return CurrentMatchLocation();
    }

    public (int Page, double Top)? CurrentMatchLocation()
    {
        if (_currentMatch < 0 || _currentMatch >= _matches.Count) return null;
        var (page, match) = _matches[_currentMatch];
        return (page, Pages[page].MatchTop(match, _rotation));
    }

    private void SetCurrentMatch(int index)
    {
        if (_currentMatch >= 0 && _currentMatch < _matches.Count)
        {
            Pages[_matches[_currentMatch].Page].RefreshHighlights(_rotation, -1);
        }
        _currentMatch = index;
        var (page, match) = _matches[index];
        Pages[page].RefreshHighlights(_rotation, match);
    }

    public void ClearSearch()
    {
        _searchCts?.Cancel();
        _searchCts = null;
        _matches.Clear();
        _currentMatch = -1;
        SearchQuery = null;
        SearchStatus = "";
        foreach (var p in Pages)
        {
            if (p.SearchHits is null) continue;
            p.SearchHits = null;
            p.Highlights.Clear();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _searchCts?.Cancel();
        await _lifetime.CancelAsync();
        if (_client is { } client)
        {
            _client = null;
            await client.DisposeAsync();
        }
        ClearImageCache();
        Changes.Clear();
        _sourceFile?.Dispose();
        _sourceFile = null;
        foreach (var p in Pages)
        {
            p.Image = null;
            p.Thumb = null;
        }
        // _lifetime no se libera: tareas de render pendientes aún pueden consultar su token cancelado.
    }
}
