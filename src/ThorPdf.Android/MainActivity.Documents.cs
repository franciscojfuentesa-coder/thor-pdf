using Android.App;
using Android.Content;
using Android.OS;
using Android.Print;
using Android.Views;
using Android.Widget;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;
using ThorPdf.Core.Reading;
using Uri = Android.Net.Uri;

namespace ThorPdf.Movil;

/// <summary>Los documentos abiertos, dónde va cada uno, los recientes y atrás y adelante.</summary>
public sealed partial class MainActivity
{
    /// <summary>Más que esto confunde; al abrir otro se cierra el que lleva más tiempo sin mirarse.</summary>
    internal const int MostOpened = 8;

    private const string OpenedKey = "abiertos";

    /// <summary>Un documento abierto. Solo el que se mira tiene motor: los demás guardan su lugar y cuestan casi nada.</summary>
    internal sealed class Session(OpenedPdf pdf, string address, bool reopens)
    {
        public OpenedPdf Pdf { get; } = pdf;
        public string Address { get; } = address;
        public bool Reopens { get; } = reopens;
        public Place Place { get; set; } = Place.Start;
        public ReadingMode Mode { get; set; }
        public NavigationHistory History { get; } = new();

        /// <summary>
        /// Enlaces seguidos de los que se puede volver con el gesto de atrás. Los demás saltos se deshacen desde el menú: si el gesto los recorriera todos, para salir habría que
        /// volver al comienzo, y ese sería el lugar recordado.
        /// </summary>
        public int Followed { get; set; }
    }

    private readonly List<Session> _sessions = []; // el último mirado, al final
    private Session? _session;
    private string[] _toReopen = [];
    private RecentPdfs _recents = new();
    private LinearLayout _recentList = null!;
    private Button _count = null!;

    internal IReadOnlyList<Session> Sessions => _sessions;
    internal Session? Shown => _session;
    internal RecentPdfs Recents => _recents;

    private void Add(Session session)
    {
        if (session.Address.Length > 0 && _recents.Find(session.Address) is { } before)
        {
            session.Place = before.Place;
            session.Mode = before.Mode;
        }
        _sessions.Add(session);
        if (_sessions.Count > MostOpened)
        {
            _sessions[0].Pdf.Dispose();
            _sessions.RemoveAt(0);
        }
        Switch(session);
    }

    private void Leave()
    {
        if (_session is not { } leaving) return;
        Remember();
        ShowSearch(false);
        leaving.Pdf.Rest();
    }

    /// <summary>Muestra un documento abierto donde se dejó.</summary>
    internal void Switch(Session session)
    {
        if (_session == session) return;
        Leave();
        _sessions.Remove(session);
        _sessions.Add(session);
        _session = session;
        _pdf = session.Pdf;
        session.Pdf.Wake();
        Busy(false);
        _homeScroll.Visibility = ViewStates.Gone;
        _pages.Visibility = ViewStates.Visible;
        _pages.SetMode(session.Mode);
        _pages.Show(session.Pdf, session.Place);
        _count.Text = $"{_sessions.Count}";
        _count.ContentDescription = L.F($"{_sessions.Count} documentos abiertos. Tocar para cambiar.");
        _count.Visibility = _sessions.Count > 1 ? ViewStates.Visible : ViewStates.Gone;
        ResetPanel();
        ShowPage();
        ShowBars(true);
        _pages.RequestFocus();
        Remember();
    }

    /// <summary>Cierra el documento a la vista. Si hay otro abierto, vuelve a él.</summary>
    private void Close()
    {
        _openCount++;
        Leave();
        if (_session is { } closing)
        {
            _sessions.Remove(closing);
            closing.Pdf.Dispose();
        }
        _session = null;
        _pdf = null;
        if (_sessions.Count > 0)
        {
            Switch(_sessions[^1]);
            return;
        }
        ShowPanel(false);
        _pages.Show(null);
        _pages.Visibility = _bar.Visibility = _pill.Visibility = ViewStates.Gone;
        _homeScroll.Visibility = ViewStates.Visible;
        Busy(false);
        PayloadPool.Clear();
        ShowRecents();
        _open.RequestFocus();
    }

