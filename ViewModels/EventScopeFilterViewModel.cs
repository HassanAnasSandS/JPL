using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using JPL.Services;

namespace JPL.ViewModels;

/// <summary>
/// Exclusive Tournament / Series / Match filter: pick a mode, then multi-select in that mode only.
/// Shared by Statistics, Rankings, Hall of Fame, and Strength Meter.
/// </summary>
public sealed partial class EventScopeFilterViewModel : ObservableObject
{
    private readonly IStatsService _stats;
    private readonly ILeagueContext _league;
    private readonly StatsFilterOptionDto _allCaptains = new() { Id = Guid.Empty, Name = "All" };
    private Guid? _loadedLeagueId;
    private Guid? _optionsLeagueId;
    private Task? _loading;
    private string _raisedKey = string.Empty;
    private bool _quiet;

    public NamedIdMultiSelectFilterViewModel TournamentFilter { get; }
    public NamedIdMultiSelectFilterViewModel SeriesFilter { get; }
    public NamedIdMultiSelectFilterViewModel MatchFilter { get; }
    public ObservableCollection<StatsFilterOptionDto> Captains { get; } = new();

    /// <summary>0=none, 1=tournament, 2=series, 3=matches.</summary>
    [ObservableProperty] private int mode;

    public bool IsModeNone => Mode == 0;
    public bool IsModeTournament => Mode == 1;
    public bool IsModeSeries => Mode == 2;
    public bool IsModeMatch => Mode == 3;
    public bool ShowTournamentDropdown => IsModeTournament;
    public bool ShowSeriesDropdown => IsModeSeries;
    public bool ShowMatchDropdown => IsModeMatch;

    public bool HasSelection =>
        (IsModeTournament && TournamentFilter.HasSelection)
        || (IsModeSeries && SeriesFilter.HasSelection)
        || (IsModeMatch && MatchFilter.HasSelection);

    public IReadOnlyList<Guid>? TournamentIds => IsModeTournament ? TournamentFilter.SelectedIds : null;
    public IReadOnlyList<Guid>? SeriesIds => IsModeSeries ? SeriesFilter.SelectedIds : null;
    public IReadOnlyList<Guid>? MatchIds => IsModeMatch ? MatchFilter.SelectedIds : null;

    public event EventHandler? Changed;

    public EventScopeFilterViewModel(IStatsService stats, ILeagueContext league)
    {
        _stats = stats;
        _league = league;
        TournamentFilter = new NamedIdMultiSelectFilterViewModel(
            "Tournament", "All tournaments", "tournament", "tournaments",
            "Select one or more tournaments");
        SeriesFilter = new NamedIdMultiSelectFilterViewModel(
            "Series", "All series", "series", "series",
            "Select one or more series");
        MatchFilter = new NamedIdMultiSelectFilterViewModel(
            "Match", "All matches", "match", "matches",
            "Select one or more completed matches");
        Captains.Add(_allCaptains);

        Wire(TournamentFilter);
        Wire(SeriesFilter);
        Wire(MatchFilter);
    }

