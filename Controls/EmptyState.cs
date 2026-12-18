using Microsoft.Maui.Controls.Shapes;

namespace JPL.Controls;

/// <summary>What a list shows when it has no rows: icon, one line, and a hint on what to do next.</summary>
public sealed class EmptyState : ContentView
{
    public static readonly BindableProperty GlyphProperty = BindableProperty.Create(
        nameof(Glyph), typeof(string), typeof(EmptyState), "empty",
        propertyChanged: (b, _, v) => ((EmptyState)b)._icon.Glyph = v as string);

    public static readonly BindableProperty TitleProperty = BindableProperty.Create(
        nameof(Title), typeof(string), typeof(EmptyState),
        propertyChanged: (b, _, v) => ((EmptyState)b)._title.Text = v as string);

    public static readonly BindableProperty HintProperty = BindableProperty.Create(
        nameof(Hint), typeof(string), typeof(EmptyState),
        propertyChanged: (b, _, v) =>
        {
            var hint = ((EmptyState)b)._hint;
            hint.Text = v as string;
            hint.IsVisible = !string.IsNullOrWhiteSpace(hint.Text);
        });

    private readonly AppIcon _icon;
    private readonly Label _title;
    private readonly Label _hint;

    public EmptyState()
    {
        _icon = new AppIcon { Glyph = "empty", Size = 28, Color = Theme.Palette.Get("AccentText") };
        _title = new Label
        {
            Style = Theme.Palette.GetStyle("CardTitle"),
            LineBreakMode = LineBreakMode.WordWrap,
            HorizontalTextAlignment = TextAlignment.Center
        };
        _hint = new Label
        {
            Style = Theme.Palette.GetStyle("MutedLabel"),
            HorizontalTextAlignment = TextAlignment.Center,
            IsVisible = false
        };
        Content = new VerticalStackLayout
        {
            Padding = new Thickness(24, 56, 24, 24),
            Spacing = 8,
            MaximumWidthRequest = 360,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                new Border
                {
                    WidthRequest = 64,
                    HeightRequest = 64,
                    StrokeThickness = 0,
                    StrokeShape = new RoundRectangle { CornerRadius = 20 },
                    BackgroundColor = Theme.Palette.Get("AccentSoft"),
                    HorizontalOptions = LayoutOptions.Center,
                    Margin = new Thickness(0, 0, 0, 8),
                    Content = _icon
                },
                _title,
                _hint
            }
        };
    }

    public string? Glyph
    {
        get => (string?)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public string? Title
    {
        get => (string?)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Hint
    {
        get => (string?)GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }
}
