using Microsoft.EntityFrameworkCore;
using JPL.Data;
using JPL.Services;

namespace JPL;

public partial class App : Application
{
    private readonly IServiceProvider _services;
    private readonly IAuthService _auth;
    private readonly IAppNavigator _navigator;
    private readonly IAppStartupStatus _startup;

    public App(
        IServiceProvider services,
        IAuthService auth,
        IAppNavigator navigator,
        IAppStartupStatus startup)
    {
        InitializeComponent();
        Theme.Palette.Apply(this);
        CrashGuard.Install();
        PageAppearing += (_, page) => AppBusy.AttachToPage(page);
        _services = services;
        _auth = auth;
        _navigator = navigator;
        _startup = startup;

        // League subscription changed (e.g. grace → read-only, or renewed): tell the user now.
        LeagueSubscriptionState.Changed += _ => MainThread.BeginInvokeOnMainThread(async () =>
        {
            var league = _services.GetService(typeof(ILeagueContext)) as ILeagueContext;
            if (league is not null)
                await LeagueSubscriptionNotice.ShowIfNeededAsync(_auth, league).ConfigureAwait(true);
        });
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        InstallDataGuard.PrepareForLaunch();
        _auth.RestoreLocalSession();
        MauiProgram.StartInitialize(_services);

        var startingMessage = _auth.IsAuthenticated ? "Opening your account…" : "Starting Cric360…";
        _startup.SetBusy(startingMessage);

        var splash = new Pages.SplashPage(_startup);
        splash.SetStatus(startingMessage);

        var main = new Window
        {
            Title = "Cric360",
            Page = splash
#if WINDOWS
            ,
            Width = 1280,
            Height = 800
#endif
        };
        _navigator.Attach(main);
        // Automatic background Sync (League Admin home league only; manual Sync unchanged).
        var autoSync = _services.GetRequiredService<IAutoSyncScheduler>();
        autoSync.Start();
        main.Resumed += (_, _) => autoSync.SetAppForeground(true);

        // Do not build AppShell here — that used to freeze the native splash logo
        // for several seconds with no spinner. Paint splash first, then continue.
        main.Created += async (_, _) =>
        {
            try
            {
                await Task.Delay(80).ConfigureAwait(true);
                _auth.RestoreLocalSession();
                if (_auth.IsAuthenticated)
                {
                    _startup.SetBusy("Opening your account…");
                    splash.SetStatus("Opening your account…");
                    await _navigator.ContinueAfterAuthAsync(freshLogin: false).ConfigureAwait(true);
                    if (_auth.IsAuthenticated)
                        _ = ValidateSessionInBackgroundAsync();
                    else
                        await _navigator.ShowLoginAsync().ConfigureAwait(true);
                }
                else
                {
                    await _navigator.ShowLoginAsync().ConfigureAwait(true);
                }
            }
            catch
            {
                _auth.RestoreLocalSession();
                if (_auth.IsAuthenticated)
                    await _navigator.ContinueAfterAuthAsync(freshLogin: false).ConfigureAwait(true);
                else
                    await _navigator.ShowLoginAsync().ConfigureAwait(true);
            }
            finally
            {
                _startup.Clear();
            }
        };

        main.Stopped += (_, _) =>
        {
            autoSync.SetAppForeground(false);
            // Recents swipe kills the process after Stopped. Flush login to disk
            // here — never call the API (a 401 used to wipe the saved session).
            _auth.FlushPersistedSession();
            CheckpointLocalDb();
        };
        main.Deactivated += (_, _) =>
        {
            _auth.FlushPersistedSession();
            CheckpointLocalDb();
        };
        main.Destroying += (_, _) =>
        {
            _auth.FlushPersistedSession();
            CheckpointLocalDb();
        };

        return main;
    }

    private async Task ValidateSessionInBackgroundAsync()
    {
        try
        {
            await _auth.ValidateRemoteSessionAsync().ConfigureAwait(false);
            if (_auth.IsAuthenticated)
                return;

            // Only deleted / deactivated accounts clear the session.

            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                await _navigator.ShowLoginAsync().ConfigureAwait(true);
            }).ConfigureAwait(false);
        }
        catch (SessionExpiredException)
        {
            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                await _navigator.ShowLoginAsync().ConfigureAwait(true);
            }).ConfigureAwait(false);
        }
        catch
        {
            /* offline / timeout — keep local session */
        }
    }

    private void CheckpointLocalDb()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await MauiProgram.WhenReadyAsync().ConfigureAwait(false);
                var factory = _services.GetRequiredService<IDbContextFactory<JplDbContext>>();
                await using var db = await factory.CreateDbContextAsync().ConfigureAwait(false);
                await DbBootstrap.CheckpointAsync(db).ConfigureAwait(false);
            }
            catch
            {
                /* ignore */
            }
        });
    }

}
