using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JPL.Services;

namespace JPL.ViewModels;

public sealed partial class FormatFilterOption : ObservableObject
{
    private readonly Action? _onChanged;

    public FormatFilterOption(Guid id, string name, bool isSelected, Action? onChanged)
    {
        Id = id;
        Name = name;
        _onChanged = onChanged;
        IsSelected = isSelected;
    }

    public Guid Id { get; }
    public string Name { get; }

    [ObservableProperty] private bool isSelected;

    partial void OnIsSelectedChanged(bool value) => _onChanged?.Invoke();
}

/// <summary>Multi-select format dropdown shared by Statistics, Rankings, Hall of Fame, and Strength Meter.</summary>
public sealed partial class FormatFilterViewModel : ObservableObject
{
    private readonly IFormatService _formats;
    private string _committedKey = string.Empty;
    private string _optionsKey = string.Empty;
    private string _optionsNames = string.Empty;

    public ObservableCollection<FormatFilterOption> Options { get; } = new();

    [ObservableProperty] private bool isDropdownOpen;
    [ObservableProperty] private string summaryText = "All formats";

    public bool HasSelection => Options.Any(o => o.IsSelected);
    public bool HasOptions => Options.Count > 0;
    public bool HasNoOptions => Options.Count == 0;
    /// <summary>Dropdown list height: grows with the options up to five rows, then scrolls.</summary>
    public double ListHeight => Math.Min(Options.Count, 5) * 44;

    /// <summary>Null means all formats (nothing checked).</summary>
    public IReadOnlyList<Guid>? SelectedIds
    {
        get
        {
            var ids = Options.Where(o => o.IsSelected).Select(o => o.Id).ToList();
            return ids.Count == 0 ? null : ids;
        }
    }

    /// <summary>Raised when the dropdown closes with a different selection.</summary>
    public event EventHandler? Committed;

    public FormatFilterViewModel(IFormatService formats) => _formats = formats;

    public async Task EnsureLoadedAsync()
    {
        try
        {
            var list = await _formats.GetAllAsync().ConfigureAwait(true);
            var nextKey = string.Join(",", list.Select(f => f.Id).OrderBy(id => id));
            var nextNames = string.Join("\n", list.Select(f => f.Id + f.Name));
            if (string.Equals(nextNames, _optionsNames, StringComparison.Ordinal))
                return; // unchanged: rebuilding the rows only costs time and flickers an open dropdown
            // League switch → format catalog IDs change; drop stale selections from the prior league.
            var keep = string.Equals(nextKey, _optionsKey, StringComparison.Ordinal)
                ? Options.Where(o => o.IsSelected).Select(o => o.Id).ToHashSet()
                : new HashSet<Guid>();
            Options.Clear();
            foreach (var item in list)
            {
                Options.Add(new FormatFilterOption(
                    item.Id,
                    item.Name,
                    keep.Contains(item.Id),
                    RefreshSummary));
            }

            _optionsKey = nextKey;
            _optionsNames = nextNames;
            if (keep.Count == 0)
                _committedKey = string.Empty;
            RefreshSummary();
        }
        catch
        {
            /* format list is optional — pages still load unfiltered */
        }
    }

    /// <summary>Same options as another page's filter, with its selection when asked. No request.</summary>
    public void CopyFrom(FormatFilterViewModel source, bool withSelection)
    {
        Options.Clear();
        foreach (var o in source.Options)
            Options.Add(new FormatFilterOption(o.Id, o.Name, withSelection && o.IsSelected, RefreshSummary));
        _optionsKey = source._optionsKey;
        _optionsNames = source._optionsNames;
        RefreshSummary();
        _committedKey = SelectionKey;
    }

    public void ClearSelection()
    {
        foreach (var option in Options)
            option.IsSelected = false;
        _committedKey = string.Empty;
        RefreshSummary();
    }

    [RelayCommand]
    private void ToggleDropdown()
    {
        if (IsDropdownOpen)
            CloseAndCommit();
        else
            IsDropdownOpen = true;
    }

    [RelayCommand]
    private void CloseDropdown() => CloseAndCommit();

    private string SelectionKey => SelectedIds is { } ids ? string.Join(",", ids.OrderBy(id => id)) : string.Empty;

    private void CloseAndCommit()
    {
        IsDropdownOpen = false;
        if (FilterSheet.IsOpen)
            FilterSheet.Defer(this, Settle);
        else
            Settle(raise: true);
    }

    private void Settle(bool raise)
    {
        IsDropdownOpen = false;
        var key = SelectionKey;
        if (string.Equals(key, _committedKey, StringComparison.Ordinal))
            return;
        _committedKey = key;
        if (raise)
            Committed?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshSummary()
    {
        // Ticks count even when the sheet is closed without pressing Done first.
        if (FilterSheet.IsOpen)
            FilterSheet.Defer(this, Settle);
        var selected = Options.Where(o => o.IsSelected).ToList();
        SummaryText = selected.Count switch
        {
            0 => "All formats",
            1 => selected[0].Name,
            2 => $"{selected[0].Name}, {selected[1].Name}",
            _ => $"{selected.Count} formats"
        };
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasOptions));
        OnPropertyChanged(nameof(HasNoOptions));
        OnPropertyChanged(nameof(ListHeight));
    }
}
