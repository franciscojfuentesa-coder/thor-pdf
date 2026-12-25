using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Views.Animations;
using Android.Widget;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;

namespace ThorPdf.Movil;

/// <summary>
/// Las páginas en vertical, con los gestos de siempre: arrastrar, lanzar, separar los dedos y tocar dos veces. Se dibuja solo lo que se ve y la
/// página vecina, de a una y empezando por la más cercana, como en Windows.
/// </summary>
internal sealed partial class PagesView : View, GestureDetector.IOnGestureListener, GestureDetector.IOnDoubleTapListener, ScaleGestureDetector.IOnScaleGestureListener
{
    private const float DoubleTapZoom = 2.5f;

    private sealed record Drawn(Bitmap Image, int Width, ReadingMode Mode);

    private readonly GestureDetector _gestures;
    private readonly ScaleGestureDetector _pinch;
    private readonly OverScroller _fling;
    private readonly Paint _paper = new(), _image = new(PaintFlags.FilterBitmap), _edge = new() { StrokeWidth = 1 };
    private readonly Dictionary<int, Drawn> _drawn = [];
    private readonly RectF _area = new();
    private readonly float _density;
    private readonly long _maxPixels, _budget;
    private PageStrip? _strip;
    private OpenedPdf? _pdf;
    private bool _busy, _pinching;
    private int _page = -1, _failedPage = -1;
    private (double From, double To, double X, double Y, long Start)? _zooming;

    public PagesView(Context context) : base(context)
    {
        _density = context.Resources!.DisplayMetrics!.Density;
        _gestures = new GestureDetector(context, this);
        _gestures.SetOnDoubleTapListener(this);
        _pinch = new ScaleGestureDetector(context, this) { QuickScaleEnabled = false };
        _fling = new OverScroller(context);
        var memory = new ActivityManager.MemoryInfo();
        ((ActivityManager)context.GetSystemService(Context.ActivityService)!).GetMemoryInfo(memory);
        _budget = Math.Clamp(memory.TotalMem / 80, 48L << 20, 160L << 20); // la misma regla de Windows
        _maxPixels = memory.TotalMem < 6L << 30 ? 8_000_000 : 16_000_000;
        Focusable = true;
        Recolor();
    }

    /// <summary>Página actual, desde 0.</summary>
    public event Action<int>? PageChanged;

    public event Action? Tapped;

    /// <summary>Se tocó una página: quien atiende dice si ahí había algo (un enlace). Si no, es un toque cualquiera.</summary>
    public Func<int, float, float, Task<bool>>? Touched { get; set; }

    public event Action<Exception>? Failed;

    public ReadingMode Mode { get; private set; }

    public Place? Place => _strip?.Current;

    internal PageStrip? Strip => _strip;

    /// <summary>Lo que se ve está dibujado a su tamaño definitivo.</summary>
    internal bool IsSharp => _strip is { } s && !_busy && !_pinching && _zooming is null && _fling.IsFinished && Wanted(s) is null;

    internal long CachedBytes => _drawn.Values.Sum(d => (long)d.Image.ByteCount);

    public void Show(OpenedPdf? pdf, Place? place = null)
    {
        StopMoving();
        foreach (var d in _drawn.Values) d.Image.Recycle();
        _drawn.Clear();
        _pdf = pdf;
        _page = _failedPage = -1;
        _marks = null;
        Unselect();
        _strip = pdf is null ? null : new PageStrip(pdf.Info.Pages, 8 * _density, 840 * _density);
        if (_strip is not null)
        {
            Fit();
            if (place is { } p) _strip.GoTo(p);
            Moved();
        }
        Invalidate();
    }

    public void SetMode(ReadingMode mode)
    {
        if (Mode == mode) return;
        Mode = mode;
        Recolor();
        DrawPending();
    }

