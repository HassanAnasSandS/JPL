using System.Windows.Input;
using Microsoft.Maui.Controls.Shapes;

namespace JPL.Controls;

/// <summary>
/// "Filters" button plus the sheet it opens: from the bottom on a phone, from the right on a wide window.
/// The sheet is drawn over the page itself (no modal page), and its content only joins the page
/// when it is first opened, so list pages load without the cost of hidden filter controls.
/// </summary>
[ContentProperty(nameof(DrawerContent))]
public partial class FilterDrawer : ContentView
{
    private const double WideWidth = 720;
    private const double PanelWidth = 420;
    private const uint OpenMs = 220;
    private const uint CloseMs = 160;

    public static readonly BindableProperty IsOpenProperty =
        BindableProperty.Create(nameof(IsOpen), typeof(bool), typeof(FilterDrawer), false);

    public static readonly BindableProperty HasActiveFiltersProperty =
        BindableProperty.Create(nameof(HasActiveFilters), typeof(bool), typeof(FilterDrawer), false,
            propertyChanged: OnChromeChanged);

    public static readonly BindableProperty ClearCommandProperty =
        BindableProperty.Create(nameof(ClearCommand), typeof(ICommand), typeof(FilterDrawer),
            propertyChanged: OnChromeChanged);

    public static readonly BindableProperty ApplyCommandProperty =
        BindableProperty.Create(nameof(ApplyCommand), typeof(ICommand), typeof(FilterDrawer));

    public static readonly BindableProperty ApplyButtonTextProperty =
        BindableProperty.Create(nameof(ApplyButtonText), typeof(string), typeof(FilterDrawer), "Search");

    public static readonly BindableProperty DrawerContentProperty =
        BindableProperty.Create(nameof(DrawerContent), typeof(View), typeof(FilterDrawer));

    private static WeakReference<FilterDrawer>? _current;

    private readonly Border _button;
    private readonly AppIcon _icon;
    private readonly Ellipse _dot;
    private readonly Border _clearButton;

    private Grid? _overlay;
    private BoxView? _scrim;
    private Border? _sheet;
    private bool _wide;
    private bool _moving;

    public FilterDrawer()
    {
        InitializeComponent();

        _icon = new AppIcon { Glyph = "filter", Size = 18 };
        _dot = new Ellipse
        {
            WidthRequest = 8,
            HeightRequest = 8,
            Fill = new SolidColorBrush(Theme.Palette.Get("Secondary")),
            VerticalOptions = LayoutOptions.Center,
            IsVisible = false
        };
        var row = new HorizontalStackLayout { Spacing = 8, Children = { _icon } };
        if (DeviceInfo.Idiom != DeviceIdiom.Phone)
        {
            row.Add(new Label
            {
                Text = "Filters",
                Style = Theme.Palette.GetStyle("ValueLabel"),
                VerticalOptions = LayoutOptions.Center
            });
        }
        row.Add(_dot);
        _button = Pill(row, "Open filters", () => _ = OpenAsync());
        _clearButton = Pill(new AppIcon { Glyph = "close", Size = 16 }, "Clear filters", Clear);

        Content = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Children = { _clearButton, _button }
        };
        Unloaded += (_, _) => Remove();
        RefreshChrome();
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public bool HasActiveFilters
    {
        get => (bool)GetValue(HasActiveFiltersProperty);
        set => SetValue(HasActiveFiltersProperty, value);
    }

    public ICommand? ClearCommand
    {
        get => (ICommand?)GetValue(ClearCommandProperty);
        set => SetValue(ClearCommandProperty, value);
    }

    public ICommand? ApplyCommand
    {
        get => (ICommand?)GetValue(ApplyCommandProperty);
        set => SetValue(ApplyCommandProperty, value);
    }

    public string ApplyButtonText
    {
        get => (string)GetValue(ApplyButtonTextProperty);
        set => SetValue(ApplyButtonTextProperty, value);
    }

    public View? DrawerContent
    {
        get => (View?)GetValue(DrawerContentProperty);
        set => SetValue(DrawerContentProperty, value);
    }

