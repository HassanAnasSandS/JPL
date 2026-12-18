using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JPL.Controls;
using JPL.Services;

namespace JPL.ViewModels;

/// <summary>A named value with a bar under it (phase or partnership).</summary>
public sealed record AnalyticsBarRow(string Name, string Detail, string Value, double Ratio, Color Color);

[QueryProperty(nameof(MatchId), "id")]
public partial class MatchAnalyticsViewModel : ObservableObject
{
    private readonly IMatchService _matches;
    private string? _matchId;

    public string? MatchId
    {
        get => _matchId;
        set
        {
            if (_matchId == value)
                return;
            _matchId = value;
            _ = LoadAsync();
        }
    }

    [ObservableProperty] private string title = "Match analytics";
    [ObservableProperty] private string resultText = "";
    [ObservableProperty] private string chaseText = "";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private MatchAnalyticsReport? report;
    [ObservableProperty] private int inningsIndex;

    private InningsAnalytics? Selected
        => Report is { Innings.Count: > 0 } r ? r.Innings[Math.Clamp(InningsIndex, 0, r.Innings.Count - 1)] : null;

    public IReadOnlyList<ChartSeriesData> WormSeries => Report?.WormSeries ?? [];
    public IReadOnlyList<ChartSeriesData> RunRateSeries => Report?.RunRateSeries ?? [];
    public IReadOnlyList<string> Insights => Report?.Insights ?? [];
    public IReadOnlyList<string> InningsLabels => InningsNames.From(Report?.Innings.Select(i => i.TeamName) ?? []);
    public bool HasInningsTabs => Report is { Innings.Count: > 1 };

    public IReadOnlyList<BarPoint> Manhattan => Selected?.Manhattan ?? [];
    public IReadOnlyList<BarPoint> Momentum => Selected?.Momentum ?? [];
    public Color InningsColor => ChartColors.ForInnings(InningsIndex);
    public string TileScore => Selected is { } i ? $"{i.Runs}/{i.Wickets}" : "-";
    public string TileRunRate => Selected?.RunRate ?? "-";
    public string TileFours => $"{Selected?.Fours ?? 0}";
    public string TileSixes => $"{Selected?.Sixes ?? 0}";
    public string TileDots => $"{Selected?.Dots ?? 0}";

    public IReadOnlyList<AnalyticsBarRow> Phases
    {
        get
        {
            // Short matches have no middle overs: a phase without a ball says nothing.
            var rows = Selected?.Phases.Where(p => p.Balls > 0).ToList() ?? [];
            static double Rate(PhaseRow p) => p.Runs * 6.0 / p.Balls;
            var max = rows.Count == 0 ? 1 : Math.Max(1, rows.Max(Rate));
            return rows.Select(p => new AnalyticsBarRow(
                $"{p.Name} ({p.Overs})", $"{p.Runs}/{p.Wickets}", $"{Rate(p):0.00}", Rate(p) / max, InningsColor)).ToList();
        }
    }

    public IReadOnlyList<AnalyticsBarRow> Partnerships
    {
        get
        {
            var rows = Selected?.Partnerships ?? [];
            var max = rows.Count == 0 ? 1 : Math.Max(1, rows.Max(p => p.Runs));
            return rows.Select(p => new AnalyticsBarRow(
                p.Pair, $"{p.Balls} balls", $"{p.Runs}", (double)p.Runs / max, InningsColor)).ToList();
        }
    }

    public bool HasPartnerships => Selected?.Partnerships.Count > 0;
    public bool HasReport => Report is not null;
    public bool HasChase => Report?.IsChase == true && !string.IsNullOrWhiteSpace(ChaseText);
    public bool HasResultText => !string.IsNullOrWhiteSpace(ResultText);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public MatchAnalyticsViewModel(IMatchService matches) => _matches = matches;

    partial void OnResultTextChanged(string value) => OnPropertyChanged(nameof(HasResultText));
    partial void OnChaseTextChanged(string value) => OnPropertyChanged(nameof(HasChase));
    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    partial void OnReportChanged(MatchAnalyticsReport? value)
    {
        // Pull to refresh keeps the innings being read.
        if (InningsIndex >= (value?.Innings.Count ?? 0))
            InningsIndex = 0;
        OnPropertyChanged(nameof(WormSeries));
        OnPropertyChanged(nameof(RunRateSeries));
        OnPropertyChanged(nameof(Insights));
        OnPropertyChanged(nameof(InningsLabels));
        OnPropertyChanged(nameof(HasInningsTabs));
        OnPropertyChanged(nameof(HasReport));
        OnPropertyChanged(nameof(HasChase));
        NotifyInnings();
    }

    partial void OnInningsIndexChanged(int value) => NotifyInnings();

    private void NotifyInnings()
    {
        OnPropertyChanged(nameof(InningsColor));
        OnPropertyChanged(nameof(Manhattan));
        OnPropertyChanged(nameof(Momentum));
        OnPropertyChanged(nameof(Phases));
        OnPropertyChanged(nameof(Partnerships));
        OnPropertyChanged(nameof(HasPartnerships));
        OnPropertyChanged(nameof(TileScore));
        OnPropertyChanged(nameof(TileRunRate));
        OnPropertyChanged(nameof(TileFours));
        OnPropertyChanged(nameof(TileSixes));
        OnPropertyChanged(nameof(TileDots));
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        if (!Guid.TryParse(MatchId, out var id))
            return;
        try
        {
            IsBusy = true;
            ErrorMessage = null;
            var data = await _matches.GetMatchAnalyticsAsync(id).ConfigureAwait(true);
            if (data is null)
            {
                ErrorMessage = "No balls scored yet.";
                Report = null;
                return;
            }
            Report = data;
            Title = string.IsNullOrWhiteSpace(data.Title) ? "Match analytics" : data.Title;
            ResultText = data.ResultText;
            ChaseText = data.ChaseText;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task OpenScorecardAsync()
    {
        if (!Guid.TryParse(MatchId, out var id))
            return;
        await Shell.Current
            .GoToAsync($"{nameof(Pages.MatchScorecardPage)}?id={id:D}")
            .ConfigureAwait(true);
    }
}
