using JPL.ViewModels;

namespace JPL.Pages;

public partial class ScoringPage : ContentPage
{
    private readonly ScoringViewModel _vm;
    private bool? _wide;

    public ScoringPage(ScoringViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        (Shell.Current as AppShell)?.EnsureDesktopSidebar();
        PageSafe.Run(() => _vm.InitializeAsync());
    }

    /// <summary>
    /// Tall screen: the pad stays at the bottom under the thumb while the rest scrolls.
    /// Wide screen (desktop, tablet, phone on its side): the pad is its own column on the right.
    /// </summary>
    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0 || height <= 0)
            return;

        var wide = width >= 900 || (width >= 600 && width > height);
        PadScroll.MaximumHeightRequest = wide ? double.PositiveInfinity : height * 0.68;
        if (_wide == wide)
            return;

        if (_wide is null && wide && width >= 900)
            _vm.ShowInningsCard = true;
        _wide = wide;

        Layout.ColumnDefinitions.Clear();
        Layout.RowDefinitions.Clear();
        Layout.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        Layout.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        if (wide)
            Layout.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(width >= 900 ? 420 : 320)));
        else
            Layout.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Grid.SetRow(PadPanel, wide ? 0 : 1);
        Grid.SetColumn(PadPanel, wide ? 1 : 0);
    }
}
