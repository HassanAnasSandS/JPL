using JPL.Domain;
using JPL.Services;
using JPL.ViewModels;

namespace JPL.Pages;

public partial class PlayersPage : ContentPage
{
    private readonly PlayersViewModel _vm;
    private readonly RefreshGate _refresh = new();

    public PlayersPage(PlayersViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    /// <summary>Room for the row buttons; a narrow page shows the "more" menu instead.</summary>
    public bool IsWide { get; private set; }
    public bool IsNarrow => !IsWide;

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        var wide = width >= 720;
        if (width <= 0 || wide == IsWide)
            return;
        IsWide = wide;
        OnPropertyChanged(nameof(IsWide));
        OnPropertyChanged(nameof(IsNarrow));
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

    private void OnRowTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is Player player)
            PageSafe.Run(() => _vm.ViewCommand.ExecuteAsync(player));
    }

    private void OnMoreTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is Player player)
            PageSafe.Run(() => _vm.ShowActionsCommand.ExecuteAsync(player));
    }

    private void OnEditClicked(object? sender, EventArgs e)
    {
        if (!_vm.CanWrite)
            return;
        if (sender is not Button { CommandParameter: Player player })
            return;
        PageSafe.Run(() => _vm.EditCommand.ExecuteAsync(player));
    }

    private void OnToggleActiveClicked(object? sender, EventArgs e)
    {
        if (!_vm.CanWrite)
            return;
        if (sender is not Button { CommandParameter: Player player })
            return;
        PageSafe.Run(() => _vm.ToggleActiveCommand.ExecuteAsync(player));
    }

    private void OnDeleteClicked(object? sender, EventArgs e)
    {
        if (!_vm.CanWrite)
            return;
        if (sender is not Button { CommandParameter: Player player })
            return;
        PageSafe.Run(() => _vm.DeleteCommand.ExecuteAsync(player));
    }
}
