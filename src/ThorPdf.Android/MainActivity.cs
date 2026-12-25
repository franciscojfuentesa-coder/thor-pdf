using System.Text.Json;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Uri = Android.Net.Uri;

namespace ThorPdf.Movil;

/// <summary>
/// La ventana: la bienvenida y el visor. Al girar el teléfono o cambiar de tema no se rehace: se acomoda, y la lectura sigue en la misma línea.
/// </summary>
[Activity(Name = "thorpdf.MainActivity", Label = "THOR PDF", MainLauncher = true, Exported = true, Theme = "@style/Thor", WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.UiMode |
                           ConfigChanges.Density | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation)]
[IntentFilter([Intent.ActionView], Categories = [Intent.CategoryDefault], DataScheme = "content", DataMimeType = "application/pdf")]
public sealed class MainActivity : Activity
{
    private const int PickPdf = 1;

    private FrameLayout _root = null!;
    private PagesView _pages = null!;
    private LinearLayout _bar = null!, _home = null!;
    private TextView _title = null!, _pill = null!, _status = null!;
    private Button _open = null!;
    private OpenedPdf? _pdf;
    private Rect _insets = new();
    private bool _barsShown = true, _opening, _destroyed;
    private int _openCount;

    internal PagesView Pages => _pages;
    internal OpenedPdf? Pdf => _pdf;
    internal string Status => _status.Text ?? "";
    internal Dialog? Asking { get; private set; }

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        LoadLanguage();
        Palette.Follow(Resources!.Configuration);
        Build();
        if (Intent?.Data is { } uri && Intent.Action == Intent.ActionView) _ = OpenAsync(uri);
    }

    /// <summary>En inglés si el teléfono está en inglés; en cualquier otro idioma, español, como en Windows.</summary>
    private void LoadLanguage()
    {
        if (Resources!.Configuration!.Locales.Get(0)?.Language != "en")
        {
            L.Use(null);
            return;
        }
        var texts = new Dictionary<string, string>();
        foreach (string name in new[] { "en.json", "en-android.json" })
        {
            using var stream = Assets!.Open(name);
            using var json = JsonDocument.Parse(stream);
            foreach (var text in json.RootElement.EnumerateObject()) texts[text.Name] = text.Value.GetString()!;
        }
        L.Use(texts);
    }

    private int Dp(double value) => (int)Math.Round(value * Resources!.DisplayMetrics!.Density);

    // ---------------------------------------------------------------- Construcción

    private void Build()
    {
        _root = new FrameLayout(this);
        _pages = new PagesView(this) { Visibility = ViewStates.Gone };
        _pages.PageChanged += _ => ShowPage();
        _pages.Tapped += () => ShowBars(!_barsShown);
        _pages.Failed += ex => CloseWith(Explain(ex));
        _root.AddView(_pages, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _bar = new LinearLayout(this) { Visibility = ViewStates.Gone, Clickable = true };
        _bar.SetGravity(GravityFlags.CenterVertical);
        _title = new TextView(this) { Ellipsize = TextUtils.TruncateAt.Middle, TextSize = 17 };
        _title.SetSingleLine(true);
        _title.SetTypeface(Typeface.Create("sans-serif-medium", TypefaceStyle.Normal), TypefaceStyle.Normal);
        _bar.AddView(IconButton("‹", L.T("Cerrar el documento"), 30, _ => Close()), new LinearLayout.LayoutParams(Dp(48), Dp(48)));
        _bar.AddView(_title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        _bar.AddView(IconButton("⋮", L.T("Más opciones"), 24, ShowMenu), new LinearLayout.LayoutParams(Dp(48), Dp(48)));
        _root.AddView(_bar, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top));

        _pill = new TextView(this) { Visibility = ViewStates.Gone, TextSize = 15, Clickable = true, Focusable = true, Gravity = GravityFlags.Center };
        _pill.SetPadding(Dp(18), 0, Dp(18), 0);
        _pill.SetMinHeight(Dp(48));
        _pill.Click += (_, _) => AskPage();
        _root.AddView(_pill, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(48), GravityFlags.Bottom | GravityFlags.CenterHorizontal));

        BuildHome();
        SetContentView(_root);
        // Desde Android 15 el contenido ya llega siempre hasta los bordes.
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && !OperatingSystem.IsAndroidVersionAtLeast(35)) Window!.SetDecorFitsSystemWindows(false);
        BarIcons();
        _root.SetOnApplyWindowInsetsListener(new Insets(this));
        Recolor();
    }

    private void BuildHome()
    {
        _home = new LinearLayout(this) { Orientation = global::Android.Widget.Orientation.Vertical };
        _home.SetGravity(GravityFlags.Center);
        var logo = new ImageView(this);
        logo.SetImageResource(Resource.Drawable.logo);
        logo.ImportantForAccessibility = ImportantForAccessibility.No;
        _home.AddView(logo, new LinearLayout.LayoutParams(Dp(112), Dp(112)));
        _home.AddView(Text("THOR PDF", 28, "Thor.Text", bold: true), Wrap(12));
        _home.AddView(Text(L.T("Lector de PDF seguro, privado y solo local"), 16, "Thor.SubText"), Wrap(4));
        _open = new Button(this) { Text = L.T("Abrir un PDF"), TextSize = 16 };
        _open.SetAllCaps(false);
        _open.SetPadding(Dp(28), 0, Dp(28), 0);
        _open.Click += (_, _) => Pick();
        _home.AddView(_open, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(52)) { TopMargin = Dp(28) });
        _status = Text("", 15, "Thor.Text");
        _status.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        _home.AddView(_status, Wrap(16));
        _home.AddView(Text(L.T("Versión experimental. No usa internet ni pide permisos: solo ve los documentos que usted elige."), 13, "Thor.SubText"), Wrap(20));
        _root.AddView(_home, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        LinearLayout.LayoutParams Wrap(int top) => new(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(top) };
    }

    private TextView Text(string text, float size, string color, bool bold = false)
    {
        var view = new TextView(this) { Text = text, TextSize = size, Gravity = GravityFlags.Center, Tag = color };
        view.SetMaxWidth(Dp(420));
        if (bold) view.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        return view;
    }

    private Button IconButton(string glyph, string description, float size, Action<View> click)
    {
        var button = new Button(this, null, 0, global::Android.Resource.Style.WidgetDeviceDefaultButtonBorderless) { Text = glyph, TextSize = size, ContentDescription = description };
        button.SetPadding(0, 0, 0, 0);
        button.SetIncludeFontPadding(false);
        button.Click += (_, _) => click(button);
        return button;
    }

    private GradientDrawable Round(string color, double radius, string? border = null)
    {
        var shape = new GradientDrawable();
        shape.SetColor(Palette.Of(color));
        shape.SetCornerRadius(Dp(radius));
        if (border is not null) shape.SetStroke(Math.Max(1, Dp(1)), Palette.Of(border));
        return shape;
    }

    private void Recolor()
    {
        _root.SetBackgroundColor(Palette.Of("Thor.Base"));
        _bar.SetBackgroundColor(Palette.Of("Thor.Surface"));
        _bar.Elevation = _pill.Elevation = Dp(3);
        _title.SetTextColor(Palette.Of("Thor.Text"));
        for (int i = 0; i < _bar.ChildCount; i++) if (_bar.GetChildAt(i) is Button b) b.SetTextColor(Palette.Of("Thor.Text"));
        for (int i = 0; i < _home.ChildCount; i++) if (_home.GetChildAt(i) is TextView { Tag: { } color } t) t.SetTextColor(Palette.Of(color.ToString()!));
        _pill.Background = Round("Thor.Surface", 24, "Thor.Border");
        _pill.SetTextColor(Palette.Of("Thor.Text"));
        _open.Background = new RippleDrawable(ColorStateList.ValueOf(Color.Argb(60, 128, 128, 128)), Round("Thor.Accent", 26), null);
        _open.SetTextColor(Palette.Of("Thor.OnAccent"));
        _pages.Recolor();
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        Palette.Follow(newConfig);
        Recolor();
        BarIcons();
    }

    /// <summary>Íconos oscuros sobre fondo claro y al revés. Como la ventana no se rehace al cambiar el tema, se cambian a mano.</summary>
    private void BarIcons()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            const int Light = (int)(WindowInsetsControllerAppearance.LightStatusBars | WindowInsetsControllerAppearance.LightNavigationBars);
            Window?.InsetsController?.SetSystemBarsAppearance(Palette.Dark ? 0 : Light, Light);
            return;
        }
