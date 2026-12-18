using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JPL.Domain;
using JPL.Services;

namespace JPL.ViewModels;

/// <summary>What the scoring screen shows around the run pad: choices as chips, the hint, live figures, innings card.</summary>
public partial class ScoringViewModel
{
    private InningsScorecard? _card;
    private Task? _cardTask;
    private bool _cardDirty;

    [ObservableProperty] private string strikerFigures = "0 (0)";
    [ObservableProperty] private string nonStrikerFigures = "0 (0)";
    [ObservableProperty] private string bowlerFigures = "0/0 (0.0)";
    /// <summary>The innings card is only built while it is open, so scoring stays quick on a phone.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InningsCardToggleText))]
    private bool showInningsCard;
    [ObservableProperty] private IReadOnlyList<InningsScorecardSection> inningsCard = [];

    public string InningsCardToggleText => ShowInningsCard ? "Hide" : "Show";
    /// <summary>In a chase the "Need … runs" line already says this.</summary>
    public bool ShowSituation => !IsChase && !string.IsNullOrWhiteSpace(SituationText);

    partial void OnIsChaseChanged(bool value) => OnPropertyChanged(nameof(ShowSituation));
    partial void OnSituationTextChanged(string value) => OnPropertyChanged(nameof(ShowSituation));
    partial void OnShowInningsCardChanged(bool value) => BuildInningsCard();

    /// <summary>Chip position in "Wide, No ball, Bye, Leg bye"; -1 for a normal ball.</summary>
    public int ExtraIndex
    {
        get => SelectedExtraOption is null ? -1 : ExtraOptions.IndexOf(SelectedExtraOption) - 1;
        set => SelectedExtraOption = ExtraOptions[value + 1];
    }

    public int WicketIndex
    {
        get => SelectedWicketOption is null ? -1 : WicketOptions.IndexOf(SelectedWicketOption);
        set
        {
            if (value >= 0)
                SelectedWicketOption = WicketOptions[value];
        }
    }

    partial void OnSelectedExtraOptionChanged(SelectOption<ExtraType>? value)
    {
        OnPropertyChanged(nameof(ExtraIndex));
        OnPropertyChanged(nameof(PadHint));
    }

    /// <summary>What the next tap on a run button will save.</summary>
    public string PadHint
    {
        get
        {
            var extra = (SelectedExtraOption?.Value ?? ExtraType.None) switch
            {
                ExtraType.Wide => "Wide: tap the runs also taken. 0 counts 1 run.",
                ExtraType.NoBall => "No ball: tap the runs off the bat. 0 counts 1 run.",
                ExtraType.Bye => "Bye: tap the byes taken.",
                ExtraType.LegBye => "Leg bye: tap the leg byes taken.",
                _ => null
            };
            if (IsWicket)
                return $"Wicket, {SelectedWicketOption?.Label}: tap the runs on this ball, usually 0."
                       + (extra is null ? string.Empty : $" {extra}");
            if (IsDroppedCatch)
                return "Dropped catch: choose the fielder, then tap the runs." + (extra is null ? string.Empty : $" {extra}");
            return extra ?? "Tap the runs for this ball.";
        }
    }

    [RelayCommand]
    private void ToggleWicket() => IsWicket = !IsWicket;

    [RelayCommand]
    private void ToggleDroppedCatch() => IsDroppedCatch = !IsDroppedCatch;

    [RelayCommand]
    private void ToggleInningsCard() => ShowInningsCard = !ShowInningsCard;

    /// <summary>Corrects who is on strike without opening both lists.</summary>
    [RelayCommand]
    private void SwapStrike()
    {
        if (_isScoringBall || IsBusy || Striker is null || NonStriker is null)
            return;
        (Striker, NonStriker) = (NonStriker, Striker);
    }

    /// <summary>
    /// Reloads the innings card off the UI thread. Calls made while one is running are merged
    /// into one more run, so quick scoring never queues work or shows an older card.
    /// </summary>
    private Task RefreshScorecardAsync()
    {
        _cardDirty = true;
        if (_cardTask is { IsCompleted: false })
            return _cardTask;
        return _cardTask = LoadCardAsync();
    }

    private async Task LoadCardAsync()
    {
        while (_cardDirty)
        {
            _cardDirty = false;
            var (match, striker, nonStriker) = (_matchId, Striker?.Id, NonStriker?.Id);
            var card = await Task.Run(() => _matches.GetLiveScorecardAsync(match, striker, nonStriker))
                .ConfigureAwait(true);
            if (_cardDirty)
                continue;

            _card = card;
            ScorecardTotalText = card is null ? "0/0" : $"{card.TotalRuns}/{card.Wickets}";
            UpdateFigures();
            BuildInningsCard();
        }
    }

    private void UpdateFigures()
    {
        string Bat(SquadPlayer? player)
        {
            var row = player is null ? null : _card?.Batting.FirstOrDefault(r => r.PlayerId == player.Id);
            return row is null ? "0 (0)" : $"{row.Runs} ({row.Balls})";
        }

        StrikerFigures = Bat(Striker);
        NonStrikerFigures = Bat(NonStriker);
        var bowl = Bowler is null ? null : _card?.Bowling.FirstOrDefault(r => r.PlayerId == Bowler.Id);
        BowlerFigures = bowl is null ? "0/0 (0.0)" : $"{bowl.Wickets}/{bowl.RunsConceded} ({bowl.OversText})";
    }

    private void BuildInningsCard()
    {
        if (!ShowInningsCard || _card is null)
        {
            InningsCard = [];
            return;
        }

        InningsCard =
        [
            new InningsScorecardSection
            {
                InningsNumber = InningsNumber,
                BattingTeamName = BattingTeamName,
                BowlingTeamName = BowlingTeamName,
                Batting = _card.Batting,
                Bowling = _card.Bowling,
                Extras = _card.Extras,
                TotalRuns = _card.TotalRuns,
                Wickets = _card.Wickets,
                DidNotBatText = _card.DidNotBatText,
                DidNotBowlText = _card.DidNotBowlText
            }
        ];
    }
}
