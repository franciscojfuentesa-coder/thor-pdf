using System.Collections.ObjectModel;
using System.Diagnostics;
using ThorPdf.App.Engine;
using ThorPdf.Core;
using ThorPdf.Core.Ipc;

namespace ThorPdf.App.ViewModels;

/// <summary>Un resultado de la búsqueda en la lista del panel: la página y el texto que lo rodea.</summary>
/// <param name="Index">Número de coincidencia en el documento, desde 0.</param>
public sealed record SearchResult(int Index, int Page, string Text, int Start, int Length)
{
    public string PageText => L.F($"Página {Page + 1}");
    public string Before => Text[..Start];
    public string Match => Text.Substring(Start, Length);
    public string After => Text[(Start + Length)..];
    public string AccessibleName => PageText + ": " + Text;
}

/// <summary>
/// Buscar en el documento: página por página, sin bloquear la ventana. Los rectángulos se dibujan solo en las páginas que están en
/// pantalla y la lista guarda texto de las primeras <see cref="Limits.MaxSearchListed"/>, así un documento enorme no llena la memoria.
/// </summary>
public sealed partial class DocumentViewModel
{
    private readonly List<(int Page, int Match)> _matches = [];
    private CancellationTokenSource? _searchCts;
    private int _currentMatch = -1;
    private int _pagesWithMatches;
    private bool _isSearchOpen, _matchCase, _matchAccents, _isSearching;
    private string _searchStatus = "", _searchSummary = "";
    private SearchResult? _selectedResult;

    public bool IsSearchOpen { get => _isSearchOpen; set => Set(ref _isSearchOpen, value); }
    public bool MatchCase { get => _matchCase; set => Set(ref _matchCase, value); }

    /// <summary>«pagina» no encuentra «página». Apagado, las tildes dan lo mismo (la «ñ» nunca).</summary>
    public bool MatchAccents { get => _matchAccents; set => Set(ref _matchAccents, value); }

    /// <summary>Junto al cuadro de búsqueda: por cuál va, o cuánto falta.</summary>
    public string SearchStatus { get => _searchStatus; private set => Set(ref _searchStatus, value); }

    /// <summary>Sobre la lista: cuántas coincidencias hay y en cuántas páginas.</summary>
    public string SearchSummary { get => _searchSummary; private set => Set(ref _searchSummary, value); }

    public bool IsSearching { get => _isSearching; private set => Set(ref _isSearching, value); }

    public ObservableCollection<SearchResult> Results { get; } = [];

    /// <summary>El resultado en que se está, marcado en la lista (null si no tiene lugar en ella).</summary>
    public SearchResult? SelectedResult { get => _selectedResult; private set => Set(ref _selectedResult, value); }

    public string? SearchQuery { get; private set; }
    private (bool Case, bool Accents) _searchedWith;

    /// <summary>Lo que se pide es lo que ya está buscado: Enter pasa al siguiente en vez de empezar de nuevo.</summary>
    public bool IsCurrentSearch(string query) => query == SearchQuery && (MatchCase, MatchAccents) == _searchedWith;