    /// <summary>Back button: closes the open sheet. False when no sheet is open.</summary>
    public static bool TryCloseCurrent()
    {
        if (_current is null || !_current.TryGetTarget(out var drawer) || !drawer.IsOpen)
            return false;
        _ = drawer.CloseAsync();
        return true;
    }

    private static void OnChromeChanged(BindableObject b, object? o, object? n)
        => ((FilterDrawer)b).RefreshChrome();

    private void RefreshChrome()
    {
        if (_clearButton is null)
            return;
        var on = HasActiveFilters;
        _dot.IsVisible = on;
        _clearButton.IsVisible = on && ClearCommand is not null;
        _button.BackgroundColor = Theme.Palette.Get(on ? "AccentSoft" : "CardBackground");
        _button.Stroke = new SolidColorBrush(Theme.Palette.Get(on ? "Secondary" : "Outline"));
        _icon.Color = Theme.Palette.Get(on ? "AccentText" : "TextPrimary");
    }

    private static Border Pill(View content, string description, Action tapped)
    {
        content.VerticalOptions = LayoutOptions.Center;
        content.HorizontalOptions = LayoutOptions.Center;
        var pill = new Border
        {
            Stroke = new SolidColorBrush(Theme.Palette.Get("Outline")),
            BackgroundColor = Theme.Palette.Get("CardBackground"),
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Padding = new Thickness(14, 0),
            HeightRequest = 48,
            MinimumWidthRequest = 46,
            Content = content
        };
        SemanticProperties.SetDescription(pill, description);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => tapped();
        pill.GestureRecognizers.Add(tap);
        return pill;
    }

    private void Clear()
    {
        if (ClearCommand?.CanExecute(null) == true)
            ClearCommand.Execute(null);
    }

    private async Task OpenAsync()
    {
        if (_moving || IsOpen || DrawerContent is null || FindPage() is not { } page)
            return;
        if (FindHost(page) is not { } host)
            return;

        _moving = true;
        try
        {
            BuildOverlay(page, host);
            IsOpen = true;
            _current = new WeakReference<FilterDrawer>(this);
            // Let the sheet lay out off-screen first, so the slide has no jump.
            await Task.Delay(16);
            await Task.WhenAll(
                _scrim!.FadeTo(1, OpenMs, Easing.CubicOut),
                _sheet!.TranslateTo(0, 0, OpenMs, Easing.CubicOut));
        }
        finally
        {
            _moving = false;
        }
    }

    private async Task CloseAsync()
    {
        if (_moving || !IsOpen || _sheet is null || _scrim is null)
            return;

        _moving = true;
        try
        {
            var (x, y) = HiddenOffset();
            await Task.WhenAll(
                _scrim.FadeTo(0, CloseMs, Easing.CubicIn),
                _sheet.TranslateTo(x, y, CloseMs, Easing.CubicIn));
        }
        finally
        {
            _moving = false;
            Remove();
        }
    }

    private (double X, double Y) HiddenOffset()
        => _wide ? (PanelWidth + 24, 0) : (0, Math.Max(_sheet?.Height ?? 0, 480) + 24);

    private void BuildOverlay(Page page, Grid host)
    {
        _wide = page.Width >= WideWidth;

        _scrim = new BoxView { Color = Color.FromArgb("#990A121E"), Opacity = 0 };
        var scrimTap = new TapGestureRecognizer();
        scrimTap.Tapped += (_, _) => _ = CloseAsync();
        _scrim.GestureRecognizers.Add(scrimTap);

        var content = DrawerContent!;
        content.BindingContext = BindingContext;
        var scroll = new ScrollView
        {
            Content = content,
            // What is left after the header, the footer and the paddings.
            MaximumHeightRequest = Math.Max(180, _wide ? page.Height - 170 : page.Height * 0.86 - 190)
        };

        var body = new Grid
        {
            RowSpacing = 14,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(_wide ? GridLength.Star : GridLength.Auto),
                new RowDefinition(GridLength.Auto)
            }
        };
        body.Add(BuildHeader(), 0, 0);
        body.Add(scroll, 0, 1);
        body.Add(BuildFooter(), 0, 2);

