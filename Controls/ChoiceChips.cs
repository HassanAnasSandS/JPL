using Microsoft.Maui.Layouts;

namespace JPL.Controls;

/// <summary>
/// One choice out of a few, as wrapping chips. <see cref="Options"/> is "key:Label|key:Label";
/// <see cref="Selected"/> holds the chosen key (two-way).
/// </summary>
public sealed class ChoiceChips : FlexLayout
{
    public static readonly BindableProperty OptionsProperty = BindableProperty.Create(
        nameof(Options), typeof(string), typeof(ChoiceChips), string.Empty,
        propertyChanged: (b, _, _) => ((ChoiceChips)b).Build());

    public static readonly BindableProperty SelectedProperty = BindableProperty.Create(
        nameof(Selected), typeof(string), typeof(ChoiceChips), string.Empty, BindingMode.TwoWay,
        propertyChanged: (b, _, _) => ((ChoiceChips)b).Paint());

    private readonly List<(string Key, Button Chip)> _chips = new();

    public ChoiceChips() => Wrap = FlexWrap.Wrap;

    public string Options
    {
        get => (string)GetValue(OptionsProperty);
        set => SetValue(OptionsProperty, value);
    }

    public string Selected
    {
        get => (string)GetValue(SelectedProperty);
        set => SetValue(SelectedProperty, value);
    }

    private void Build()
    {
        Children.Clear();
        _chips.Clear();
        foreach (var option in (Options ?? string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = option.Split(':', 2);
            var key = parts[0].Trim();
            var chip = new Button
            {
                Text = parts[^1].Trim(),
                Style = Theme.Palette.GetStyle("FilterChip"),
                Margin = new Thickness(0, 0, 8, 8)
            };
            chip.Clicked += (_, _) => Selected = key;
            _chips.Add((key, chip));
            Children.Add(chip);
        }
        Paint();
    }

    private void Paint()
    {
        foreach (var (key, chip) in _chips)
        {
            var on = string.Equals(key, Selected, StringComparison.OrdinalIgnoreCase);
            chip.BackgroundColor = Theme.Palette.Get(on ? "ChipSelected" : "CardBackground");
            chip.BorderColor = Theme.Palette.Get(on ? "ChipSelected" : "Outline");
            chip.TextColor = on ? Colors.White : Theme.Palette.Get("TextSecondary");
        }
    }
}