    /// <summary>
    /// Busca página por página sin bloquear la interfaz. <paramref name="firstHit"/> se llama con la primera coincidencia. Una búsqueda
    /// nueva detiene la anterior. Eso no cancela la solicitud en curso al motor (desincronizaría el canal): se detiene entre páginas.
    /// </summary>
    public async Task SearchAsync(string query, Action firstHit)
    {
        ClearSearch();
        query = query.Trim();
        if (query.Length == 0 || _client is null) return;
        if (query.Length > Limits.MaxSearchQueryChars) query = query[..Limits.MaxSearchQueryChars];

        var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _searchCts = cts;
        SearchQuery = query;
        var (matchCase, matchAccents) = _searchedWith = (MatchCase, MatchAccents);

        _searching++;
        IsSearching = true;
        bool listing = true;
        var clock = Stopwatch.StartNew();
        long shown = -1000;
        try
        {
            for (int i = 0; i < Pages.Count && _matches.Count < Limits.MaxSearchMatches; i++)
            {
                if (clock.ElapsedMilliseconds - shown >= 100) // diez veces por segundo basta: escribirlo en cada página costaba más que buscar
                {
                    shown = clock.ElapsedMilliseconds;
                    SearchStatus = L.F($"Buscando… página {i + 1} de {Pages.Count} · {_matches.Count} coincidencias");
                    SearchSummary = SearchStatus;
                }
                if (_client is not { IsFaulted: false } client) return;
                int room = listing ? Math.Min(Limits.MaxSearchListed - Results.Count, Limits.MaxSearchExcerptsPerPage) : 0;
                var hits = await client.SearchPageAsync(new SearchPageRequest(i, query, matchCase, false, !matchAccents, room), _lifetime.Token);
                if (cts.IsCancellationRequested) return;
                if (hits.MatchCount == 0) continue;

                var page = Pages[i];
                page.SearchHits = hits.Rects;
                int first = _matches.Count;
                for (int m = 0; m < hits.MatchCount; m++) _matches.Add((i, m));
                for (int m = 0; m < hits.Excerpts.Length; m++)
                {
                    var e = hits.Excerpts[m];
                    Results.Add(new SearchResult(first + m, i, e.Text, e.Start, e.Length));
                }
                listing &= hits.Excerpts.Length == hits.MatchCount; // la lista no se salta coincidencias: termina donde deja de tener texto
                _pagesWithMatches++;
                ShowHighlights(page);
                if (_currentMatch < 0)
                {
                    SetCurrentMatch(0);
                    firstHit();
                }
            }
            FinishSearch(stopped: false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
        }
        catch (EngineErrorException ex)
        {
            if (_searchCts == cts) SearchSummary = SearchStatus = L.T("Error en la búsqueda: ") + ex.Message;
        }
        catch (EngineFaultedException ex)
        {
            MarkEngineStopped(ex.Message);
        }
        finally
        {
            _searching--;
            if (_searchCts == cts) IsSearching = false; // si no, ya es de la búsqueda siguiente
        }
    }

    /// <summary>Detiene la búsqueda y conserva lo encontrado.</summary>
    public void StopSearch()
    {
        if (!IsSearching) return;
        _searchCts?.Cancel();
        IsSearching = false;
        FinishSearch(stopped: true);
    }

    /// <summary>Cambió el idioma: los textos se arman de nuevo.</summary>
    private void RefreshSearchTexts()
    {
        if (SearchQuery is not null && !IsSearching) FinishSearch(_searchStopped);
        if (Results.Count > 0) System.Windows.Data.CollectionViewSource.GetDefaultView(Results).Refresh(); // «Página N» de cada uno
    }

    private bool _searchStopped;

    private void FinishSearch(bool stopped)
    {
        _searchStopped = stopped;
        IsSearching = false;
        ShowPosition();
        string most = Limits.MaxSearchMatches.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);
        string total = _matches.Count switch
        {
            0 => L.T("Sin coincidencias"),
            >= Limits.MaxSearchMatches => L.F($"Más de {most} coincidencias: busque algo más preciso."),
            1 => L.T("1 coincidencia"),
            _ => L.F($"{_matches.Count} coincidencias en {_pagesWithMatches} páginas"),
        };
        if (stopped) total = L.T("Búsqueda detenida") + " · " + total;
        if (Results.Count > 0 && Results.Count < _matches.Count) total += "\n" + L.F($"Aquí se ven las primeras {Results.Count}; las demás, con F3.");
        SearchSummary = total;
    }

    private void ShowPosition() => SearchStatus = _matches.Count == 0 ? L.T("Sin coincidencias") : L.F($"{_currentMatch + 1} de {_matches.Count}");

    /// <summary>Avanza o retrocede entre coincidencias. Devuelve la página (base 0) y la posición vertical relativa, o null.</summary>
    public (int Page, double Top)? NavigateMatch(int delta)
    {
        if (_matches.Count == 0) return null;
        return SelectMatch(((_currentMatch + delta) % _matches.Count + _matches.Count) % _matches.Count);
    }

    /// <summary>Va a una coincidencia determinada.</summary>
    public (int Page, double Top)? SelectMatch(int index)
    {
        if (index < 0 || index >= _matches.Count) return null;
        SetCurrentMatch(index);
        if (!IsSearching) ShowPosition();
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
        int before = _currentMatch;
        _currentMatch = index;
        if (before >= 0 && before < _matches.Count && _matches[before].Page != _matches[index].Page) ShowHighlights(Pages[_matches[before].Page]);
        ShowHighlights(Pages[_matches[index].Page]);
        SelectedResult = index < Results.Count ? Results[index] : null;
    }

    /// <summary>Dibuja las coincidencias de una página, si está en pantalla.</summary>
    internal void ShowHighlights(PageViewModel page)
    {
        if (page.IsRealized && page.SearchHits is not null)
        {
            var current = _currentMatch >= 0 && _currentMatch < _matches.Count ? _matches[_currentMatch] : (Page: -1, Match: -1);
            page.RefreshHighlights(_rotation, current.Page == page.Index ? current.Match : -1);
        }
        else if (page.Highlights.Count > 0) page.Highlights.Clear();
    }

    public void ClearSearch()
    {
        _searchCts?.Cancel();
        _searchCts = null;
        IsSearching = false;
        _matches.Clear();
        SelectedResult = null;
        Results.Clear();
        _currentMatch = -1;
        _pagesWithMatches = 0;
        SearchQuery = null;
        SearchStatus = SearchSummary = "";
        foreach (var p in Pages)
        {
            if (p.SearchHits is null) continue;
            p.SearchHits = null;
            p.Highlights.Clear();
        }
    }
}
