using Android.Graphics;
using Android.Views;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Movil;

/// <summary>Lo que se pinta sobre las páginas sin tocar el PDF: lo encontrado al buscar y el texto elegido con el dedo.</summary>
internal sealed partial class PagesView
{
    private const float HandleRadius = 9, HandleReach = 28;

    private readonly Paint _mark = new(PaintFlags.AntiAlias), _handle = new(PaintFlags.AntiAlias);
    private SearchResults? _marks;
    private bool _selecting;
    private (float X, float Y, int Handle)? _dragTo;
    private int _dragging; // 0, ninguna; 1, la del comienzo; 2, la del final
    private float _dragOffsetX, _dragOffsetY;

    /// <summary>El texto elegido, siempre dentro de una página.</summary>
    internal sealed record Selection(int Page, TextSelection Text, (float X, float Y) From, (float X, float Y) To);

    internal Selection? Selected { get; private set; }

    /// <summary>Cambió lo elegido: null si ya no hay nada.</summary>
    public event Action<Selection?>? SelectionChanged;

    public void ShowResults(SearchResults? results)
    {
        _marks = results;
        Invalidate();
    }

    private void DrawMarks(Canvas canvas, int page, double left, double top, double width, double height)
    {
        var accent = Palette.Of("Thor.Accent");
        if (_marks is { } marks)
        {
            _mark.Color = Color.Argb(70, 255, 193, 7);
            foreach (var r in marks.On(page)) canvas.DrawRect(Box(r), _mark);
            if (marks.Active is { } active && active.Page == page)
            {
                _mark.Color = Color.Argb(110, 255, 111, 0);
                foreach (var r in active.Rects) canvas.DrawRect(Box(r), _mark);
            }
        }
        if (Selected is not { } s || s.Page != page) return;
        _mark.Color = Color.Argb(80, accent.R, accent.G, accent.B);
        foreach (var r in s.Text.Rects) canvas.DrawRect(Box(r), _mark);

        RectF Box(HitRect r) => new((float)(left + r.X * width), (float)(top + r.Y * height), (float)(left + (r.X + r.Width) * width), (float)(top + (r.Y + r.Height) * height));
    }

    /// <summary>Dónde van las dos manijas en la pantalla: bajo el comienzo y bajo el final.</summary>
    internal ((float X, float Y) From, (float X, float Y) To)? Handles
    {
        get
        {
            if (Selected is not { Text.Rects: { Length: > 0 } rects } s || _strip is not { } strip) return null;
            var (left, top, width, height) = strip.Area(s.Page);
            var (a, b) = (rects[0], rects[^1]);
            return (((float)(left + a.X * width), (float)(top + (a.Y + a.Height) * height)), ((float)(left + (b.X + b.Width) * width), (float)(top + (b.Y + b.Height) * height)));
        }
    }

    private void DrawHandles(Canvas canvas)
    {
        if (Handles is not { } h) return;
        _handle.Color = Palette.Of("Thor.Accent");
        float r = HandleRadius * _density;
        canvas.DrawCircle(h.From.X, h.From.Y + r, r, _handle);
        canvas.DrawCircle(h.To.X, h.To.Y + r, r, _handle);
    }

    public void Unselect()
    {
        _dragging = 0;
        _dragTo = null;
        if (Selected is null) return;
        Selected = null;
        SelectionChanged?.Invoke(null);
        Invalidate();
    }

