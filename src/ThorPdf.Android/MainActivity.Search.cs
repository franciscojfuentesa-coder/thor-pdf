using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using Uri = Android.Net.Uri;

namespace ThorPdf.Movil;

/// <summary>Buscar, elegir texto y copiarlo, y seguir enlaces.</summary>
public sealed partial class MainActivity
{
    private LinearLayout _searchBar = null!;
    private EditText _query = null!;
    private TextView _found = null!;
    private bool _searchShown, _matchCase, _wholeWord, _matchAccents;
    private int _searchTurn;
    private ActionMode? _actions;

    internal SearchResults? Results { get; private set; }
    internal string Found => _found.Text ?? "";
    internal ActionMode? SelectionActions => _actions;

    private void BuildSearch()
    {
        _searchBar = new LinearLayout(this) { Visibility = ViewStates.Gone, Clickable = true };
        _searchBar.SetGravity(GravityFlags.CenterVertical);
        _query = new EditText(this) { Hint = L.T("Buscar en el documento"), TextSize = 16, InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions };
        _query.SetSingleLine(true);
        _query.SetFilters([new InputFilterLengthFilter(Limits.MaxSearchQueryChars)]);
        _query.ImeOptions = ImeAction.Search | (ImeAction)ImeFlags.NoPersonalizedLearning | (ImeAction)ImeFlags.NoExtractUi;
        _query.Background = null;
        _query.EditorAction += (_, _) => Search(_query.Text ?? "");
        _found = new TextView(this) { TextSize = 13 };
        _found.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        _searchBar.AddView(IconButton(Resource.Drawable.ic_cerrar, L.T("Cerrar la búsqueda"), _ => ShowSearch(false)), new LinearLayout.LayoutParams(Dp(48), Dp(48)));
        _searchBar.AddView(_query, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        _searchBar.AddView(_found, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = Dp(4) });
        _searchBar.AddView(IconButton(Resource.Drawable.ic_arriba, L.T("Resultado anterior"), _ => Step(-1)), new LinearLayout.LayoutParams(Dp(44), Dp(48)));
        _searchBar.AddView(IconButton(Resource.Drawable.ic_abajo, L.T("Resultado siguiente"), _ => Step(1)), new LinearLayout.LayoutParams(Dp(44), Dp(48)));
        _searchBar.AddView(IconButton(Resource.Drawable.ic_mas, L.T("Opciones de búsqueda"), ShowSearchOptions), new LinearLayout.LayoutParams(Dp(40), Dp(48)));
        _root.AddView(_searchBar, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top));
    }

    private void RecolorSearch()
    {
        _searchBar.SetBackgroundColor(Palette.Of("Thor.Surface"));
        _searchBar.Elevation = Dp(3);
        _query.SetTextColor(Palette.Of("Thor.Text"));
        _query.SetHintTextColor(Palette.Of("Thor.SubText"));
        _found.SetTextColor(Palette.Of("Thor.SubText"));
        Tint(_searchBar);
    }

    internal void ShowSearch(bool show)
    {
        if (show && _pdf is null || show == _searchShown) return;
        _searchShown = show;
        _searchBar.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
        var keyboard = (InputMethodManager)GetSystemService(InputMethodService)!;
        if (show)
        {
            _pages.Unselect();
            _query.RequestFocus();
            _query.SelectAll();
            keyboard.ShowSoftInput(_query, ShowFlags.Implicit);
        }
        else
        {
            _searchTurn++;
            Results = null;
            _found.Text = "";
            _pages.ShowResults(null);
            ShowMatches();
            keyboard.HideSoftInputFromWindow(_query.WindowToken, HideSoftInputFlags.None);
            _pages.RequestFocus();
        }
        ShowBars(true);
    }

    private void ShowSearchOptions(View from)
    {
        var menu = new PopupMenu(this, from);
        menu.Menu!.Add(0, 1, 0, L.T("Ver la lista de resultados"));
        menu.Menu.Add(0, 2, 1, L.T("Distinguir mayúsculas"))!.SetCheckable(true)!.SetChecked(_matchCase);
        menu.Menu.Add(0, 3, 2, L.T("Distinguir tildes"))!.SetCheckable(true)!.SetChecked(_matchAccents);
        menu.Menu.Add(0, 4, 3, L.T("Palabra completa"))!.SetCheckable(true)!.SetChecked(_wholeWord);
        menu.MenuItemClick += (_, e) =>
        {
            switch (e.Item?.ItemId)
            {
                case 1:
                    ShowPanel(true, PanelTab.Results);
                    return;
                case 2:
                    _matchCase = !_matchCase;
                    break;
                case 3:
                    _matchAccents = !_matchAccents;
                    break;
                case 4:
                    _wholeWord = !_wholeWord;
                    break;
            }
            if (Results is not null) Search(_query.Text ?? "");
        };
        menu.Show();
    }

    internal void Search(string query) => _ = SearchAsync(query);

    private async Task SearchAsync(string query)
    {
        int turn = ++_searchTurn;
        if (_pdf is not { } pdf || string.IsNullOrWhiteSpace(query)) return;
        ((InputMethodManager)GetSystemService(InputMethodService)!).HideSoftInputFromWindow(_query.WindowToken, HideSoftInputFlags.None);
        int pages = pdf.Info.PageCount;
        var results = Results = new SearchResults(pages);
        _pages.ShowResults(results);
        _found.Text = L.T("Buscando…");
        ShowMatches();
        long told = 0;
        try
        {
            foreach (int page in SearchResults.Order(_pages.Strip?.CurrentPage ?? 0, pages))
            {
                var hits = await pdf.SearchAsync(new SearchPageRequest(page, query, _matchCase, _wholeWord, IgnoreAccents: !_matchAccents, Excerpts: Limits.MaxSearchExcerptsPerPage));
                if (turn != _searchTurn || hits is null) return;
                bool first = results.Active is null;
                results.Add(page, hits);
                if (first && results.Active is { } active) Go(active);
                if (results.Finished) break;
                if (Java.Lang.JavaSystem.CurrentTimeMillis() - told < 200) continue; // contar cada página demoraría más que buscar
                told = Java.Lang.JavaSystem.CurrentTimeMillis();
                TellFound(results);
                ShowMatches();
            }
        }
        catch (EngineRefusedException ex)
        {
            if (turn == _searchTurn) _found.Text = ex.Message;
            return;
        }
        catch (Exception ex) when (ex is EngineStoppedException or InvalidDataException)
        {
            if (turn == _searchTurn) CloseWith(Explain(ex));
            return;
        }
        TellFound(results);
        ShowMatches();
        _pages.Invalidate();
    }

    private void TellFound(SearchResults results)
    {
        int count = results.Items.Count;
        _found.Text = count > 0 ? $"{results.ActiveIndex + 1} / {count}{(results.Finished && !results.Full ? "" : "+")}" : results.Finished ? L.T("Sin resultados") : L.T("Buscando…");
    }

    internal void Step(int step)
    {
        if (Results?.Move(step) is not { } match) return;
        Go(match);
        TellFound(Results);
    }

    /// <summary>Los pasos por una misma búsqueda cuentan como un solo salto: atrás vuelve a donde se leía.</summary>
    private void Go(SearchMatch match)
    {
        Results?.Activate(match);
        Jump(() => _pages.Reveal(match.Page, match.Rects[0]), Results);
        _pages.Invalidate();
    }

    // ---------------------------------------------------------------- Texto elegido

    internal void SelectPage()
    {
        if (_pages.Strip is { } strip) _ = _pages.SelectPageAsync(strip.CurrentPage);
    }

    private void ShowSelection(PagesView.Selection? selection)
    {
        if (selection is null)
        {
            _actions?.Finish();
            _actions = null;
            return;
        }
        if (_actions is not null)
        {
            _actions.InvalidateContentRect();
            if (_pages.DraggingHandle) _actions.Hide(1000); // que no tape lo que se está eligiendo
            else _actions.Hide(0);
        }
        else _actions = _pages.StartActionMode(new SelectionMenu(this), ActionModeType.Floating);
    }

    internal string CopySelection()
    {
        if (_pages.Selected is not { } selected) return "";
        string text = selected.Text.Text;
        ((global::Android.Content.ClipboardManager)GetSystemService(ClipboardService)!).PrimaryClip = ClipData.NewPlainText("THOR PDF", text);
        if (!OperatingSystem.IsAndroidVersionAtLeast(33)) Toast.MakeText(this, L.T("Texto copiado"), ToastLength.Short)!.Show(); // desde Android 13 lo dice el sistema
        _pages.Unselect();
        return text;
    }

    private void ShareSelection()
    {
        if (_pages.Selected is not { } selected) return;
        var send = new Intent(Intent.ActionSend).SetType("text/plain")!.PutExtra(Intent.ExtraText, selected.Text.Text)!;
        StartActivity(Intent.CreateChooser(send, L.T("Compartir el texto")));
    }

    private sealed class SelectionMenu(MainActivity owner) : ActionMode.Callback2
    {
        public override bool OnCreateActionMode(ActionMode? mode, IMenu? menu)
        {
            menu!.Add(0, 1, 0, L.T("Copiar"));
            menu.Add(0, 2, 1, L.T("Seleccionar la página"));
            menu.Add(0, 3, 2, L.T("Buscar"));
            menu.Add(0, 4, 3, L.T("Compartir"));
            return true;
        }

        public override bool OnPrepareActionMode(ActionMode? mode, IMenu? menu) => false;

        public override bool OnActionItemClicked(ActionMode? mode, IMenuItem? item)
        {
            switch (item?.ItemId)
            {
                case 1:
                    owner.CopySelection();
                    break;
                case 2:
                    owner.SelectPage();
                    break;
                case 3 when owner._pages.Selected is { } selected:
                    string text = selected.Text.Text.ReplaceLineEndings(" ").Trim();
                    text = text.Length > Limits.MaxSearchQueryChars ? text[..Limits.MaxSearchQueryChars] : text;
                    owner.ShowSearch(true);
                    owner._query.Text = text;
                    owner.Search(text);
                    break;
                case 4:
                    owner.ShareSelection();
                    break;
            }
            return true;
        }

        public override void OnDestroyActionMode(ActionMode? mode)
        {
            owner._actions = null;
            owner._pages.Unselect();
        }

        public override void OnGetContentRect(ActionMode? mode, View? view, Rect? outRect)
        {
            if (outRect is null || owner._pages.Handles is not { } h) return;
            int top = (int)Math.Min(h.From.Y, h.To.Y) - owner.Dp(28), bottom = (int)Math.Max(h.From.Y, h.To.Y) + owner.Dp(24);
            outRect.Set((int)Math.Min(h.From.X, h.To.X), Math.Max(0, top), (int)Math.Max(h.From.X, h.To.X) + 1, Math.Max(1, bottom));
        }
    }

    // ---------------------------------------------------------------- Enlaces

    /// <returns>Si había un enlace en ese punto.</returns>
    private async Task<bool> FollowLinkAsync(int page, float x, float y)
    {
        if (_pdf is not { } pdf) return false;
        PageLinks? links;
        try
        {
            links = await pdf.LinksAsync(page);
        }
        catch (Exception ex) when (ex is EngineRefusedException or EngineStoppedException or InvalidDataException)
        {
            return false;
        }
        if (pdf != _pdf || links is null) return true;
        const float Near = 0.006f; // el dedo es menos preciso que el mouse
        var link = links.Links.FirstOrDefault(l => x >= l.Rect.X - Near && x <= l.Rect.X + l.Rect.Width + Near && y >= l.Rect.Y - Near && y <= l.Rect.Y + l.Rect.Height + Near);
        if (link is null) return false;
        if (link.Kind == LinkKind.Internal) FollowTo(link.TargetPage);
        else AskLink(link);
        return true;
    }

    /// <summary>Lo de afuera se abre solo si la persona ve la dirección y acepta, y con otra aplicación: THOR no tiene internet.</summary>
    private void AskLink(PageLink link)
    {
        bool known = System.Uri.TryCreate(link.Target, UriKind.Absolute, out var uri) && (uri.Scheme == System.Uri.UriSchemeHttps || uri.Scheme == System.Uri.UriSchemeHttp || uri.Scheme == System.Uri.UriSchemeMailto);
        var dialog = new AlertDialog.Builder(this);
        if (link.Kind != LinkKind.Uri || !known)
        {
            dialog.SetTitle(L.T("Enlace bloqueado"))!.SetMessage(L.F($"El documento contiene un enlace de un tipo que THOR PDF no abre por seguridad:\n\n{link.Target}"))!.SetPositiveButton(L.T("Cerrar"), (_, _) => { });
        }
        else
        {
            string warning = uri!.Scheme == System.Uri.UriSchemeHttp ? L.T("\n\nAtención: la conexión no está cifrada (http).") : "", host = uri.Scheme == System.Uri.UriSchemeMailto ? "" : L.F($"\nSitio: {uri.IdnHost}");
            dialog.SetTitle(L.T("Abrir enlace externo"))!.SetMessage(uri.AbsoluteUri + host + warning)!.SetNegativeButton(L.T("Cancelar"), (_, _) => { })!.SetPositiveButton(L.T("Abrir"), (_, _) =>
            {
                try
                {
                    StartActivity(new Intent(uri.Scheme == System.Uri.UriSchemeMailto ? Intent.ActionSendto : Intent.ActionView, Uri.Parse(uri.AbsoluteUri)));
                }
                catch (ActivityNotFoundException)
                {
                    Tell(L.T("Este equipo no tiene una aplicación para abrir ese enlace."));
                }
            });
        }
        var shown = dialog.Create()!;
        shown.DismissEvent += (_, _) => Asking = null;
        shown.Show();
        Asking = shown;
    }

    // ---------------------------------------------------------------- Teclado

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        if (_pdf is null || e is null) return base.OnKeyDown(keyCode, e);
        switch (keyCode)
        {
            case Keycode.F when e.IsCtrlPressed:
                ShowSearch(true);
                return true;
            case Keycode.F3 or Keycode.G when keyCode == Keycode.F3 || e.IsCtrlPressed:
                if (_searchShown) Step(e.IsShiftPressed ? -1 : 1);
                else AskPage();
                return true;
            case Keycode.C when e.IsCtrlPressed && _pages.Selected is not null:
                CopySelection();
                return true;
            case Keycode.DpadLeft when e.IsAltPressed:
                GoBack();
                return true;
            case Keycode.DpadRight when e.IsAltPressed:
                GoForward();
                return true;
            case Keycode.Escape when _searchShown || _pages.Selected is not null || _panelShown:
                OnBackPressed();
                return true;
            default:
                return base.OnKeyDown(keyCode, e);
        }
    }
}
