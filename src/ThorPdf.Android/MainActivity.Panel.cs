using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Widget;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Object = Java.Lang.Object;

namespace ThorPdf.Movil;

/// <summary>El panel: índice, miniaturas y resultados. En un teléfono ocupa la pantalla; en una tableta va al lado y la lectura sigue a la vista.</summary>
public sealed partial class MainActivity
{
    internal enum PanelTab
    {
        Outline,
        Pages,
        Results,
    }

    private const int ThumbWidth = 104; // dp

    private LinearLayout _panel = null!, _tabs = null!;
    private ListView _list = null!;
    private GridView _grid = null!;
    private TextView _empty = null!;
    private Rows _outlineRows = null!, _resultRows = null!, _thumbRows = null!;
    private OutlineItem[] _outline = [];
    private bool _panelShown, _outlineAsked, _drawingThumb;
    private PanelTab _tab;
    private readonly Dictionary<int, Bitmap> _thumbs = [];
    private readonly List<int> _wantedThumbs = [];

    internal bool PanelShown => _panelShown;
    internal PanelTab Tab => _tab;
    internal OutlineItem[] Outline => _outline;
    internal int ThumbCount => _thumbs.Count;
    internal long ThumbBytes => _thumbs.Values.Sum(t => (long)t.ByteCount);
    internal View PanelView => _panel;
    internal int BarBottom => _bar.Bottom;
    internal ListView PanelList => _list;

    /// <summary>Hay ancho para leer y ver el panel a la vez.</summary>
    internal bool Wide => Resources!.Configuration!.ScreenWidthDp >= 720;

