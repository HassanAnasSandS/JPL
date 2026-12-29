using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JPL.Services;

namespace JPL.ViewModels;

/// <summary>One "Sort by" chip above the head to head cards. The arrow shows the current direction.</summary>
public sealed record HeadToHeadSortChip(string Label, bool IsOn, bool Ascending)
{
    public string Text => IsOn ? $"{Label} {(Ascending ? "\u2191" : "\u2193")}" : Label;
}

/// <summary>
/// Order of the head to head cards. Tap a chip to sort by it, tap it again to reverse.
/// The choice of every list is kept while the page is open, also when a filter changes.
/// </summary>
public sealed partial class HeadToHeadSort : ObservableObject
{
    private sealed record Column(string Label, Func<object, IComparable> Value, bool IsName = false);

    private static Column Col<T>(string label, Func<T, IComparable> value, bool isName = false)
        => new(label, row => value((T)row), isName);

    private static readonly Column[] Batting =
    [
        Col<ConfrontationStat>("Balls", r => r.Balls), Col<ConfrontationStat>("Runs", r => r.Runs),
        Col<ConfrontationStat>("Outs", r => r.Outs), Col<ConfrontationStat>("SR", r => r.StrikeRate),
        Col<ConfrontationStat>("Dots", r => r.Dots), Col<ConfrontationStat>("4s", r => r.Fours),
        Col<ConfrontationStat>("6s", r => r.Sixes), Col<ConfrontationStat>("Name", r => r.BowlerName, true)
    ];

    private static readonly Column[] Bowling =
    [
        Col<ConfrontationStat>("Balls", r => r.Balls), Col<ConfrontationStat>("Runs", r => r.Runs),
        Col<ConfrontationStat>("Wickets", r => r.Outs), Col<ConfrontationStat>("Economy", r => r.BowlingEconomy),
        Col<ConfrontationStat>("Dots", r => r.Dots), Col<ConfrontationStat>("4s", r => r.Fours),
        Col<ConfrontationStat>("6s", r => r.Sixes), Col<ConfrontationStat>("Name", r => r.BatterName, true)
    ];

    private static readonly Column[] Fielding =
    [
        Col<FieldingVsStat>("Total", r => r.Total), Col<FieldingVsStat>("Catches", r => r.Catches),
        Col<FieldingVsStat>("Run outs", r => r.RunOuts), Col<FieldingVsStat>("Stumpings", r => r.Stumpings),
        Col<FieldingVsStat>("Dropped", r => r.DroppedCatches), Col<FieldingVsStat>("Name", r => r.BatterName, true)
    ];

    private static readonly Column[] Captains =
    [
        Col<CaptainVsStat>("Played", r => r.Played), Col<CaptainVsStat>("Won", r => r.Won),
        Col<CaptainVsStat>("Lost", r => r.Lost), Col<CaptainVsStat>("Tied", r => r.Tied),
        Col<CaptainVsStat>("Win %", r => r.WinPct), Col<CaptainVsStat>("NRR", r => r.Nrr),
        Col<CaptainVsStat>("Name", r => r.OpponentCaptainName, true)
    ];

    private static readonly Column[] Pairs =
    [
        Col<PartnershipStat>("Runs", r => r.Runs), Col<PartnershipStat>("Innings", r => r.Innings),
        Col<PartnershipStat>("Balls", r => r.Balls), Col<PartnershipStat>("Outs", r => r.Outs),
        Col<PartnershipStat>("SR", r => r.PartnershipStrikeRate), Col<PartnershipStat>("Name", r => r.PartnerName, true)
    ];

    private static readonly Column[] Teams =
    [
        Col<TeamVsStat>("Played", r => r.Played), Col<TeamVsStat>("Won", r => r.Won),
        Col<TeamVsStat>("Lost", r => r.Lost), Col<TeamVsStat>("Tied", r => r.Tied),
        Col<TeamVsStat>("Win %", r => r.WinPct), Col<TeamVsStat>("NRR", r => r.Nrr),
        Col<TeamVsStat>("Name", r => r.OpponentTeamName, true)
    ];

    private readonly Dictionary<Column[], (Column Column, bool Ascending)> _chosen = new();
    private Column[] _columns = [];
    private Action? _refill;

    public ObservableCollection<HeadToHeadSortChip> Chips { get; } = new();

    /// <summary>Nothing to sort with fewer than two cards.</summary>
    [ObservableProperty] private bool _canSort;

    public void ShowBatting(ObservableCollection<ConfrontationStat> list, IReadOnlyList<ConfrontationStat> rows) => Show(Batting, list, rows);
    public void ShowBowling(ObservableCollection<ConfrontationStat> list, IReadOnlyList<ConfrontationStat> rows) => Show(Bowling, list, rows);
    public void ShowFielding(ObservableCollection<FieldingVsStat> list, IReadOnlyList<FieldingVsStat> rows) => Show(Fielding, list, rows);
    public void ShowCaptains(ObservableCollection<CaptainVsStat> list, IReadOnlyList<CaptainVsStat> rows) => Show(Captains, list, rows);
    public void ShowPairs(ObservableCollection<PartnershipStat> list, IReadOnlyList<PartnershipStat> rows) => Show(Pairs, list, rows);
    public void ShowTeams(ObservableCollection<TeamVsStat> list, IReadOnlyList<TeamVsStat> rows) => Show(Teams, list, rows);

    public void Clear()
    {
        _refill = null;
        CanSort = false;
    }

    private void Show<T>(Column[] columns, ObservableCollection<T> list, IReadOnlyList<T> rows) where T : class
    {
        _columns = columns;
        CanSort = rows.Count > 1;
        _refill = () =>
        {
            var (column, ascending) = Chosen;
            list.Clear();
            // OrderBy keeps the order of equal rows as the server sent them.
            foreach (var row in ascending ? rows.OrderBy(r => column.Value(r)) : rows.OrderByDescending(r => column.Value(r)))
                list.Add(row);
        };
        Refresh();
    }

    private (Column Column, bool Ascending) Chosen
        => _chosen.TryGetValue(_columns, out var chosen) ? chosen : (_columns[0], false);

    [RelayCommand]
    private void SortBy(HeadToHeadSortChip? chip)
    {
        if (_refill is null || _columns.FirstOrDefault(c => c.Label == chip?.Label) is not { } column)
            return;
        var (current, ascending) = Chosen;
        // Numbers start with the highest, names with A.
        _chosen[_columns] = (column, column == current ? !ascending : column.IsName);
        Refresh();
    }

    private void Refresh()
    {
        _refill?.Invoke();
        var (current, ascending) = Chosen;
        Chips.Clear();
        foreach (var column in _columns)
            Chips.Add(new HeadToHeadSortChip(column.Label, column == current, ascending));
    }
}
