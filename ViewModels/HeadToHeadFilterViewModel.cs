using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JPL.Services;

namespace JPL.ViewModels;

/// <summary>
/// Date, venue, format and event filters of the head to head section (player and team details).
/// Its own copy, so changing it never touches the Statistics table behind it.
/// </summary>
public sealed partial class HeadToHeadFilterViewModel : ObservableObject
{
    private bool _quiet;

    public FormatFilterViewModel FormatFilter { get; }
    public EventScopeFilterViewModel EventScope { get; }
    public ObservableCollection<VenueListItem> VenueOptions { get; }

    [ObservableProperty] private bool filterByDate;
    [ObservableProperty] private DateTime fromDate = DateTime.Today.AddMonths(-1);
    [ObservableProperty] private DateTime toDate = DateTime.Today;
    [ObservableProperty] private VenueListItem? selectedVenue;
    /// <summary>Nets sessions have a date only: no venue, format or tournament.</summary>
    [ObservableProperty] private bool showMatchFilters = true;

    /// <summary>Apply or Clear was pressed: load the open section again.</summary>
    public event EventHandler? Applied;

    public HeadToHeadFilterViewModel(
        IFormatService formats, IStatsService stats, ILeagueContext league, ObservableCollection<VenueListItem> venues)
    {
        FormatFilter = new FormatFilterViewModel(formats);
        EventScope = new EventScopeFilterViewModel(stats, league);
        VenueOptions = venues;
        FormatFilter.PropertyChanged += (_, _) => RefreshSummary();
        EventScope.PropertyChanged += (_, _) => RefreshSummary();
    }

    private Guid? VenueId => ShowMatchFilters && SelectedVenue is { } v && v.Id != Guid.Empty ? v.Id : null;

    public bool HasActiveFilters => FilterByDate || VenueId is not null
        || (ShowMatchFilters && (FormatFilter.HasSelection || EventScope.HasSelection));

    public string SummaryText
    {
        get
        {
            var parts = new List<string> { FilterByDate ? $"{FromDate:dd MMM yyyy} to {ToDate:dd MMM yyyy}" : "All dates" };
            if (VenueId is not null)
                parts.Add(SelectedVenue!.Name);
            if (ShowMatchFilters && FormatFilter.HasSelection)
                parts.Add(FormatFilter.SummaryText);
            if (ShowMatchFilters && EventScope.HasSelection)
                parts.Add(EventScope.IsModeTournament ? EventScope.TournamentFilter.SummaryText
                    : EventScope.IsModeSeries ? EventScope.SeriesFilter.SummaryText
                    : EventScope.MatchFilter.SummaryText);
            return string.Join(" · ", parts);
        }
    }

    partial void OnFilterByDateChanged(bool value) => RefreshSummary();
    partial void OnFromDateChanged(DateTime value) => DatePicked();
    partial void OnToDateChanged(DateTime value) => DatePicked();
    partial void OnSelectedVenueChanged(VenueListItem? value) => RefreshSummary();
    partial void OnShowMatchFiltersChanged(bool value) => RefreshSummary();

    private void DatePicked()
    {
        // Picking a date switches the date filter on.
        if (!_quiet)
            FilterByDate = true;
        RefreshSummary();
    }

    private void RefreshSummary()
    {
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(SummaryText));
    }

    private void SetDates(bool on, DateTime from, DateTime to)
    {
        _quiet = true;
        FromDate = from;
        ToDate = to;
        _quiet = false;
        FilterByDate = on;
        RefreshSummary();
    }

    /// <summary>Start from the table's filters, so the numbers match the row that was opened.</summary>
    public void CopyFrom(StatsViewModel table, bool withSelection)
    {
        ShowMatchFilters = !table.IsNetsSource;
        FormatFilter.CopyFrom(table.FormatFilter, withSelection);
        EventScope.CopyFrom(table.EventScope, withSelection);
        SelectedVenue = (withSelection ? table.SelectedVenue : null) ?? VenueOptions.FirstOrDefault();
        SetDates(withSelection && table.FilterByDate, table.FromDate, table.ToDate);
    }

    /// <summary>Null with an error text when the dates are the wrong way round.</summary>
    public HeadToHeadFilter? Build(out string? error)
    {
        error = null;
        if (FilterByDate && FromDate.Date > ToDate.Date)
        {
            error = "From date must be on or before To date.";
            return null;
        }
        return new HeadToHeadFilter
        {
            FromUtc = FilterByDate ? FromDate.Date : null,
            ToExclusiveUtc = FilterByDate ? ToDate.Date.AddDays(1) : null,
            VenueId = VenueId,
            FormatIds = ShowMatchFilters ? FormatFilter.SelectedIds?.ToArray() : null,
            TournamentIds = ShowMatchFilters ? EventScope.TournamentIds?.ToArray() : null,
            SeriesIds = ShowMatchFilters ? EventScope.SeriesIds?.ToArray() : null,
            MatchIds = ShowMatchFilters ? EventScope.MatchIds?.ToArray() : null
        };
    }

    [RelayCommand]
    private void QuickRange(string? range)
    {
        var today = DateTime.Today;
        switch (range)
        {
            case "30": SetDates(true, today.AddDays(-29), today); break;
            case "90": SetDates(true, today.AddDays(-89), today); break;
            case "year": SetDates(true, new DateTime(today.Year, 1, 1), today); break;
            default: FilterByDate = false; break;
        }
    }

    [RelayCommand]
    private void Apply() => Applied?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Clear()
    {
        FormatFilter.ClearSelection();
        EventScope.Clear();
        SelectedVenue = VenueOptions.FirstOrDefault();
        SetDates(false, DateTime.Today.AddMonths(-1), DateTime.Today);
        Applied?.Invoke(this, EventArgs.Empty);
    }
}
