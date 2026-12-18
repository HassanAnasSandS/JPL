namespace JPL.Controls;

/// <summary>
/// One choice out of a few, as equal-width chips in rows. Labels come from <see cref="Options"/>
/// ("Wide|No ball|Bye") or <see cref="Items"/>; <see cref="SelectedIndex"/> is two-way, -1 for none.
/// </summary>
public sealed class ChipGrid : Grid
{
    public static readonly BindableProperty OptionsProperty = BindableProperty.Create(
        nameof(Options), typeof(string), typeof(ChipGrid), string.Empty,
        propertyChanged: (b, _, v) => ((ChipGrid)b).Items = ((string?)v ?? string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries));

    public static readonly BindableProperty ItemsProperty = BindableProperty.Create(
        nameof(Items), typeof(IReadOnlyList<string>), typeof(ChipGrid),
        propertyChanged: (b, _, _) => ((ChipGrid)b).Build());

    public static readonly BindableProperty SelectedIndexProperty = BindableProperty.Create(
        nameof(SelectedIndex), typeof(int), typeof(ChipGrid), -1, BindingMode.TwoWay,
        propertyChanged: (b, _, _) => ((ChipGrid)b).Paint());

    public static readonly BindableProperty ColumnsProperty = BindableProperty.Create(
        nameof(Columns), typeof(int), typeof(ChipGrid), 4,
        propertyChanged: (b, _, _) => ((ChipGrid)b).Build(force: true));

    private readonly List<Button> _chips = new();

    public ChipGrid()
    {
        ColumnSpacing = 8;
        RowSpacing = 8;
    }

    public string Options { get => (string)GetValue(OptionsProperty); set => SetValue(OptionsProperty, value); }
    public IReadOnlyList<string>? Items { get => (IReadOnlyList<string>?)GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public int SelectedIndex { get => (int)GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }
    public int Columns { get => (int)GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }

    /// <summary>Tapping the chosen chip again clears the choice.</summary>
    public bool AllowNone { get; set; }

    /// <summary>Palette key or #hex of the chosen chip; its text is white in both themes.</summary>
    public string SelectedColor { get; set; } = "ChipSelected";

    private void Build(bool force = false)
    {
        var items = Items ?? [];
        // Live scores change the text every few seconds: keep the buttons, change only the words.
        if (!force && items.Count == _chips.Count)
        {
            for (var i = 0; i < items.Count; i++)
                if (_chips[i].Text != items[i])
                    _chips[i].Text = items[i];
            return;
        }

        Children.Clear();
        _chips.Clear();
        ColumnDefinitions.Clear();
        RowDefinitions.Clear();
        var columns = Math.Max(1, Math.Min(Columns, Math.Max(items.Count, 1)));
        for (var c = 0; c < columns; c++)
            ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var i = 0; i < items.Count; i++)
        {
            if (i % columns == 0)
                RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var index = i;
            var chip = new Button
            {
                Text = items[i],
                Style = Theme.Palette.GetStyle("FilterChip"),
                Padding = new Thickness(4, 0),
                HeightRequest = 40,
                CornerRadius = 12,
                LineBreakMode = LineBreakMode.TailTruncation
            };
            chip.Clicked += (_, _) => SelectedIndex = AllowNone && SelectedIndex == index ? -1 : index;
            _chips.Add(chip);
            this.Add(chip, i % columns, i / columns);
        }
        Paint();
    }

    private void Paint()
    {
        var chosen = SelectedColor.StartsWith('#') ? Color.FromArgb(SelectedColor) : Theme.Palette.Get(SelectedColor);
        for (var i = 0; i < _chips.Count; i++)
        {
            var on = i == SelectedIndex;
            _chips[i].BackgroundColor = on ? chosen : Theme.Palette.Get("CardBackground");
            _chips[i].BorderColor = on ? chosen : Theme.Palette.Get("Outline");
            _chips[i].TextColor = on ? Colors.White : Theme.Palette.Get("TextPrimary");
        }
    }
}