#pragma warning disable CA1422 // la única forma en Android 10; va todo junto porque reemplaza lo que hubiera
        Window!.DecorView.SystemUiFlags = SystemUiFlags.LayoutStable | SystemUiFlags.LayoutFullscreen | SystemUiFlags.LayoutHideNavigation |
            (Palette.Dark ? 0 : SystemUiFlags.LightStatusBar | SystemUiFlags.LightNavigationBar);
#pragma warning restore CA1422
    }

    /// <summary>El contenido llega hasta los bordes; los botones, no: ahí están la cámara y los gestos del sistema.</summary>
    private void Place(Rect insets)
    {
        _insets = insets;
        _bar.SetPadding(insets.Left + Dp(4), insets.Top + Dp(4), insets.Right + Dp(4), Dp(4));
        _home.SetPadding(insets.Left + Dp(24), insets.Top + Dp(24), insets.Right + Dp(24), insets.Bottom + Dp(24));
        ((FrameLayout.LayoutParams)_pill.LayoutParameters!).BottomMargin = insets.Bottom + Dp(12);
        _pill.RequestLayout();
        _pages.SetPadding(0, insets.Top + Dp(56), 0, insets.Bottom + Dp(72));
    }

    private sealed class Insets(MainActivity owner) : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        public WindowInsets OnApplyWindowInsets(View v, WindowInsets insets)
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var bars = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
                owner.Place(new Rect(bars.Left, bars.Top, bars.Right, bars.Bottom));
            }
            else
            {
#pragma warning disable CA1422
                owner.Place(new Rect(insets.SystemWindowInsetLeft, insets.SystemWindowInsetTop, insets.SystemWindowInsetRight, insets.SystemWindowInsetBottom));
#pragma warning restore CA1422
            }
            return insets;
        }
    }

    // ---------------------------------------------------------------- Abrir y cerrar

    private void Pick()
    {
        var intent = new Intent(Intent.ActionOpenDocument).AddCategory(Intent.CategoryOpenable)!.SetType("application/pdf")!;
        try
        {
            StartActivityForResult(intent, PickPdf);
        }
        catch (ActivityNotFoundException)
        {
            _status.Text = L.T("Este equipo no tiene un selector de archivos.");
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == PickPdf && resultCode == Result.Ok && data?.Data is { } uri) _ = OpenAsync(uri);
    }

    private async Task OpenAsync(Uri uri)
    {
        Busy(true);
        try
        {
            var (file, title) = await Task.Run(() => DocumentSource.Open(ApplicationContext!, uri)); // puede estar en la nube: no en el hilo de la ventana
            await OpenAsync(file, title);
        }
        catch (Exception ex)
        {
            Busy(false);
            _status.Text = Explain(ex);
        }
    }

    internal async Task OpenAsync(ParcelFileDescriptor file, string title)
    {
        int turn = ++_openCount;
        Busy(true);
        string? password = null;
        try
        {
            while (true)
            {
                try
                {
                    var opened = await OpenedPdf.OpenAsync(this, file, title, password);
                    if (_destroyed || turn != _openCount)
                    {
                        opened.Dispose();
                        return;
                    }
                    Show(opened);
                    return;
                }
                catch (EngineRefusedException ex) when (ex.Code is WorkerErrorCode.PasswordRequired && !_destroyed)
                {
                    password = await AskPasswordAsync(title, wrong: password is not null);
                    if (password is not null) continue;
                    file.Close();
                    Busy(false);
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            file.Close();
            Busy(false);
            _status.Text = Explain(ex);
        }
    }

    private void Busy(bool on)
    {
        _opening = on;
        _open.Enabled = !on;
        _open.Alpha = on ? 0.5f : 1;
        _status.Text = on ? L.T("Abriendo…") : "";
    }

    private static string Explain(Exception ex) => ex switch
    {
        EngineRefusedException or EngineStoppedException or InvalidDataException => ex.Message,
        IOException { InnerException: null } when ex.GetType() == typeof(IOException) => ex.Message,
        _ => L.T("No se pudo abrir el archivo."), // sin detalles técnicos ni rutas
    };

    private void Show(OpenedPdf pdf)
    {
        _pdf?.Dispose();
        _pdf = pdf;
        Busy(false);
        _title.Text = pdf.Title;
        _home.Visibility = ViewStates.Gone;
        _pages.Visibility = ViewStates.Visible;
        _pages.Show(pdf);
        ShowPage();
        ShowBars(true);
        _pages.RequestFocus();
    }

    private void Close()
    {
        _openCount++;
        _pages.Show(null);
        _pdf?.Dispose();
        _pdf = null;
        _pages.Visibility = _bar.Visibility = _pill.Visibility = ViewStates.Gone;
        _home.Visibility = ViewStates.Visible;
        Busy(false);
        PayloadPool.Clear();
        _open.RequestFocus();
    }

    private void CloseWith(string message)
    {
        Close();
        _status.Text = message;
    }

#pragma warning disable CA1422, CS0672 // OnBackInvokedCallback solo existe desde Android 13
    public override void OnBackPressed()
    {
        if (_pdf is not null) Close();
        else if (_opening) CloseWith("");
        else base.OnBackPressed();
    }
#pragma warning restore CA1422, CS0672

    protected override void OnDestroy()
    {
        _destroyed = true;
        _pages.Show(null);
        _pdf?.Dispose();
        _pdf = null;
        base.OnDestroy();
    }

    public override void OnTrimMemory(TrimMemory level)
    {
        base.OnTrimMemory(level);
        _pages?.ReleaseMemory();
    }

    // ---------------------------------------------------------------- Leer

    private void ShowPage()
    {
        if (_pdf is null || _pages.Strip is not { } strip) return;
        int page = strip.CurrentPage + 1;
        _pill.Text = $"{page} / {strip.Count}";
        _pill.ContentDescription = L.F($"Página {page} de {strip.Count}. Tocar para ir a otra.");
    }

    private void ShowBars(bool show)
    {
        _barsShown = show;
        _bar.Visibility = _pill.Visibility = show && _pdf is not null ? ViewStates.Visible : ViewStates.Gone;
    }

    private void AskPage()
    {
        if (_pdf is not { } pdf) return;
        var box = new EditText(this) { InputType = InputTypes.ClassNumber, Hint = $"1 – {pdf.Info.PageCount}" };
        box.SetFilters([new InputFilterLengthFilter(6)]);
        Ask(L.T("Ir a la página"), box, L.T("Ir"), () =>
        {
            if (int.TryParse(box.Text, out int page)) _pages.GoToPage(Math.Clamp(page, 1, pdf.Info.PageCount) - 1);
        });
    }

    private Task<string?> AskPasswordAsync(string title, bool wrong)
    {
        var answer = new TaskCompletionSource<string?>();
        var box = new EditText(this) { InputType = InputTypes.ClassText | InputTypes.TextVariationPassword, Hint = L.T("Contraseña") };
        box.ImeOptions = (global::Android.Views.InputMethods.ImeAction)global::Android.Views.InputMethods.ImeFlags.NoPersonalizedLearning; // el teclado no la recuerda
        box.ImportantForAutofill = ImportantForAutofill.No;
        Ask(wrong ? L.T("La contraseña no es correcta") : L.T("Documento protegido"), box, L.T("Abrir"), () => answer.TrySetResult(box.Text ?? ""), () => answer.TrySetResult(null), title);
        return answer.Task;
    }

    private void Ask(string title, EditText box, string action, Action accept, Action? cancel = null, string? message = null)
    {
        var around = new FrameLayout(this);
        around.SetPadding(Dp(20), Dp(8), Dp(20), 0);
        around.AddView(box);
        bool accepted = false;
        var dialog = new AlertDialog.Builder(this).SetTitle(title)!.SetMessage(message)!.SetView(around)!.SetNegativeButton(L.T("Cancelar"), (_, _) => { })!
            .SetPositiveButton(action, (_, _) =>
            {
                accepted = true;
                accept();
            })!.Create()!;
        dialog.DismissEvent += (_, _) =>
        {
            Asking = null;
            if (!accepted) cancel?.Invoke();
        };
        box.EditorAction += (_, _) => dialog.GetButton((int)DialogButtonType.Positive)?.PerformClick();
        dialog.Window?.SetSoftInputMode(SoftInput.StateVisible | SoftInput.AdjustResize);
        dialog.Show();
        box.RequestFocus();
        Asking = dialog;
    }

    private static readonly (ReadingMode Mode, string Name)[] Modes =
        [(ReadingMode.Original, "Original"), (ReadingMode.Sepia, "Sepia"), (ReadingMode.Gray, "Gris"), (ReadingMode.Dark, "Oscuro")];

    private void ShowMenu(View from)
    {
        var menu = new PopupMenu(this, from);
        var items = menu.Menu!;
        items.Add(0, 1, 0, L.T("Ir a la página"));
        var modes = items.AddSubMenu(L.T("Modo de lectura"))!;
        for (int i = 0; i < Modes.Length; i++) modes.Add(1, 10 + i, i, L.T(Modes[i].Name))!.SetChecked(_pages.Mode == Modes[i].Mode);
        modes.SetGroupCheckable(1, true, true);
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            var themes = items.AddSubMenu(L.T("Tema"))!;
            themes.Add(0, 20, 0, L.T("Automático"));
            themes.Add(0, 21, 1, L.T("Claro"));
            themes.Add(0, 22, 2, L.T("Oscuro"));
        }
        items.Add(0, 2, 9, L.T("Acerca de THOR PDF"));
        menu.MenuItemClick += (_, e) =>
        {
            switch (e.Item?.ItemId)
            {
                case 1:
                    AskPage();
                    break;
                case 2:
                    About();
                    break;
                case >= 10 and < 14:
                    _pages.SetMode(Modes[e.Item.ItemId - 10].Mode);
                    break;
                case >= 20 and < 23 when OperatingSystem.IsAndroidVersionAtLeast(31):
                    // Android lo recuerda para esta aplicación: no hay que guardar nada.
                    ((UiModeManager)GetSystemService(UiModeService)!).SetApplicationNightMode((int)(e.Item.ItemId switch { 21 => UiNightMode.No, 22 => UiNightMode.Yes, _ => UiNightMode.Auto }));
                    break;
            }
        };
        menu.Show();
    }

    private void About()
    {
        string version = PackageManager!.GetPackageInfo(PackageName!, 0)!.VersionName ?? "";
        new AlertDialog.Builder(this).SetTitle("THOR PDF")!
            .SetMessage(L.F($"Versión {version}") + "\n\n" + L.F($"Creado por {"Francisco Caudillo Fuentes"}") + "\n\n" +
                        L.T("Lee los documentos solo en este equipo, dentro de un proceso aislado, sin internet, publicidad, telemetría ni cuentas."))!
            .SetPositiveButton(L.T("Cerrar"), (_, _) => { })!
            .SetNeutralButton(L.T("Ver avisos de terceros"), (_, _) => Notices())!.Show();
    }

    private void Notices()
    {
        string Read(string name)
        {
            using var reader = new StreamReader(Assets!.Open(name));
            return reader.ReadToEnd();
        }
        new AlertDialog.Builder(this).SetTitle(L.T("Avisos de terceros"))!.SetMessage(Read("THIRD-PARTY-NOTICES.md") + "\n\n" + Read("LICENSE-pdfium.txt"))!.SetPositiveButton(L.T("Cerrar"), (_, _) => { })!.Show();
    }
}
