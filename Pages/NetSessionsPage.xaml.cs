using JPL.Services;
using JPL.ViewModels;

namespace JPL.Pages;

public partial class NetSessionsPage : ContentPage
{
    private readonly NetSessionsViewModel _vm;
    private readonly RefreshGate _refresh = new();

    public NetSessionsPage(NetSessionsViewModel vm)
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
        if (!_vm.CanWrite)
            return;
        PageSafe.Run(() => _vm.AddCommand.ExecuteAsync(null));
    }

    private void OnScoreClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: NetSessionListItem session })
            return;
        PageSafe.Run(() => _vm.OpenCommand.ExecuteAsync(session));
    }

    private void OnDeleteClicked(object? sender, EventArgs e)
    {
        if (!_vm.CanWrite)
            return;
        if (sender is not Button { CommandParameter: NetSessionListItem session })
            return;
        PageSafe.Run(() => _vm.DeleteCommand.ExecuteAsync(session));
    }
}