    private void BuildPanel()
    {
        _panel = new LinearLayout(this) { Orientation = Orientation.Vertical, Visibility = ViewStates.Gone, Clickable = true };
        _tabs = new LinearLayout(this);
        _tabs.SetGravity(GravityFlags.CenterVertical);
        foreach (var (tab, name) in new[] { (PanelTab.Outline, L.T("Índice")), (PanelTab.Pages, L.T("Páginas")), (PanelTab.Results, L.T("Resultados")) })
        {
            var button = TextButton(name, () => ShowPanel(true, tab));
            button.Tag = (int)tab;
            _tabs.AddView(button, new LinearLayout.LayoutParams(0, Dp(48), 1));
        }
        _tabs.AddView(IconButton(Resource.Drawable.ic_cerrar, L.T("Cerrar el panel"), _ => ShowPanel(false)), new LinearLayout.LayoutParams(Dp(48), Dp(48)));
        _panel.AddView(_tabs);
        _empty = Text("", 15, "Thor.SubText");
        _empty.SetPadding(Dp(24), Dp(32), Dp(24), 0);
        _empty.Visibility = ViewStates.Gone;
        _panel.AddView(_empty, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _outlineRows = new Rows(() => _outline.Length, OutlineRow);
        _resultRows = new Rows(() => Results?.Items.Count ?? 0, ResultRow);
        _thumbRows = new Rows(() => _pdf?.Info.PageCount ?? 0, ThumbRow);
        _list = new ListView(this) { Divider = null };
        _list.ItemClick += (_, e) =>
        {
            if (_tab == PanelTab.Outline && e.Position < _outline.Length && _outline[e.Position].PageIndex >= 0) JumpTo(_outline[e.Position].PageIndex);
            else if (_tab == PanelTab.Results && Results is { } results && e.Position < results.Items.Count)
            {
                Go(results.Items[e.Position]);
                TellFound(results);
            }
            else return;
            if (!Wide) ShowPanel(false);
        };
        _panel.AddView(_list, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        _grid = new GridView(this) { Visibility = ViewStates.Gone };
        _grid.SetColumnWidth(Dp(ThumbWidth + 16));
        _grid.SetNumColumns(-1); // las que quepan (AUTO_FIT)
        _grid.StretchMode = StretchMode.StretchSpacingUniform;
        _grid.ItemClick += (_, e) =>
        {
            JumpTo(e.Position);
            if (!Wide) ShowPanel(false);
        };
        _panel.AddView(_grid, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        foreach (var bar in new[] { _bar, _searchBar })
        {
            bar.LayoutChange += (_, e) =>
            {
                if (e.Bottom - e.Top != e.OldBottom - e.OldTop) _root.Post(PlacePanel);
            };
        }
        _root.AddView(_panel, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent, GravityFlags.Left));
    }

    private void RecolorPanel()
    {
        _panel.SetBackgroundColor(Palette.Of("Thor.Surface"));
        _panel.Elevation = Dp(2);
        _empty.SetTextColor(Palette.Of("Thor.SubText"));
        Tint(_tabs);
        MarkTab();
        foreach (var rows in new[] { _outlineRows, _resultRows, _thumbRows }) rows.NotifyDataSetChanged();
    }

    private void MarkTab()
    {
        for (int i = 0; i < _tabs.ChildCount; i++)
        {
            if (_tabs.GetChildAt(i) is not Button b || b.Tag is null) continue;
            bool selected = i == (int)_tab;
            b.SetTextColor(Palette.Of(selected ? "Thor.Accent" : "Thor.SubText"));
            b.SetTypeface(selected ? Typeface.DefaultBold : Typeface.Default, selected ? TypefaceStyle.Bold : TypefaceStyle.Normal);
            b.Selected = selected;
        }
    }

    /// <summary>El panel deja libres las barras y, en una tableta, corre la lectura hacia el lado.</summary>
    private void PlacePanel()
    {
        bool wide = Wide;
        var place = (FrameLayout.LayoutParams)_panel.LayoutParameters!;
        int width = Dp(340) + _insets.Left;
        place.Width = wide ? width : ViewGroup.LayoutParams.MatchParent;
        place.TopMargin = wide ? Math.Max(_bar.Height, _searchBar.Height) is > 0 and int bar ? bar : _insets.Top + Dp(56) : 0; // lo que mide de verdad: cambia con el tamaño de la letra
        _panel.SetPadding(_insets.Left, wide ? 0 : _insets.Top, wide ? 0 : _insets.Right, _insets.Bottom);
        _panel.LayoutParameters = place;
        var pages = (FrameLayout.LayoutParams)_pages.LayoutParameters!;
        int left = wide && _panelShown ? width : 0;
        _pill.TranslationX = left / 2f; // sobre la lectura, no sobre el borde del panel
        if (pages.LeftMargin == left) return;
        pages.LeftMargin = left;
        _pages.LayoutParameters = pages;
    }

    private void TogglePanel() => ShowPanel(!_panelShown);

    internal void ShowPanel(bool show, PanelTab? tab = null)
    {
        if (show && _pdf is null) return;
        if (tab is { } wanted) _tab = wanted;
        else if (show && _tab == PanelTab.Results && Results is null) _tab = PanelTab.Outline;
        _panelShown = show;
        _panel.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
        PlacePanel();
        ShowBars(true);
        if (!show)
        {
            ReleaseThumbs();
            return;
        }
        MarkTab();
        bool grid = _tab == PanelTab.Pages;
        _grid.Visibility = grid ? ViewStates.Visible : ViewStates.Gone;
        _list.Visibility = grid ? ViewStates.Gone : ViewStates.Visible;
        if (grid)
        {
            if (_grid.Adapter is null) _grid.Adapter = _thumbRows;
            _thumbRows.NotifyDataSetChanged();
            _grid.SetSelection(_pages.Strip?.CurrentPage ?? 0);
        }
        else
        {
            var rows = _tab == PanelTab.Outline ? _outlineRows : _resultRows;
            if (_list.Adapter != rows) _list.Adapter = rows;
            if (_tab == PanelTab.Outline) _ = LoadOutlineAsync();
            else if (Results is { ActiveIndex: > 0 } results) _list.SetSelection(Math.Max(0, results.ActiveIndex - 2));
        }
        ShowEmpty();
    }

    private void ShowEmpty()
    {
        string text = _tab switch
        {
            PanelTab.Outline when _outline.Length == 0 => _outlineAsked ? L.T("Este documento no tiene índice.") : L.T("Leyendo el índice…"),
            PanelTab.Results when (Results?.Items.Count ?? 0) == 0 => Results is null ? L.T("Busque una palabra con la lupa.") : Results.Finished ? L.T("Sin resultados") : L.T("Buscando…"),
            _ => "",
        };
        _empty.Text = text;
        _empty.Visibility = text.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
    }

    /// <summary>Otro documento: nada de lo anterior sirve.</summary>
    private void ResetPanel()
    {
        _outline = [];
        _outlineAsked = false;
        ReleaseThumbs();
        foreach (var rows in new[] { _outlineRows, _resultRows, _thumbRows }) rows.NotifyDataSetChanged();
        if (_panelShown) ShowPanel(true, _tab == PanelTab.Results ? PanelTab.Outline : _tab);
    }

    private void ShowMatches()
    {
        _resultRows.NotifyDataSetChanged();
        if (_panelShown) ShowEmpty();
    }

    private async Task LoadOutlineAsync()
    {
        if (_outlineAsked || _pdf is not { } pdf) return;
        try
        {
            var outline = await pdf.OutlineAsync();
            if (pdf != _pdf || outline is null) return;
            _outline = outline.Items;
        }
        catch (Exception ex) when (ex is EngineRefusedException or EngineStoppedException or InvalidDataException)
        {
            if (pdf != _pdf) return;
        }
        _outlineAsked = true;
        _outlineRows.NotifyDataSetChanged();
        ShowEmpty();
    }

    // ---------------------------------------------------------------- Filas

    private View OutlineRow(int position, View? reused)
    {
        var item = _outline[position];
        var row = Line(reused);
        row.SetPadding(Dp(20 + 16 * Math.Min(item.Level, 6)), Dp(12), Dp(16), Dp(12));
        row.Text = item.PageIndex >= 0 ? $"{item.Title}  ·  {item.PageIndex + 1}" : item.Title;
        return row;
    }

    private View ResultRow(int position, View? reused)
    {
        var match = Results!.Items[position];
        var row = Line(reused);
        row.SetPadding(Dp(20), Dp(10), Dp(16), Dp(10));
        string page = L.F($"Página {match.Page + 1}") + "\n", text = match.Excerpt?.Text ?? "";
        var styled = new SpannableString(page + text);
        styled.SetSpan(new ForegroundColorSpan(Palette.Of("Thor.SubText")), 0, page.Length, SpanTypes.ExclusiveExclusive);
        if (match.Excerpt is { Length: > 0 } e && e.Start >= 0 && e.Start + e.Length <= text.Length) styled.SetSpan(new StyleSpan(TypefaceStyle.Bold), page.Length + e.Start, page.Length + e.Start + e.Length, SpanTypes.ExclusiveExclusive);
        row.TextFormatted = styled;
        return row;
    }

    private TextView Line(View? reused)
    {
        var row = reused as TextView ?? new TextView(this) { TextSize = 15 };
        row.SetMinHeight(Dp(48));
        row.Gravity = GravityFlags.CenterVertical | GravityFlags.Start;
        row.SetMaxLines(4);
        row.SetTextColor(Palette.Of("Thor.Text"));
        return row;
    }

    private View ThumbRow(int page, View? reused)
    {
        var row = reused as LinearLayout;
        if (row is null)
        {
            row = new LinearLayout(this) { Orientation = Orientation.Vertical };
            row.SetPadding(Dp(8), Dp(8), Dp(8), Dp(8));
            row.SetGravity(GravityFlags.CenterHorizontal);
            var picture = new ImageView(this);
            picture.SetScaleType(ImageView.ScaleType.FitCenter);
            picture.SetPadding(Dp(2), Dp(2), Dp(2), Dp(2));
            row.AddView(picture, new LinearLayout.LayoutParams(Dp(ThumbWidth), Dp(ThumbWidth * 1.42)));
            row.AddView(new TextView(this) { Gravity = GravityFlags.Center, TextSize = 13 });
        }
        var image = (ImageView)row.GetChildAt(0)!;
        var label = (TextView)row.GetChildAt(1)!;
        bool current = page == _pages.Strip?.CurrentPage;
        var frame = new GradientDrawable();
        frame.SetStroke(Dp(current ? 2 : 1), Palette.Of(current ? "Thor.Accent" : "Thor.Border"));
        image.Background = frame;
        label.Text = $"{page + 1}";
        label.SetTextColor(Palette.Of(current ? "Thor.Accent" : "Thor.SubText"));
        row.ContentDescription = L.F($"Página {page + 1}");
        if (_thumbs.TryGetValue(page, out var drawn)) image.SetImageBitmap(drawn);
        else
        {
            image.SetImageBitmap(null);
            _wantedThumbs.Remove(page);
            _wantedThumbs.Add(page);
            _ = DrawThumbsAsync();
        }
        return row;
    }

    /// <summary>De a una y la última pedida primero: al pasar rápido, lo que ya salió de la pantalla no hace esperar a lo que se ve.</summary>
    private async Task DrawThumbsAsync()
    {
        if (_drawingThumb) return;
        _drawingThumb = true;
        try
        {
            while (_wantedThumbs.Count > 0 && _panelShown && _pdf is { } pdf)
            {
                int page = _wantedThumbs[^1];
                _wantedThumbs.RemoveAt(_wantedThumbs.Count - 1);
                if (page >= pdf.Info.PageCount || page < _grid.FirstVisiblePosition - 6 || (_grid.LastVisiblePosition > 0 && page > _grid.LastVisiblePosition + 6)) continue;
                var size = pdf.Info.Pages[page];
                double scale = Math.Min(Dp(ThumbWidth) / Math.Max(1.0, size.WidthPt), Dp(ThumbWidth * 1.42) / Math.Max(1.0, size.HeightPt));
                Bitmap? image;
                try
                {
                    image = await pdf.RenderAsync(page, Math.Max(1, (int)(size.WidthPt * scale)), Math.Max(1, (int)(size.HeightPt * scale)), _pages.Mode);
                }
                catch (EngineRefusedException)
                {
                    continue; // una página dañada queda sin miniatura
                }
                if (image is null) continue;
                if (pdf != _pdf || !_panelShown)
                {
                    image.Recycle();
                    continue;
                }
                _thumbs[page] = image;
                foreach (int far in _thumbs.Keys.Where(p => Math.Abs(p - page) > 40).ToList()) _thumbs.Remove(far); // sin reciclar: la lista puede estar mostrándola
                if (_wantedThumbs.Count == 0 || _thumbs.Count % 4 == 0) _thumbRows.NotifyDataSetChanged();
                else if (_grid.GetChildAt(page - _grid.FirstVisiblePosition) is LinearLayout shown) ((ImageView)shown.GetChildAt(0)!).SetImageBitmap(image);
            }
        }
        catch (Exception ex) when (ex is EngineStoppedException or InvalidDataException)
        {
            // Lo dirá el dibujo de la página, si el motor no se recupera.
        }
        finally
        {
            _drawingThumb = false;
        }
    }

    private void ReleaseThumbs()
    {
        _wantedThumbs.Clear();
        _thumbs.Clear();
        _thumbRows.NotifyDataSetChanged();
    }

    private sealed class Rows(Func<int> count, Func<int, View?, View> build) : BaseAdapter
    {
        public override int Count => count();
        public override Object? GetItem(int position) => null;
        public override long GetItemId(int position) => position;
        public override View GetView(int position, View? convertView, ViewGroup? parent) => build(position, convertView);
    }
}
