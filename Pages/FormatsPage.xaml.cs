using JPL.Services;
using JPL.ViewModels;

namespace JPL.Pages;

public partial class FormatsPage : ContentPage
{
    private readonly FormatsViewModel _vm;
    private readonly RefreshGate _refresh = new();

    public FormatsPage(FormatsViewModel vm)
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
        PageSafe.Run(() => Shell.Current.GoToAsync(nameof(FormatEditPage)));
    }

    private void OnEditClicked(object? sender, EventArgs e)
    {
        if (!_vm.CanWrite) return;
        if (sender is Button { CommandParameter: FormatRow row })
            PageSafe.Run(() => _vm.EditCommand.ExecuteAsync(row));
    }

    private void OnDeleteClicked(object? sender, EventArgs e)
    {
        if (!_vm.CanWrite) return;
        if (sender is Button { CommandParameter: FormatRow row })
            PageSafe.Run(() => _vm.DeleteCommand.ExecuteAsync(row));
    }
}