    /// <summary>Mantener el dedo sobre una palabra la elige; después se agranda con las manijas.</summary>
    private async void SelectWord(float x, float y)
    {
        if (_pinching || _strip?.PointAt(x, y) is not { } at || _pdf is not { } pdf) return;
        try
        {
            var layout = await pdf.LayoutAsync(at.Page);
            if (pdf != _pdf || layout is null || layout.WidthPt <= 0 || layout.HeightPt <= 0) return;
            // Las palabras vienen de 0 a 1; un dedo admite unos puntos de error.
            float x0 = at.X, y0 = at.Y, nearX = 6 / layout.WidthPt, nearY = 6 / layout.HeightPt;
            var word = layout.Words.Where(w => x0 >= w.X0 - nearX && x0 <= w.X1 + nearX && y0 >= w.Y0 - nearY && y0 <= w.Y1 + nearY)
                .OrderBy(w => Math.Abs((w.X0 + w.X1) / 2 - x0) + 2 * Math.Abs((w.Y0 + w.Y1) / 2 - y0)).Select(w => ((float X0, float Y0, float X1, float Y1)?)(w.X0, w.Y0, w.X1, w.Y1)).FirstOrDefault();
            if (word is not { } box) return; // ahí no hay texto (o la página es una imagen)
            float middle = (box.Y0 + box.Y1) / 2, edge = Math.Min(1 / layout.WidthPt, (box.X1 - box.X0) / 4);
            PerformHapticFeedback(FeedbackConstants.LongPress);
            await SelectAsync(at.Page, (box.X0 + edge, middle), (box.X1 - edge, middle));
        }
        catch (Exception ex) when (ex is EngineRefusedException or EngineStoppedException)
        {
            // Sin selección: la lectura sigue y, si el motor no se recupera, lo dirá el dibujo.
        }
    }

    public Task SelectPageAsync(int page) => SelectAsync(page, (0, 0), (1, 1));

    private async Task SelectAsync(int page, (float X, float Y) from, (float X, float Y) to)
    {
        if (_pdf is not { } pdf) return;
        var text = await pdf.SelectAsync(new SelectTextRequest(page, from.X, from.Y, to.X, to.Y));
        if (pdf != _pdf || text is not { Text.Length: > 0, Rects.Length: > 0 }) return;
        Selected = new Selection(page, text, from, to);
        SelectionChanged?.Invoke(Selected);
        Invalidate();
    }

    private bool DragHandle(MotionEvent e)
    {
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down when Handles is { } h:
                float reach = HandleReach * _density, r = HandleRadius * _density;
                double Away((float X, float Y) p) => Math.Sqrt(Math.Pow(e.GetX() - p.X, 2) + Math.Pow(e.GetY() - p.Y - r, 2));
                double from = Away(h.From), to = Away(h.To);
                if (Math.Min(from, to) > reach) return false;
                _dragging = to <= from ? 2 : 1;
                var held = _dragging == 1 ? h.From : h.To;
                // El dedo está bajo la línea: lo elegido llega hasta la línea, no hasta el dedo.
                (_dragOffsetX, _dragOffsetY) = (held.X - e.GetX(), held.Y - 4 * _density - e.GetY());
                StopMoving();
                return true;
            case MotionEventActions.Move when _dragging != 0:
                _dragTo = (e.GetX() + _dragOffsetX, e.GetY() + _dragOffsetY, _dragging);
                _ = FollowAsync();
                return true;
            case MotionEventActions.Up or MotionEventActions.Cancel when _dragging != 0:
                _dragging = 0;
                SelectionChanged?.Invoke(Selected);
                return true;
            default:
                return _dragging != 0;
        }
    }

    internal bool DraggingHandle => _dragging != 0;

    /// <summary>De a un pedido por vez y siempre al último lugar del dedo.</summary>
    private async Task FollowAsync()
    {
        if (_selecting) return;
        _selecting = true;
        try
        {
            while (_dragTo is { } point && Selected is { } s && _strip is { } strip)
            {
                _dragTo = null;
                var (left, top, width, height) = strip.Area(s.Page);
                var at = ((float)Math.Clamp((point.X - left) / width, 0, 1), (float)Math.Clamp((point.Y - top) / height, 0, 1));
                await SelectAsync(s.Page, point.Handle == 1 ? at : s.From, point.Handle == 1 ? s.To : at);
            }
        }
        catch (Exception ex) when (ex is EngineRefusedException or EngineStoppedException)
        {
            // Queda lo que estaba elegido.
        }
        finally
        {
            _selecting = false;
        }
    }
}