        _sheet = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = _wide ? new CornerRadius(20, 0, 20, 0) : new CornerRadius(20) },
            BackgroundColor = Theme.Palette.Get("CardBackground"),
            Padding = new Thickness(20, 18),
            Margin = new Thickness(_wide ? 0 : 8),
            HorizontalOptions = _wide ? LayoutOptions.End : LayoutOptions.Fill,
            VerticalOptions = _wide ? LayoutOptions.Fill : LayoutOptions.End,
            BindingContext = BindingContext,
            Content = body
        };
        if (_wide)
            _sheet.WidthRequest = PanelWidth;
        // Taps on the sheet must not reach the scrim below it.
        _sheet.GestureRecognizers.Add(new TapGestureRecognizer());

        var (x, y) = HiddenOffset();
        _sheet.TranslationX = x;
        _sheet.TranslationY = y;

        var pad = host.Padding;
        _overlay = new Grid
        {
            ZIndex = 1000,
            IsClippedToBounds = true,
            Margin = new Thickness(-pad.Left, -pad.Top, -pad.Right, -pad.Bottom),
            Children = { _scrim, _sheet }
        };
        Grid.SetRowSpan(_overlay, Math.Max(1, host.RowDefinitions.Count));
        Grid.SetColumnSpan(_overlay, Math.Max(1, host.ColumnDefinitions.Count));
        host.Children.Add(_overlay);
    }

    private Grid BuildHeader()
    {
        var close = new Border
        {
            WidthRequest = 40,
            HeightRequest = 40,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            BackgroundColor = Theme.Palette.Get("SurfaceMuted"),
            Content = new AppIcon { Glyph = "close", Size = 16, Color = Theme.Palette.Get("TextPrimary") }
        };
        SemanticProperties.SetDescription(close, "Close filters");
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => _ = CloseAsync();
        close.GestureRecognizers.Add(tap);

        var header = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        header.Add(new Label
        {
            Text = "Filters",
            Style = Theme.Palette.GetStyle("PageTitle"),
            VerticalOptions = LayoutOptions.Center
        });
        header.Add(close, 1);
        return header;
    }

    private Grid BuildFooter()
    {
        var clear = new Button
        {
            Text = "Clear all",
            Style = Theme.Palette.GetStyle("GhostButton"),
            MinimumHeightRequest = 48,
            IsVisible = ClearCommand is not null
        };
        clear.Clicked += (_, _) => Clear();

        var apply = new Button
        {
            Text = ApplyCommand is null ? "Show results" :
                string.IsNullOrWhiteSpace(ApplyButtonText) ? "Search" : ApplyButtonText,
            Style = Theme.Palette.GetStyle("GoldButton"),
            MinimumHeightRequest = 48
        };
        apply.Clicked += (_, _) =>
        {
            if (ApplyCommand?.CanExecute(null) == true)
                ApplyCommand.Execute(null);
            _ = CloseAsync();
        };

        var footer = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) }
        };
        footer.Add(clear);
        footer.Add(apply, 1);
        return footer;
    }

    private void Remove()
    {
        if (_overlay is not null)
        {
            // Free the filter controls so the next open can host them again.
            if (DrawerContent?.Parent is ScrollView scroll)
                scroll.Content = null;
            (_overlay.Parent as Grid)?.Children.Remove(_overlay);
        }
        _overlay = null;
        _scrim = null;
        _sheet = null;
        IsOpen = false;
    }

    private Page? FindPage()
    {
        for (Element? current = this; current is not null; current = current.Parent)
            if (current is Page page)
                return page;
        return null;
    }

    private static Grid? FindHost(Page page)
    {
        if (page is not ContentPage content)
            return null;
        if (content.Content is Grid grid)
            return grid;
        if (content.Content is not { } old)
            return null;
        // Rare: the page has no Grid at its root. Wrap it once, so the sheet has somewhere to sit.
        var host = new Grid();
        content.Content = host;
        host.Children.Add(old);
        return host;
    }
}
