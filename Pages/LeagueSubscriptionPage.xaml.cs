using JPL.ViewModels;

namespace JPL.Pages;

/// <summary>Platform admin: league fees — status, record a payment, history, trial date.</summary>
public partial class LeagueSubscriptionPage : ContentPage
{
    private readonly LeagueSubscriptionViewModel _vm;

    public LeagueSubscriptionPage(LeagueSubscriptionViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        PageSafe.Run(() => _vm.InitializeAsync());
    }
}
