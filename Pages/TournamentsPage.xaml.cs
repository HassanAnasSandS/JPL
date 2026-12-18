using JPL.Services;
using JPL.ViewModels;

namespace JPL.Pages;

public partial class TournamentsPage : ContentPage
{
    private readonly TournamentsViewModel _vm;
    private readonly RefreshGate _refresh = new();

    public TournamentsPage(TournamentsViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        PageSafe.Run(() => _refresh.RunIfStaleAsync(() => _vm.LoadCommand.ExecuteAsync(null), () => string.IsNullOrEmpty(_vm.ErrorMessage)));
    }

    private void OnAddClicked(object? sender, EventArgs e)
    {
        if (!_vm.CanWrite) return;
        PageSafe.Run(() => Shell.Current.GoToAsync(nameof(TournamentEditPage)));
    }

    private void OnOpenClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: TournamentRow row })
            PageSafe.Run(() => _vm.OpenCommand.ExecuteAsync(row));
    }

    private void OnEditClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: TournamentRow row })
            PageSafe.Run(() => _vm.EditCommand.ExecuteAsync(row));
    }

    private void OnDeleteClicked(object? sender, EventArgs e)
    {
        if (sender is Button { CommandParameter: TournamentRow row })
            PageSafe.Run(() => _vm.DeleteCommand.ExecuteAsync(row));
    }
}
