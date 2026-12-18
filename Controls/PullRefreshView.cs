using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace JPL.Controls;

/// <summary>
/// Pull-to-refresh that always ends its spinner. A plain RefreshView bound to IsBusy sticks when the
/// load returns early: a two-way binding marks the page busy before the load starts, so a load
/// guarded by "if (IsBusy) return" never runs and nothing resets the flag.
/// Here the pull runs <see cref="LoadCommand"/> itself and stops the spinner when that load ends.
/// </summary>
public sealed class PullRefreshView : RefreshView
{
    /// <summary>Lets the native pull gesture finish before a local (synchronous SQLite) load starts.</summary>
    private static readonly TimeSpan StartDelay = TimeSpan.FromMilliseconds(50);
    /// <summary>A dead network call must not leave the spinner on screen.</summary>
    private static readonly TimeSpan MaxSpin = TimeSpan.FromSeconds(45);

    public static readonly BindableProperty LoadCommandProperty =
        BindableProperty.Create(nameof(LoadCommand), typeof(ICommand), typeof(PullRefreshView));

    public static readonly BindableProperty BusyProperty =
        BindableProperty.Create(nameof(Busy), typeof(bool), typeof(PullRefreshView), false, BindingMode.OneWay,
            propertyChanged: (view, _, _) => ((PullRefreshView)view).ShowBusy());

    private bool _pulling;
    private bool _showingBusy;

    public PullRefreshView() => Refreshing += OnRefreshing;

    /// <summary>The page's load. Use this instead of <see cref="RefreshView.Command"/>.</summary>
    public ICommand? LoadCommand
    {
        get => (ICommand?)GetValue(LoadCommandProperty);
        set => SetValue(LoadCommandProperty, value);
    }

    /// <summary>Page is loading for another reason (first open, filter): show the spinner, do not reload.</summary>
    public bool Busy
    {
        get => (bool)GetValue(BusyProperty);
        set => SetValue(BusyProperty, value);
    }

    private void ShowBusy()
    {
        if (_pulling)
            return;
        _showingBusy = true;
        try { IsRefreshing = Busy; }
        finally { _showingBusy = false; }
    }

    private async void OnRefreshing(object? sender, EventArgs e)
    {
        if (_showingBusy || _pulling)
            return;

        _pulling = true;
        try
        {
            await Task.Delay(StartDelay);
            await Task.WhenAny(RunLoadAsync(), Task.Delay(MaxSpin));
        }
        catch (Exception ex)
        {
            // Pages report load errors themselves.
            System.Diagnostics.Debug.WriteLine(ex);
        }
        finally
        {
            _pulling = false;
            IsRefreshing = false;
        }
    }

    private async Task RunLoadAsync()
    {
        if (LoadCommand is IAsyncRelayCommand load)
        {
            // Already loading: that load is the refresh, just wait for it.
            if (load.IsRunning)
                await (load.ExecutionTask ?? Task.CompletedTask);
            else if (load.CanExecute(null))
                await load.ExecuteAsync(null);
        }
        else if (LoadCommand?.CanExecute(null) == true)
        {
            LoadCommand.Execute(null);
        }
    }
}
