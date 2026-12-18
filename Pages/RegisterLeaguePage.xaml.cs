using JPL.ViewModels;

namespace JPL.Pages;

public partial class RegisterLeaguePage : ContentPage
{
    private readonly RegisterLeagueViewModel _vm;

    public RegisterLeaguePage(RegisterLeagueViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override bool OnBackButtonPressed()
    {
        PageSafe.Run(() => _vm.CancelAsync());
        return true;
    }
}
