#if THOR_PRUEBAS
using System.Globalization;
using System.Text;
using Android.AccessibilityServices;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using ThorPdf.Core;

namespace ThorPdf.Movil;

/// <summary>Lo de la segunda versión: buscar, elegir texto, índice, miniaturas, enlaces, atrás y adelante, recientes, varios documentos y tableta.</summary>
public sealed partial class Pruebas
{
    private void Reading()
    {
        Try("Buscar sin tildes, con lista de resultados", Searches);
        Try("Elegir texto con el dedo y copiarlo", Selects);
        Try("El índice lleva a su página", Outlines);
        Try("Las miniaturas se dibujan, llevan a su página y se liberan", Thumbnails);
        Try("Enlaces: los internos se siguen, los externos se preguntan", Links);
        Try("Atrás y adelante", BackAndForward);
        Try("Varios documentos: cada uno en su lugar y con un solo motor", Several);
        Try("Recuerda dónde iba cada documento, y se puede borrar", Remembers);
        Try("Otra aplicación pide abrir un PDF, y THOR vuelve con lo abierto si Android lo cerró", OpensFromOutside);
        Try("En una tableta, el panel va al lado de la lectura", Tablet);
    }

    /// <summary>Doce páginas ficticias con texto acentuado, índice de dos niveles y dos enlaces en la primera.</summary>
    internal static byte[] Sample(int pages = 12)
    {
        var file = new MemoryStream();
        var at = new List<long>();
        void Write(string s) => file.Write(Encoding.Latin1.GetBytes(s));
        void Object(string body)
        {
            at.Add(file.Position);
            Write($"{at.Count} 0 obj\n{body}\nendobj\n");
        }
        int Page(int i) => 10 + 2 * i; // número de objeto
        Write("%PDF-1.7\n");
        Object("<< /Type /Catalog /Pages 2 0 R /Outlines 4 0 R >>");
        Object($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(i => $"{Page(i)} 0 R"))}] >>");
        Object("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        Object("<< /Type /Outlines /First 5 0 R /Last 7 0 R /Count 3 >>");
        Object($"<< /Title (Comienzo) /Parent 4 0 R /Next 7 0 R /First 6 0 R /Last 6 0 R /Count 1 /Dest [{Page(0)} 0 R /Fit] >>");
        Object($"<< /Title (Detalle) /Parent 5 0 R /Dest [{Page(4)} 0 R /Fit] >>");
        Object($"<< /Title (Anexos) /Parent 4 0 R /Prev 5 0 R /Dest [{Page(9)} 0 R /Fit] >>");
        Object($"<< /Type /Annot /Subtype /Link /Border [0 0 0] /Rect [50 500 300 540] /Dest [{Page(6)} 0 R /Fit] >>");
        Object("<< /Type /Annot /Subtype /Link /Border [0 0 0] /Rect [50 400 300 440] /A << /S /URI /URI (https://ejemplo.invalid/guia) >> >>");
        for (int i = 0; i < pages; i++)
        {
            string text = $"BT /F1 24 Tf 50 750 Td (P\u00e1gina ficticia {i + 1}) Tj 0 -50 Td (Educaci\u00f3n y canci\u00f3n) Tj ET\n" + (i == 0 ? "BT /F1 24 Tf 50 510 Td (Ver los anexos) Tj 0 -100 Td (Sitio de ejemplo) Tj ET\n" : "");
            Object($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {Page(i) + 1} 0 R{(i == 0 ? " /Annots [8 0 R 9 0 R]" : "")} >>");
            Object($"<< /Length {text.Length} >>\nstream\n{text}\nendstream");
        }
        long table = file.Position;
        Write($"xref\n0 {at.Count + 1}\n0000000000 65535 f \n");
        foreach (long o in at) Write(o.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        Write($"trailer\n<< /Size {at.Count + 1} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");
        return file.ToArray();
    }

    private void OpenSample(string title, string address = "")
    {
        var file = Give(Sample());
        OnWindow(() => { _ = _window.OpenAsync(file, title, address); });
        Until(() => _window.Pdf?.Title == title, "No abrió " + title);
        Sharp();
    }

    /// <summary>Un punto de una página (en puntos PDF, desde abajo) en la pantalla.</summary>
    private (float X, float Y) Where(int page, double x, double y) => OnWindow(() =>
    {
        var (left, top, width, height) = Strip.Area(page);
        var corner = new int[2];
        _window.Pages.GetLocationOnScreen(corner);
        return ((float)(corner[0] + left + x / 595 * width), (float)(corner[1] + top + (842 - y) / 842 * height));
    });

    private void Tap((float X, float Y) at)
    {
        long down = SystemClock.UptimeMillis();
        Touch(MotionEventActions.Down, down, at);
        Thread.Sleep(40);
        Touch(MotionEventActions.Up, down, at);
        Thread.Sleep(450); // más que la espera del doble toque
    }

    private void Back()
    {
        UiAutomation!.PerformGlobalAction(GlobalAction.Back); // el gesto de verdad, no una llamada al método
        Thread.Sleep(400);
        WaitForIdleSync();
    }

    private void Searches()
    {
        OpenSample("Muestra.pdf");
        OnWindow(() => _window.ShowSearch(true));
        OnWindow(() => _window.Search("educacion"));
        Until(() => _window.Results is { Finished: true }, "La búsqueda no terminó");
        Check(OnWindow(() => _window.Results!.Items.Count) == 12, $"Coincidencias: {OnWindow(() => _window.Results!.Items.Count)}");
        Check(OnWindow(() => _window.Results!.Items.All(i => i.Excerpt?.Text.Contains("Educación", StringComparison.Ordinal) == true)), "El texto que rodea");
        for (int i = 0; i < 5; i++) OnWindow(() => _window.Step(1));
        Sharp();
        Check(OnWindow(() => Strip.Visible.First <= 5 && Strip.Visible.Last >= 5 && _window.Found == "6 / 12"), $"Sexta coincidencia: «{OnWindow(() => _window.Found)}», página {OnWindow(() => Strip.CurrentPage)}");
        Shot("buscar");
        OnWindow(() => _window.ShowPanel(true, MainActivity.PanelTab.Results));
        Until(() => _window.PanelList.ChildCount > 3, "La lista está vacía");
        Shot("resultados");
        OnWindow(() => _window.PanelList.PerformItemClick(null, 0, 0));
        Until(() => !_window.PanelShown && _window.Found == "1 / 12", "Tocar un resultado");
        OnWindow(() => _window.Search("nada-de-esto"));
        Until(() => _window.Results is { Finished: true }, "La segunda búsqueda no terminó");
        Check(OnWindow(() => _window.Found) == L.T("Sin resultados"), OnWindow(() => _window.Found));
        OnWindow(() => _window.ShowSearch(false));
        Check(OnWindow(() => _window.Results) is null, "Cerrar la búsqueda la olvida");

        OnWindow(() => { _ = _window.OpenAsync(Give(ThorPdf.Core.Pdf.TestDocument.Build(500)), "Quinientas.pdf"); });
        Until(() => _window.Pdf?.Title == "Quinientas.pdf", "No abrió");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        OnWindow(() => _window.ShowSearch(true));
        OnWindow(() => _window.Search("invernaderos"));
        Until(() => _window.Results is { Finished: true }, "No terminó", 120);
        Say($"[MEDICION] Buscar en 500 páginas: {clock.ElapsedMilliseconds} ms, {OnWindow(() => _window.Results!.Items.Count)} coincidencias.");
        Check(OnWindow(() => _window.Results!.Items.Count) > 0, "Sin coincidencias");
        CloseAll();
    }

    private void Selects()
    {
        OpenSample("Muestra.pdf");
        var word = Where(0, 90, 708);
        long down = SystemClock.UptimeMillis();
        Touch(MotionEventActions.Down, down, word);
        Thread.Sleep(900);
        Touch(MotionEventActions.Up, down, word);
        Until(() => _window.Pages.Selected is not null, "Mantener el dedo no eligió nada", 10);
        Check(OnWindow(() => _window.Pages.Selected!.Text.Text).Trim() == "Educación", $"Elegido: «{OnWindow(() => _window.Pages.Selected!.Text.Text)}»");
        Check(OnWindow(() => _window.SelectionActions) is not null, "Faltan las acciones");
        Shot("seleccion");

        var handle = OnWindow(() =>
        {
            var corner = new int[2];
            _window.Pages.GetLocationOnScreen(corner);
            var to = _window.Pages.Handles!.Value.To;
            return (to.X + corner[0], to.Y + corner[1] + 20);
        });
        var end = Where(0, 260, 700);
        Drag(handle, (end.X, handle.Item2), 20);
        Until(() => _window.Pages.Selected?.Text.Text.Trim() == "Educación y canción", $"Agrandar: «{OnWindow(() => _window.Pages.Selected?.Text.Text)}»", 10);
        string copied = OnWindow(_window.CopySelection);
        Check(copied.Trim() == "Educación y canción", copied);
        Check(OnWindow(() => _window.Pages.Selected) is null, "Al copiar se suelta la selección");
        string clip = OnWindow(() => ((ClipboardManager)_window.GetSystemService(Context.ClipboardService)!).PrimaryClip?.GetItemAt(0)?.Text ?? "");
        Check(clip == copied, $"Portapapeles: «{clip}»");
        OnWindow(_window.SelectPage);
        Until(() => _window.Pages.Selected?.Text.Text.Contains("Sitio de ejemplo", StringComparison.Ordinal) == true, "Seleccionar la página", 10);
        OnWindow(_window.Pages.Unselect);
        CloseAll();
    }

    private void Outlines()
    {
        OpenSample("Muestra.pdf");
        OnWindow(() => _window.ShowPanel(true, MainActivity.PanelTab.Outline));
        Until(() => _window.Outline.Length == 3 && _window.PanelList.ChildCount == 3, "El índice tiene tres entradas");
        Shot("indice");
        OnWindow(() => _window.PanelList.PerformItemClick(null, 2, 2));
        Until(() => Strip.CurrentPage == 9 && !_window.PanelShown, "«Anexos» está en la página 10");
        CloseAll();
        Open(ThorPdf.Core.Pdf.TestDocument.Build(3), "Sin índice.pdf");
        Until(() => _window.Pdf is not null, "No abrió");
        OnWindow(() => _window.ShowPanel(true, MainActivity.PanelTab.Outline));
        Thread.Sleep(500);
        Check(OnWindow(() => _window.Outline.Length) == 0, "No tiene índice");
        CloseAll();
    }

    private void Thumbnails()
    {
        OpenSample("Muestra.pdf");
        OnWindow(() => _window.ShowPanel(true, MainActivity.PanelTab.Pages));
        Until(() => _window.ThumbCount >= 6, "Las miniaturas no aparecieron", 20);
        Shot("miniaturas");
        Say($"[MEDICION] {OnWindow(() => _window.ThumbCount)} miniaturas: {OnWindow(() => _window.ThumbBytes) >> 10} KB.");
        Check(OnWindow(() => _window.ThumbBytes) < 24 << 20, "Ocupan demasiado");
        OnWindow(() => _window.ShowPanel(false));
        Check(OnWindow(() => _window.ThumbCount) == 0, "Al cerrar se liberan");
        CloseAll();
    }

    private void Links()
    {
        OpenSample("Muestra.pdf");
        Tap(Where(0, 150, 520));
        Until(() => Strip.CurrentPage == 6, $"El enlace lleva a la página 7, no a la {OnWindow(() => Strip.CurrentPage) + 1}", 10);
        Back();
        Check(OnWindow(() => Strip.CurrentPage) == 0 && OnWindow(() => _window.Pdf) is not null, "Atrás vuelve a la página del enlace");
        Sharp();
        Tap(Where(0, 150, 420));
        Until(() => _window.Asking is { IsShowing: true }, "El enlace externo no preguntó", 10);
        Shot("enlace");
        OnWindow(() => _window.Asking!.Dismiss());
        Tap(Where(0, 400, 300));
        Check(OnWindow(() => Strip.CurrentPage) == 0, "Tocar donde no hay nada no mueve la lectura");
        CloseAll();
    }

    private void BackAndForward()
    {
        OpenSample("Muestra.pdf");
        OnWindow(() => _window.JumpTo(4));
        OnWindow(() => _window.JumpTo(9));
        OnWindow(_window.GoBack);
        Check(OnWindow(() => Strip.CurrentPage) == 4, "Atrás: a la 5");
        OnWindow(_window.GoBack);
        Check(OnWindow(() => Strip.CurrentPage) == 0, "Atrás: a la 1");
        OnWindow(_window.GoForward);
        OnWindow(_window.GoForward);
        Check(OnWindow(() => Strip.CurrentPage) == 9, "Adelante: a la 10");
        Back();
        Check(OnWindow(() => _window.Pdf) is null && !OnWindow(() => _window.IsFinishing), "El gesto de atrás cierra el documento, no THOR, sin recorrer los saltos");
    }

    private void Several()
    {
        OpenSample("Uno.pdf");
        OnWindow(() => _window.JumpTo(7));
        OpenSample("Dos.pdf");
        Check(OnWindow(() => _window.Sessions.Count) == 2 && OnWindow(() => _window.Sessions[0].Pdf.Engine) is null, "El que no se mira no debe tener motor");
        Shot("dos-documentos");
        OnWindow(() => _window.Switch(_window.Sessions[0]));
        Check(OnWindow(() => _window.Pdf!.Title) == "Uno.pdf" && OnWindow(() => Strip.CurrentPage) == 7, "Vuelve a su documento y a su página");
        Sharp();
        Check(OnWindow(() => _window.Pdf!.Restarts) == 0, "Volver no es una caída");
        for (int i = 0; i < 9; i++) // cambiar mientras se dibuja no deja en blanco el que queda a la vista
        {
            OnWindow(() => _window.Switch(_window.Sessions[0]));
            Thread.Sleep(60 * i);
        }
        Sharp(20);
        for (int i = 0; i < MainActivity.MostOpened + 1; i++) OpenSample($"Otro {i}.pdf");
        Check(OnWindow(() => _window.Sessions.Count) == MainActivity.MostOpened, "Hay un tope");
        var used = Used();
        Say($"[MEDICION] {MainActivity.MostOpened} documentos abiertos: ventana {used.App} MB, motor {used.Engine} MB (PSS).");
        int engines = Shell("ps -A -o PID,NAME").Split('\n').Count(l => l.Contains("EngineService", StringComparison.Ordinal));
        Check(engines <= 2, $"Motores en marcha: {engines}"); // el que se mira y, a lo más, uno que está terminando
        CloseAll();
    }

    private void Remembers()
    {
        const string Address = "content://prueba.ficticia/uno";
        OpenSample("Recordado.pdf", Address);
        OnWindow(() => _window.JumpTo(8));
        CloseAll();
        Check(OnWindow(() => _window.Recents.Find(Address)?.Place.Page) == 8, "No quedó anotado");
        string saved = File.ReadAllText(System.IO.Path.Combine(_app.NoBackupFilesDir!.AbsolutePath, "recientes.json"));
        Check(RecentPdfs.Load(saved).Find(Address)?.Place.Page == 8 && !saved.Contains("ficticia 9", StringComparison.Ordinal), "En el archivo, el lugar y nada del contenido");
        OpenSample("Recordado.pdf", Address);
        Check(OnWindow(() => Strip.CurrentPage) == 8, "Al abrirlo de nuevo sigue en la página 9");
        CloseAll();
        OnWindow(() =>
        {
            _window.Recents.Clear();
            _window.ShowRecents();
        });
        OpenSample("Recordado.pdf", Address);
        Check(OnWindow(() => Strip.CurrentPage) == 0, "Borrada la lista, empieza por el comienzo");
        CloseAll();
        // Como se verán los que Android deja volver a abrir.
        OnWindow(() =>
        {
            _window.Recents.Put(new RecentPdf("content://prueba.ficticia/a", "Contrato de ejemplo.pdf", new Place(11, 0, 0.5, 1), default, true));
            _window.Recents.Put(new RecentPdf("content://prueba.ficticia/b", "Manual ficticio.pdf", new Place(2, 0, 0.5, 1), default, true));
            _window.ShowRecents();
        });
        Shot("recientes");
        OnWindow(() =>
        {
            _window.Recents.Clear();
            _window.ShowRecents();
        });
    }

    private void OpenFromOutside(string name)
    {
        var ask = new Intent(Intent.ActionView).SetClassName(_app, "thorpdf.MainActivity").SetDataAndType(PruebasDocumentos.Address(name), "application/pdf")!.AddFlags(ActivityFlags.NewTask | ActivityFlags.GrantReadUriPermission);
        _app.StartActivity(ask);
        Until(() => _window.Pdf?.Title == name, "No abrió " + name);
        Sharp();
    }

    /// <summary>Algo que hace que Android destruya la ventana y cree otra.</summary>
    private void Remade(Action change)
    {
        var before = _window;
        using var watch = AddMonitor("thorpdf.MainActivity", null, false)!;
        change();
        Until(() => watch.LastActivity is MainActivity now && !ReferenceEquals(now, before), "No volvió a crearse", 20);
        while (!ReferenceEquals(_window, watch.LastActivity)) // al cambiar tamaño y densidad, Android puede rehacerla más de una vez
        {
            _window = (MainActivity)watch.LastActivity!;
            Thread.Sleep(1500);
        }
        RemoveMonitor(watch);
    }

    private void OpensFromOutside()
    {
        OpenFromOutside("Desde fuera.pdf");
        OpenFromOutside("Segundo.pdf");
        OnWindow(() => _window.JumpTo(23));
        Check(OnWindow(() => _window.Sessions.Count) == 2, "Se agrega a lo que ya estaba abierto");

        // Lo mismo que hace Android al cerrar una aplicación para liberar memoria: guarda su estado, la destruye y la crea otra vez.
        Remade(() => OnWindow(() => _window.Recreate()));
        Until(() => _window.Sessions.Count == 2 && _window.Pdf?.Title == "Segundo.pdf", "No volvieron los documentos");
        Sharp();
        Check(OnWindow(() => Strip.CurrentPage) == 23, $"Volvió en la página {OnWindow(() => Strip.CurrentPage) + 1}, no en la 24");

        // Y otra vez cuando la nueva todavía no termina de abrirlos.
        Remade(() =>
        {
            using var next = AddMonitor("thorpdf.MainActivity", null, false)!;
            OnWindow(() => _window.Recreate());
            var early = (MainActivity?)WaitForMonitorWithTimeout(next, 20000) ?? throw new TimeoutException("No volvió a crearse la primera vez");
            OnWindow(early.Recreate);
        });
        Until(() => _window.Sessions.Count == 2 && _window.Pdf?.Title == "Segundo.pdf", "Se perdieron documentos al rehacerse dos veces");
        Sharp();
        CloseAll();
        OnWindow(() =>
        {
            _window.Recents.Clear();
            _window.ShowRecents();
        });
    }

    private void Tablet()
    {
        OpenFromOutside("Muestra.pdf");
        try
        {
            Remade(() =>
            {
                Shell("wm size 1200x1920");
                Shell("wm density 200"); // 960 dp de ancho: una tableta mediana
            });
            Until(() => _window.Sessions.Count == 1 && _window.Pdf?.Title == "Muestra.pdf", "No volvió el documento");
            Until(() => _window.Wide, "No pasó a pantalla ancha", 20);
            OnWindow(() => _window.ShowPanel(true, MainActivity.PanelTab.Outline));
            Until(() => _window.Pages.Left > 0 && _window.Pages.Left >= _window.PanelView.Right - 1, "El panel tapa la lectura", 10);
            Until(() => _window.Outline.Length == 3, "Índice");
            Until(() => _window.PanelView.Top >= _window.BarBottom, $"La barra tapa las pestañas del panel: {OnWindow(() => _window.PanelView.Top)} y {OnWindow(() => _window.BarBottom)}", 10);
            Sharp();
            Shot("tableta");
            OnWindow(() => _window.PanelList.PerformItemClick(null, 1, 1));
            Until(() => Strip.CurrentPage == 4 && _window.PanelShown, "En una tableta el panel queda a la vista", 10);
        }
        finally
        {
            Remade(() =>
            {
                Shell("wm size reset");
                Shell("wm density reset");
            });
        }
        Until(() => _window.Sessions.Count == 1 && _window.Pdf is not null, "No volvió el documento al tamaño de teléfono");
        Sharp();
        Until(() => !_window.Wide, "No volvió al tamaño de teléfono", 20);
        Check(OnWindow(() => Strip.CurrentPage) == 4, "Cambiar de tamaño conserva la página");
        CloseAll();
    }

    private void CloseAll()
    {
        for (int i = 0; i < 80 && OnWindow(() => _window.Pdf) is not null; i++) OnWindow(_window.OnBackPressed);
        Check(OnWindow(() => _window.Pdf) is null && OnWindow(() => _window.Sessions.Count) == 0, "Quedó un documento abierto");
    }
}
#endif