    public void Recolor()
    {
        SetBackgroundColor(Palette.Of("Thor.Canvas"));
        _paper.Color = Mode switch // el papel de cada modo, igual que en Windows
        {
            ReadingMode.Sepia => new Color(0xF6, 0xEC, 0xD9),
            ReadingMode.Gray => new Color(0xE3, 0xE5, 0xE8),
            ReadingMode.Dark => new Color(0x1E, 0x1E, 0x1E),
            _ => Color.White,
        };
        _edge.Color = Palette.Of("Thor.Border");
        _edge.SetStyle(Paint.Style.Stroke);
        Invalidate();
    }

    public void GoToPage(int page)
    {
        if (_strip is null) return;
        StopMoving();
        _strip.GoToPage(page);
        Moved();
    }

    /// <summary>Lleva a un punto de una página, si no está ya a la vista.</summary>
    public void Reveal(int page, HitRect at)
    {
        if (_strip is null) return;
        StopMoving();
        _strip.Reveal(page, at.X, at.Y);
        Moved();
    }

    public void GoTo(Place place)
    {
        if (_strip is null) return;
        StopMoving();
        _strip.GoTo(place with { Zoom = _strip.Zoom });
        Moved();
    }

    private void Fit() => _strip?.Resize(Width, Height, PaddingTop, PaddingBottom);

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        StopMoving();
        Fit();
        Moved();
    }

    public override void SetPadding(int left, int top, int right, int bottom)
    {
        if ((PaddingTop, PaddingBottom) == (top, bottom)) return;
        base.SetPadding(left, top, right, bottom);
        Fit();
        Moved();
    }

    // ---------------------------------------------------------------- Dibujo

    protected override void OnDraw(Canvas canvas)
    {
        if (_strip is not { } strip) return;
        var (first, last) = strip.Visible;
        for (int i = first; i <= last; i++)
        {
            var (left, top, width, height) = strip.Area(i);
            _area.Set((float)left, (float)top, (float)(left + width), (float)(top + height));
            // Mientras llega la imagen a su tamaño se ve la anterior estirada: nunca un salto a blanco.
            if (_drawn.TryGetValue(i, out var d)) canvas.DrawBitmap(d.Image, null, _area, _image);
            else canvas.DrawRect(_area, _paper);
            canvas.DrawRect(_area, _edge);
            DrawMarks(canvas, i, left, top, width, height);
        }
        DrawHandles(canvas);
    }

    private void Moved()
    {
        if (_strip is not { } strip) return;
        Invalidate();
        if (strip.CurrentPage != _page)
        {
            _page = strip.CurrentPage;
            ContentDescription = L.F($"Página {_page + 1} de {strip.Count}");
            PageChanged?.Invoke(_page);
        }
        DrawPending();
    }

    /// <summary>La página más urgente que todavía no está dibujada a su tamaño: primero las visibles y después las vecinas.</summary>
    private (int Page, int Width, int Height)? Wanted(PageStrip strip)
    {
        var (first, last) = strip.Visible;
        int current = Math.Clamp(strip.CurrentPage, first, last);
        for (int away = 0; away <= Math.Max(last - current, current - first); away++)
        {
            if (current + away <= last && Missing(current + away) is { } next) return next;
            if (away > 0 && current - away >= first && Missing(current - away) is { } previous) return previous;
        }
        foreach (int page in strip.Neighbours(_maxPixels, _budget)) if (Missing(page) is { } neighbour) return neighbour; // así pasar de página no espera
        return null;

        (int, int, int)? Missing(int page)
        {
            var (width, height) = strip.RenderSize(page, _maxPixels);
            return page == _failedPage || (_drawn.TryGetValue(page, out var d) && d.Width == width && d.Mode == Mode) ? null : (page, width, height);
        }
    }

    private void DrawPending()
    {
        if (_busy || _pinching || _zooming is not null || _strip is not { } strip || _pdf is not { } pdf || Wanted(strip) is not { } next) return;
        _busy = true;
        _ = DrawAsync(pdf, next.Page, next.Width, next.Height, Mode);
    }

    private async Task DrawAsync(OpenedPdf pdf, int page, int width, int height, ReadingMode mode)
    {
        try
        {
            var image = await pdf.RenderAsync(page, width, height, mode);
            if (image is null && pdf == _pdf && !pdf.Available) return;
            if (image is null || pdf != _pdf) image?.Recycle(); // se cambió de documento mientras se dibujaba: ahora falta dibujar el que se ve
            else
            {
                if (_drawn.Remove(page, out var before)) before.Image.Recycle();
                _drawn[page] = new Drawn(image, width, mode);
                Trim();
                Invalidate();
            }
        }
        catch (EngineRefusedException)
        {
            if (pdf == _pdf) _failedPage = page; // una página dañada queda en blanco; las demás se siguen leyendo
        }
        catch (Exception ex)
        {
            if (pdf == _pdf)
            {
                Failed?.Invoke(ex);
                return;
            }
        }
        finally
        {
            _busy = false;
        }
        DrawPending();
    }

    /// <summary>Se sueltan las más lejanas hasta caber en el tope; a igual distancia, las de arriba. Las visibles se quedan siempre.</summary>
    private void Trim()
    {
        if (_strip is not { } strip) return;
        var (first, last) = strip.Visible;
        long total = CachedBytes;
        foreach (int page in _drawn.Keys.Where(p => p < first || p > last).OrderByDescending(p => Math.Max(first - p, p - last)).ThenBy(p => p).ToList())
        {
            if (total <= _budget) return;
            total -= _drawn[page].Image.ByteCount;
            _drawn[page].Image.Recycle();
            _drawn.Remove(page);
        }
    }

    /// <summary>Android pide memoria, o la aplicación dejó de verse.</summary>
    public void ReleaseMemory()
    {
        PayloadPool.Clear();
        if (_strip is not { } strip) return;
        var (first, last) = strip.Visible;
        foreach (int page in _drawn.Keys.Where(p => p < first || p > last).ToList())
        {
            _drawn[page].Image.Recycle();
            _drawn.Remove(page);
        }
    }

    // ---------------------------------------------------------------- Gestos

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || _strip is null) return false;
        Parent?.RequestDisallowInterceptTouchEvent(true);
        if (DragHandle(e)) return true;
        _pinch.OnTouchEvent(e);
        _gestures.OnTouchEvent(e);
        return true;
    }

    private void StopMoving()
    {
        _fling.ForceFinished(true);
        _zooming = null;
    }

    public bool OnDown(MotionEvent e)
    {
        StopMoving();
        DrawPending();
        return true;
    }

    public bool OnScroll(MotionEvent? from, MotionEvent to, float dx, float dy)
    {
        if (_strip is null || _pinching) return false;
        _strip.ScrollTo(_strip.X + dx, _strip.Y + dy);
        Moved();
        return true;
    }

    public bool OnFling(MotionEvent? from, MotionEvent to, float vx, float vy)
    {
        if (_strip is null || _pinching) return false;
        _fling.Fling((int)_strip.X, (int)_strip.Y, -(int)vx, -(int)vy, 0, (int)_strip.MaxX, 0, (int)Math.Min(int.MaxValue, _strip.MaxY));
        PostInvalidateOnAnimation();
        return true;
    }

    /// <summary>Un paso de la animación por cuadro. En reposo no hay ninguno.</summary>
    public override void ComputeScroll()
    {
        if (_strip is null) return;
        if (_zooming is { } z)
        {
            double t = Math.Min(1, (AnimationUtils.CurrentAnimationTimeMillis() - z.Start) / 200.0), eased = 1 - (1 - t) * (1 - t);
            if (t >= 1) _zooming = null;
            _strip.ZoomTo(z.From + (z.To - z.From) * eased, z.X, z.Y);
            Moved();
            if (t < 1) PostInvalidateOnAnimation();
        }
        else if (_fling.ComputeScrollOffset())
        {
            _strip.ScrollTo(_fling.CurrX, _fling.CurrY);
            Moved();
            PostInvalidateOnAnimation();
        }
    }

    /// <summary>
    /// Se acerca al levantar el dedo del segundo toque. Hacerlo en OnDoubleTap no sirve: Android llama después a OnDown por ese mismo toque, y poner el dedo
    /// detiene cualquier movimiento.
    /// </summary>
    public bool OnDoubleTapEvent(MotionEvent e)
    {
        if (_strip is null || _pinching || e.ActionMasked != MotionEventActions.Up) return false;
        double to = _strip.Zoom > 1.05 ? 1 : DoubleTapZoom;
        _zooming = (_strip.Zoom, to, e.GetX(), e.GetY(), AnimationUtils.CurrentAnimationTimeMillis());
        PostInvalidateOnAnimation();
        return true;
    }

    public bool OnScaleBegin(ScaleGestureDetector detector)
    {
        if (_strip is null) return false;
        StopMoving();
        _pinching = true;
        return true;
    }

    public bool OnScale(ScaleGestureDetector detector)
    {
        if (_strip is null) return false;
        _strip.ZoomTo(_strip.Zoom * detector.ScaleFactor, detector.FocusX, detector.FocusY);
        Moved();
        return true;
    }

    public void OnScaleEnd(ScaleGestureDetector detector)
    {
        _pinching = false;
        DrawPending(); // recién ahora se vuelve a dibujar con nitidez
    }

    public bool OnSingleTapConfirmed(MotionEvent e)
    {
        if (Selected is not null) Unselect();
        else _ = TouchAsync(e.GetX(), e.GetY());
        return true;
    }

    private async Task TouchAsync(float x, float y)
    {
        if (Touched is { } touched && _strip?.PointAt(x, y) is { } at && await touched(at.Page, at.X, at.Y)) return;
        Tapped?.Invoke();
    }

    public bool OnDoubleTap(MotionEvent e) => false;
    public bool OnSingleTapUp(MotionEvent e) => false;
    public void OnLongPress(MotionEvent e) => SelectWord(e.GetX(), e.GetY());
    public void OnShowPress(MotionEvent e) { }

    /// <summary>La rueda de un mouse o el panel táctil de un teclado; con Ctrl, acerca.</summary>
    public override bool OnGenericMotionEvent(MotionEvent? e)
    {
        if (_strip is null || e?.Action != MotionEventActions.Scroll) return base.OnGenericMotionEvent(e);
        StopMoving();
        float up = e.GetAxisValue(Axis.Vscroll), right = e.GetAxisValue(Axis.Hscroll);
        if ((e.MetaState & MetaKeyStates.CtrlOn) != 0) _strip.ZoomTo(_strip.Zoom * Math.Pow(1.15, up), e.GetX(), e.GetY());
        else _strip.ScrollTo(_strip.X + right * 64 * _density, _strip.Y - up * 64 * _density);
        Moved();
        return true;
    }

    public override bool OnKeyDown(Keycode key, KeyEvent? e)
    {
        if (_strip is null) return base.OnKeyDown(key, e);
        double screen = (Height - PaddingTop - PaddingBottom) * 0.9, line = 48 * _density;
        double? y = key switch
        {
            Keycode.PageDown or Keycode.Space => _strip.Y + screen,
            Keycode.PageUp => _strip.Y - screen,
            Keycode.DpadDown => _strip.Y + line,
            Keycode.DpadUp => _strip.Y - line,
            Keycode.MoveHome => 0,
            Keycode.MoveEnd => _strip.MaxY,
            _ => null,
        };
        if (y is null) return base.OnKeyDown(key, e);
        StopMoving();
        _strip.ScrollTo(_strip.X, y.Value);
        Moved();
        return true;
    }
}
