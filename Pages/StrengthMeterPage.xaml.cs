using JPL.Services;
using JPL.ViewModels;

namespace JPL.Pages;

public partial class StrengthMeterPage : ContentPage
{
    private readonly StrengthMeterViewModel _vm;
    private readonly RefreshGate _refresh = new();

    public StrengthMeterPage(StrengthMeterViewModel vm)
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