    private void ShowOpened(View from)
    {
        var menu = new PopupMenu(this, from);
        for (int i = 0; i < _sessions.Count; i++) menu.Menu!.Add(1, i, i, _sessions[i].Pdf.Title)!.SetChecked(_sessions[i] == _session);
        menu.Menu!.SetGroupCheckable(1, true, true);
        var shown = _sessions.ToList();
        menu.MenuItemClick += (_, e) =>
        {
            if (e.Item is { } item && item.ItemId < shown.Count && _sessions.Contains(shown[item.ItemId])) Switch(shown[item.ItemId]);
        };
        menu.Show();
    }

    // ---------------------------------------------------------------- Recordar

    private string RecentFile => System.IO.Path.Combine(NoBackupFilesDir!.AbsolutePath, "recientes.json");

    private void LoadRecents()
    {
        try
        {
            _recents = RecentPdfs.Load(File.Exists(RecentFile) && new FileInfo(RecentFile).Length < 1 << 20 ? File.ReadAllText(RecentFile) : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _recents = new RecentPdfs();
        }
    }

    private void SaveRecents()
    {
        try
        {
            string temporary = RecentFile + ".nuevo";
            File.WriteAllText(temporary, _recents.Save());
            File.Move(temporary, RecentFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sin espacio: solo se pierde el lugar de lectura.
        }
    }

    /// <summary>Anota dónde va el documento a la vista. Se hace al dejarlo y al salir de THOR, no mientras se lee.</summary>
    internal void Remember()
    {
        if (_session is not { } s) return;
        if (_pages.Place is { } place) s.Place = place;
        s.Mode = _pages.Mode;
        if (s.Address.Length == 0) return;
        foreach (var dropped in _recents.Put(new RecentPdf(s.Address, s.Pdf.Title, s.Place, s.Mode, s.Reopens))) if (dropped.Reopens) DocumentSource.Forget(this, dropped.Address);
        SaveRecents();
    }

    protected override void OnPause()
    {
        base.OnPause();
        Remember();
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        Remember();
        outState.PutStringArray(OpenedKey, [.. _sessions.Select(s => s.Address).Where(a => a.Length > 0).Union(_toReopen)]); // también los que no alcanzaron a volver
    }

    private async Task ReopenAsync(string[] addresses)
    {
        _toReopen = [.. addresses.TakeLast(MostOpened)];
        while (_toReopen.Length > 0 && !_destroyed)
        {
            string address = _toReopen[0];
            if (Uri.Parse(address) is { } uri) await OpenAsync(uri);
            if (!_destroyed) _toReopen = _toReopen[1..];
        }
    }

    internal void ShowRecents()
    {
        _recentList.RemoveAllViews();
        if (_recents.Items.Any(i => i.Reopens))
        {
            var title = Text(L.T("Recientes"), 14, "Thor.SubText", bold: true);
            title.SetTextColor(Palette.Of("Thor.SubText"));
            title.Gravity = GravityFlags.Start;
            if (OperatingSystem.IsAndroidVersionAtLeast(28)) title.AccessibilityHeading = true;
            _recentList.AddView(title);
        }
        foreach (var item in _recents.Items.Where(i => i.Reopens))
        {
            var row = new LinearLayout(this);
            row.SetGravity(GravityFlags.CenterVertical);
            var open = new Button(this, null, 0, global::Android.Resource.Style.WidgetDeviceDefaultButtonBorderless) { Text = item.Title + "\n" + L.F($"Página {item.Place.Page + 1}"), TextSize = 15, Gravity = GravityFlags.Start | GravityFlags.CenterVertical };
            open.SetAllCaps(false);
            open.SetMaxLines(3);
            open.SetTextColor(Palette.Of("Thor.Text"));
            open.Click += (_, _) =>
            {
                if (Uri.Parse(item.Address) is { } uri && !_opening) _ = OpenAsync(uri);
            };
            row.AddView(open, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
            row.AddView(IconButton(Resource.Drawable.ic_cerrar, L.F($"Quitar de recientes: {item.Title}"), _ => Forget([item])), new LinearLayout.LayoutParams(Dp(48), Dp(48)));
            Tint(row);
            _recentList.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        var actions = new LinearLayout(this);
        actions.SetGravity(GravityFlags.Center);
        if (_recents.Items.Count > 0) actions.AddView(TextButton(L.T("Borrar la lista"), () => Forget([.. _recents.Items])));
        actions.AddView(TextButton(_recents.Enabled ? L.T("No recordar documentos") : L.T("Recordar documentos"), () =>
        {
            Forget([.. _recents.Items]);
            _recents.Enable(!_recents.Enabled);
            SaveRecents();
            ShowRecents();
        }));
        for (int i = 0; i < actions.ChildCount; i++) ((Button)actions.GetChildAt(i)!).SetTextColor(Palette.Of("Thor.SubText"));
        _recentList.AddView(actions);
    }

    private void Forget(IReadOnlyList<RecentPdf> items)
    {
        foreach (var item in items)
        {
            _recents.Remove(item.Address);
            if (item.Reopens) DocumentSource.Forget(this, item.Address);
        }
        SaveRecents();
        ShowRecents();
    }

    // ---------------------------------------------------------------- Atrás y adelante

    private static ReadingPlace ToReading(Place p) => new(p.Page + 1, p.Top, p.Center, p.Zoom, ZoomFit.None, 0, 0);

    private static Place FromReading(ReadingPlace p) => new(p.Page - 1, p.Top, p.Left, p.Zoom);

    /// <summary>Se mueve a otra parte y anota de dónde venía.</summary>
    private void Jump(Action move, object? group = null)
    {
        if (_session is not { } s || _pages.Place is not { } from) return;
        s.Followed = 0;
        move();
        if (_pages.Place is { } to) s.History.Jump(ToReading(from), ToReading(to), group);
    }

    internal void JumpTo(int page) => Jump(() => _pages.GoToPage(page));

    private void FollowTo(int page)
    {
        int followed = _session?.Followed ?? 0;
        JumpTo(page);
        if (_session is { } s) s.Followed = followed + 1;
    }

    private void BackFromLink(Session s)
    {
        s.Followed--;
        GoBack();
    }

    internal void GoBack()
    {
        if (_session is { } s && _pages.Place is { } now && s.History.GoBack(ToReading(now)) is { } place) _pages.GoTo(FromReading(place));
    }

    internal void GoForward()
    {
        if (_session is { } s && _pages.Place is { } now && s.History.GoForward(ToReading(now)) is { } place) _pages.GoTo(FromReading(place));
    }

    // ---------------------------------------------------------------- Imprimir

    /// <summary>Android imprime los PDF por sí mismo: se le entrega el archivo tal cual, sin pasar por ningún servidor de THOR.</summary>
    private void Print()
    {
        if (_pdf is not { } pdf) return;
        if (pdf.Info.IsEncrypted)
        {
            Tell(L.T("Este documento está protegido: todavía no se puede imprimir desde el teléfono."));
            return;
        }
        (GetSystemService(PrintService) as PrintManager)?.Print(pdf.Title, new PdfPrint(pdf), null);
    }

    private sealed class PdfPrint(OpenedPdf pdf) : PrintDocumentAdapter
    {
        public override void OnLayout(PrintAttributes? oldAttributes, PrintAttributes? newAttributes, CancellationSignal? cancellationSignal, LayoutResultCallback? callback, Bundle? extras)
        {
            if (cancellationSignal?.IsCanceled == true) callback?.OnLayoutCancelled();
            else callback?.OnLayoutFinished(new PrintDocumentInfo.Builder(pdf.Title).SetContentType(PrintContentType.Document)!.SetPageCount(pdf.Info.PageCount)!.Build(), !Equals(oldAttributes, newAttributes));
        }

        public override void OnWrite(PageRange[]? pages, ParcelFileDescriptor? destination, CancellationSignal? cancellationSignal, WriteResultCallback? callback)
        {
            var from = pdf.Duplicate();
            _ = Task.Run(() =>
            {
                try
                {
                    using (from)
                    using (var to = new ParcelFileDescriptor.AutoCloseOutputStream(destination))
                    {
                        byte[] part = new byte[1 << 16];
                        for (long at = 0; at < pdf.Length;)
                        {
                            if (cancellationSignal?.IsCanceled == true)
                            {
                                callback?.OnWriteCancelled();
                                return;
                            }
                            // Con su posición aparte: el motor lee el mismo archivo.
                            int read = global::Android.Systems.Os.Pread(from.FileDescriptor, part, 0, part.Length, at);
                            if (read <= 0) throw new IOException();
                            to.Write(part, 0, read);
                            at += read;
                        }
                    }
                    callback?.OnWriteFinished([PageRange.AllPages!]);
                }
                catch (Exception ex) when (ex is IOException or Java.IO.IOException or global::Android.Systems.ErrnoException)
                {
                    callback?.OnWriteFailed(L.T("No se pudo preparar la impresión."));
                }
            });
        }
    }
}
