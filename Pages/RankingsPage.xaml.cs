using JPL.Services;
using JPL.ViewModels;

namespace JPL.Pages;

public partial class RankingsPage : ContentPage
{
    private readonly RankingsViewModel _vm;
    private readonly RefreshGate _refresh = new();

    public RankingsPage(RankingsViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        PageSafe.Run(() => _refresh.RunIfStaleAsync(() => _vm.LoadCommand.ExecuteAsync(null), () => string.IsNullOrEmpty(_vm.ErrorMessage)));
    }
}