    private void Wire(NamedIdMultiSelectFilterViewModel filter)
    {
        filter.Committed += (_, _) =>
        {
            OnPropertyChanged(nameof(HasSelection));
            RequestReload();
        };
        filter.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(NamedIdMultiSelectFilterViewModel.HasSelection) or null))
                return;
            OnPropertyChanged(nameof(HasSelection));
            // Ticks count even when the sheet is closed without pressing Done first.
            if (FilterSheet.IsOpen)
                FilterSheet.Defer(this, Settle);
        };
    }

    partial void OnModeChanged(int value)
    {
        OnPropertyChanged(nameof(IsModeNone));
        OnPropertyChanged(nameof(IsModeTournament));
        OnPropertyChanged(nameof(IsModeSeries));
        OnPropertyChanged(nameof(IsModeMatch));
        OnPropertyChanged(nameof(ShowTournamentDropdown));
        OnPropertyChanged(nameof(ShowSeriesDropdown));
        OnPropertyChanged(nameof(ShowMatchDropdown));

        if (value != 1)
            TournamentFilter.ClearSelection();
        if (value != 2)
            SeriesFilter.ClearSelection();
        if (value != 3)
            MatchFilter.ClearSelection();

        OnPropertyChanged(nameof(HasSelection));
        RequestReload();
    }

    /// <summary>What the server is actually asked for: choosing a mode alone filters nothing.</summary>
    private string SelectionKey
    {
        get
        {
            var ids = TournamentIds ?? SeriesIds ?? MatchIds;
            return ids is null ? string.Empty : Mode + ":" + string.Join(",", ids.OrderBy(id => id));
        }
    }

    private void RequestReload()
    {
        if (_quiet)
            return;
        if (FilterSheet.IsOpen)
            FilterSheet.Defer(this, Settle);
        else
            Settle(raise: true);
    }

    private void Settle(bool raise)
    {
        TournamentFilter.IsDropdownOpen = SeriesFilter.IsDropdownOpen = MatchFilter.IsDropdownOpen = false;
        var key = SelectionKey;
        if (string.Equals(key, _raisedKey, StringComparison.Ordinal))
            return;
        _raisedKey = key;
        if (raise)
            Changed?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SelectMode(string? mode)
    {
        Mode = mode?.Trim().ToLowerInvariant() switch
        {
            "tournament" => 1,
            "series" => 2,
            "match" or "matches" => 3,
            _ => 0
        };
    }

    /// <summary>Back to "all". Does not raise <see cref="Changed"/>: the caller reloads once itself.</summary>
    public void Clear()
    {
        _quiet = true;
        try
        {
            Mode = 0;
            TournamentFilter.ClearSelection();
            SeriesFilter.ClearSelection();
            MatchFilter.ClearSelection();
        }
        finally
        {
            _quiet = false;
        }
        _raisedKey = string.Empty;
        OnPropertyChanged(nameof(HasSelection));
    }

    /// <summary>Same options as another page's filter, with its selection when asked. No request.</summary>
    public void CopyFrom(EventScopeFilterViewModel source, bool withSelection)
    {
        Clear();
        _quiet = true;
        try
        {
            if (withSelection)
                Mode = source.Mode;
            TournamentFilter.CopyFrom(source.TournamentFilter, withSelection);
            SeriesFilter.CopyFrom(source.SeriesFilter, withSelection);
            MatchFilter.CopyFrom(source.MatchFilter, withSelection);
        }
        finally
        {
            _quiet = false;
        }
        _raisedKey = SelectionKey;
        _loadedLeagueId = source._loadedLeagueId;
        _optionsLeagueId = source._optionsLeagueId;
    }

    /// <summary>Loads the lists once per league; reloads running at the same time share one request.</summary>
    public Task EnsureLoadedAsync()
    {
        var leagueId = _league.CurrentLeagueId;
        if (_loadedLeagueId == leagueId)
            return Task.CompletedTask;
        if (_loading is { IsCompleted: false } && _optionsLeagueId == leagueId)
            return _loading;
        return _loading = LoadOptionsAsync(leagueId);
    }

    private async Task LoadOptionsAsync(Guid? leagueId)
    {
        // Only a real league switch resets the choice; a retry after a failed load must not.
        if (_optionsLeagueId != leagueId)
        {
            _optionsLeagueId = leagueId;
            Clear();
            TournamentFilter.SetOptions(Array.Empty<(Guid, string)>());
            SeriesFilter.SetOptions(Array.Empty<(Guid, string)>());
            MatchFilter.SetOptions(Array.Empty<(Guid, string)>());
            ResetCaptains();
        }

        try
        {
            var options = await _stats.GetFilterOptionsAsync().ConfigureAwait(true);
            if (_optionsLeagueId != leagueId)
                return;
            TournamentFilter.SetOptions(options.Tournaments.Select(t => (t.Id, t.Name)));
            SeriesFilter.SetOptions(options.Series.Select(s => (s.Id, s.Name)));
            MatchFilter.SetOptions(options.Matches.Select(m => (m.Id, m.Name)));
            ResetCaptains();
            foreach (var captain in options.Captains.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
                Captains.Add(captain);
            _loadedLeagueId = leagueId;
        }
        catch
        {
            /* dropdowns optional */
        }
    }

    private void ResetCaptains()
    {
        Captains.Clear();
        Captains.Add(_allCaptains);
    }
}
