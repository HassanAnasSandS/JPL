using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JPL.Domain;
using JPL.Services;

namespace JPL.ViewModels;

/// <summary>What the nets scoring screen shows around the run pad: chips, the hint and live figures (display only).</summary>
public partial class NetsScoringViewModel
{
    /// <summary>Chip position in "Wide, No ball, Bye, Leg bye"; -1 for a normal ball.</summary>
    public int ExtraIndex
    {
        get => SelectedExtraOption is null ? -1 : ExtraOptions.IndexOf(SelectedExtraOption) - 1;
        set => SelectedExtraOption = ExtraOptions[Math.Clamp(value + 1, 0, ExtraOptions.Count - 1)];
    }

    public int WicketIndex
    {
        get => SelectedWicketOption is null ? -1 : WicketOptions.IndexOf(SelectedWicketOption);
        set
        {
            if (value >= 0 && value < WicketOptions.Count)
                SelectedWicketOption = WicketOptions[value];
        }
    }

    public string BatterFigures
    {
        get
        {
            var row = Batter is null ? null
                : BattingCard.FirstOrDefault(r => r.PlayerId == Batter.Id)
                  ?? CombinedBattingCard.FirstOrDefault(r => r.PlayerId == Batter.Id);
            return row is null ? "0 (0)" : $"{row.Runs} ({row.Balls})";
        }
    }

    public string BowlerFigures
    {
        get
        {
            var row = Bowler is null ? null : BowlingCard.FirstOrDefault(r => r.PlayerId == Bowler.Id);
            return row is null ? "0/0 (0.0)" : row.FiguresText;
        }
    }

    /// <summary>What the next tap on a run button will save.</summary>
    public string PadHint
    {
        get
        {
            if (Batter is null || Bowler is null)
                return "Pick the batter and the bowler to start scoring.";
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

    private static readonly HashSet<string> PadInputs =
    [
        nameof(SelectedExtraOption), nameof(SelectedWicketOption), nameof(IsWicket), nameof(IsDroppedCatch),
        nameof(Batter), nameof(Bowler), nameof(DuelText)
    ];

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is null || !PadInputs.Contains(e.PropertyName))
            return;
        base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(ExtraIndex)));
        base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(WicketIndex)));
        base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(PadHint)));
        base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(BatterFigures)));
        base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(BowlerFigures)));
    }
}
