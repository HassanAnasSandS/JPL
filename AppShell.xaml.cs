using JPL.Controls;
using JPL.Pages;
using JPL.Services;
using Microsoft.Maui.Controls.Shapes;

namespace JPL;

public partial class AppShell : Shell
{
    private static int _routesRegistered;

    private readonly IAuthService _auth;
    private readonly IAppNavigator _navigator;
    private readonly ILeagueContext _league;
    private readonly IAppWorkspace _workspace;
    private readonly IServiceProvider _services;
    private readonly Label _pendingLabel;
    private readonly Label _leagueLabel;
    private readonly Dictionary<string, Border> _sidebarButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Label> _sidebarLabels = new(StringComparer.OrdinalIgnoreCase);
    private View? _flyoutHeaderView;
    private View? _flyoutFooterView;
    private int _flyoutNavBusy;
    private int _applyingFlyout;
    private readonly Dictionary<string, AppIcon> _sidebarIcons = new(StringComparer.OrdinalIgnoreCase);
    private const double SidebarWidth = 280;
    private static readonly Color SidebarAccent = Theme.Palette.Get("Secondary");
    private static readonly Color SidebarText = Theme.Palette.Get("NightMuted");
    private static readonly Color SidebarSelectedBg = Theme.Palette.Get("NightRaised");

    /// <summary>
    /// Automatic Sync must not compete with scoring or overwrite a form being edited:
    /// pause it while a scoring page or any edit page is on screen.
    /// </summary>
    private void UpdateAutoSyncPause()
    {
        var page = CurrentPage;
        var scoring = page is ScoringPage or NetsScoringPage;
        var editing = page?.GetType().Name.EndsWith("EditPage", StringComparison.Ordinal) == true;
        _services.GetService<IAutoSyncScheduler>()?.SetPagePause(editing, scoring);
    }

    /// <summary>Menu sections, in order. A route that is in none of them (Users workspace) is listed first, without a heading.</summary>
    private static readonly (string Title, string[] Routes)[] SidebarSections =
    [
        ("PLAY", ["matches", "nets", "tournaments", "series", "auctions"]),
        ("SQUAD", ["players", "teams"]),
        ("INSIGHTS", ["stats", "rankings", "halloffame", "strengthmeter"]),
        ("MANAGE", ["venues", "venuebookings", "expenses", "formats"]),
    ];
#if WINDOWS
    private Microsoft.UI.Xaml.Controls.NavigationView? _winNav;
#endif

    public AppShell(
        IServiceProvider services,
        IAuthService auth,
        IAppNavigator navigator,
        ILeagueContext league,
        IAppWorkspace workspaceStore)
    {
        InitializeComponent();
        _auth = auth;
        _navigator = navigator;
        _league = league;
        _workspace = workspaceStore;
        _services = services;

        EnsureRoutesRegistered(services);
        Navigated += (_, args) =>
        {
            AndroidScreenState.Save(
                _auth.Current,
                _league.CurrentLeagueId,
                args.Current?.Location?.OriginalString);
            Dispatcher.Dispatch(EnsureDesktopSidebar);
            UpdateAutoSyncPause();
        };
        HandlerChanged += OnShellHandlerChanged;
        Loaded += (_, _) =>
        {
            ApplyPlatformFlyout();
            EnsureDesktopSidebar();
            // Subscription ending / grace / expired: once-a-day reminder for the league's admin & users.
            Dispatcher.Dispatch(async () =>
                await LeagueSubscriptionNotice.ShowIfNeededAsync(_auth, _league).ConfigureAwait(true));
        };
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CurrentItem))
                UpdateSidebarSelection();
        };

        Items.Clear();

        var session = _auth.Current;
        var currentWorkspace = _workspace.Current;
        if (currentWorkspace == AppWorkspace.Users && session?.CanManagePlatform != true)
            currentWorkspace = AppWorkspace.Leagues;
        if (session?.CanManagePlatform == true
            && currentWorkspace is not AppWorkspace.Users)
            currentWorkspace = AppWorkspace.Users;

        if (currentWorkspace == AppWorkspace.Users)
        {
            Items.Add(CreateFlyout("Users", "users", "usershome", () => services.GetRequiredService<UsersPage>()));
            // SuperAdmin League management: league records (create / edit / activate / delete).
            if (session?.CanManageLeagues == true)
                Items.Add(CreateFlyout("Leagues", "leaguemanagement", "leaguemanagementhome", () => services.GetRequiredService<LeagueManagementPage>()));
        }
        else
        {
            var showLeagueCatalog = session?.CanViewCatalogFor(_league.CurrentLeagueId) == true;
            if (showLeagueCatalog)
            {
                Items.Add(CreateFlyout("Players", "players", "playershome", () => services.GetRequiredService<PlayersPage>()));
                Items.Add(CreateFlyout("Teams", "teams", "teamshome", () => services.GetRequiredService<TeamsPage>()));
            }
            Items.Add(CreateFlyout("Matches", "matches", "matcheshome", () => services.GetRequiredService<MatchesPage>()));
            Items.Add(CreateFlyout("Nets Practice", "nets", "netshome", () => services.GetRequiredService<NetSessionsPage>()));
            Items.Add(CreateFlyout("Tournaments", "tournaments", "tournamentshome", () => services.GetRequiredService<TournamentsPage>()));
            Items.Add(CreateFlyout("Series", "series", "serieshome", () => services.GetRequiredService<SeriesPage>()));
            Items.Add(CreateFlyout("Auction/Drafting", "auctions", "auctionshome", () => services.GetRequiredService<AuctionsPage>()));
            if (showLeagueCatalog)
            {
                Items.Add(CreateFlyout("Venues", "venues", "venueshome", () => services.GetRequiredService<VenuesPage>()));
                Items.Add(CreateFlyout("Venue Bookings", "venuebookings", "venuebookingshome", () => services.GetRequiredService<VenueBookingsPage>()));
                Items.Add(CreateFlyout("Expenses", "expenses", "expenseshome", () => services.GetRequiredService<ExpensesPage>()));
                Items.Add(CreateFlyout("Formats", "formats", "formatshome", () => services.GetRequiredService<FormatsPage>()));
            }
            Items.Add(CreateFlyout("Statistics", "stats", "statshome", () => services.GetRequiredService<StatsPage>()));
            Items.Add(CreateFlyout("Rankings", "rankings", "rankingshome", () => services.GetRequiredService<RankingsPage>()));
            Items.Add(CreateFlyout("Hall of Fame", "halloffame", "halloffamehome", () => services.GetRequiredService<HallOfFamePage>()));
            Items.Add(CreateFlyout("Strength Meter", "strengthmeter", "strengthmeterhome", () => services.GetRequiredService<StrengthMeterPage>()));
        }

        _pendingLabel = new Label
        {
            Text = currentWorkspace == AppWorkspace.Users
                    ? "Accounts"
                    : "Live",
            FontSize = 12,
            TextColor = SidebarText,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 2
        };

        _leagueLabel = new Label
        {
            Text = currentWorkspace == AppWorkspace.Users
                        ? "Users & Leagues"
                        : string.IsNullOrWhiteSpace(_league.CurrentLeagueName)
                                ? "Select a league"
                                : _league.CurrentLeagueName,
            FontSize = 16,
            FontFamily = "OpenSansSemibold",
            TextColor = Colors.White,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 1
        };

        var brand = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
            ColumnSpacing = 12
        };
        brand.Add(new Image
        {
            Source = "cric360_logo.png",
            WidthRequest = 56,
            HeightRequest = 56,
            Aspect = Aspect.AspectFit,
            VerticalOptions = LayoutOptions.Center
        });
        brand.Add(new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { _leagueLabel, _pendingLabel }
        }, 1);

        var header = new VerticalStackLayout
        {
            Padding = new Thickness(16, 16, 16, 8),
            Spacing = 12,
            HorizontalOptions = LayoutOptions.Fill,
            Children = { brand }
        };
        _flyoutHeaderView = header;

        if (session is not null)
        {
            header.Children.Add(CreateSidebarAction("home", "Home", async () =>
            {
                await AppBusy.RunAsync(async () =>
                {
                    _workspace.Clear();
                    await _navigator.ShowModeChooserAsync();
                }).ConfigureAwait(true);
            }));
        }

        var footer = new VerticalStackLayout
        {
            Padding = new Thickness(16, 10, 16, 16),
            Spacing = 8,
            HorizontalOptions = LayoutOptions.Fill
        };

        // Sync logs (manual Sync lives on that page): League Admin + home league only.
        if (currentWorkspace == AppWorkspace.Leagues
            && session is not null
            && LeagueSyncPolicy.AllowsLocalOfflineSync(session, _league.CurrentLeagueId))
        {
            footer.Children.Add(CreateSidebarAction("sync", "Sync logs", async () =>
            {
                try
                {
                    await Shell.Current.GoToAsync(nameof(SyncLogsPage)).ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    await DisplayAlert("Sync logs", NetworkUi.UserMessage(ex), "OK").ConfigureAwait(true);
                }
            }));
        }

        footer.Children.Add(CreateAccountCard(session));
        _flyoutFooterView = footer;
        FlyoutHeader = null;
        FlyoutFooter = null;
        BuildSidebarContent();

        Appearing += async (_, _) =>
        {
            await RefreshLeagueNameAsync().ConfigureAwait(true);
            await RefreshPendingAsync().ConfigureAwait(true);
        };
        // Defer pending-count so shell paints before first SQLite hit.
        _ = Task.Run(async () =>
        {
            await Task.Delay(200).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(RefreshPendingAsync).ConfigureAwait(false);
        });

        ApplyPlatformFlyout();
    }

    private static void EnsureRoutesRegistered(IServiceProvider services)
    {
        // Shell routes are process-global — registering again after logout/login throws and blocks login.
        if (Interlocked.Exchange(ref _routesRegistered, 1) == 1)
            return;

        Routing.RegisterRoute(nameof(PlayerEditPage), new DiRouteFactory<PlayerEditPage>(services));
        Routing.RegisterRoute(nameof(TeamEditPage), new DiRouteFactory<TeamEditPage>(services));
        Routing.RegisterRoute(nameof(MatchEditPage), new DiRouteFactory<MatchEditPage>(services));
        Routing.RegisterRoute(nameof(ScoringPage), new DiRouteFactory<ScoringPage>(services));
        Routing.RegisterRoute(nameof(MatchScorecardPage), new DiRouteFactory<MatchScorecardPage>(services));
        Routing.RegisterRoute(nameof(MatchAnalyticsPage), new DiRouteFactory<MatchAnalyticsPage>(services));
        Routing.RegisterRoute(nameof(NetSessionEditPage), new DiRouteFactory<NetSessionEditPage>(services));
        Routing.RegisterRoute(nameof(NetsScoringPage), new DiRouteFactory<NetsScoringPage>(services));
        Routing.RegisterRoute(nameof(NetSessionScorecardPage), new DiRouteFactory<NetSessionScorecardPage>(services));
        Routing.RegisterRoute(nameof(AuctionEditPage), new DiRouteFactory<AuctionEditPage>(services));
        Routing.RegisterRoute(nameof(AuctionReportPage), new DiRouteFactory<AuctionReportPage>(services));
        Routing.RegisterRoute(nameof(UserEditPage), new DiRouteFactory<UserEditPage>(services));
        Routing.RegisterRoute(nameof(VenueBookingEditPage), new DiRouteFactory<VenueBookingEditPage>(services));
        Routing.RegisterRoute(nameof(ExpenseEditPage), new DiRouteFactory<ExpenseEditPage>(services));
        Routing.RegisterRoute(nameof(VenueEditPage), new DiRouteFactory<VenueEditPage>(services));
        Routing.RegisterRoute(nameof(FormatEditPage), new DiRouteFactory<FormatEditPage>(services));
        Routing.RegisterRoute(nameof(SyncLogsPage), new DiRouteFactory<SyncLogsPage>(services));
        Routing.RegisterRoute(nameof(TournamentEditPage), new DiRouteFactory<TournamentEditPage>(services));
        Routing.RegisterRoute(nameof(TournamentDetailPage), new DiRouteFactory<TournamentDetailPage>(services));
        Routing.RegisterRoute(nameof(SeriesEditPage), new DiRouteFactory<SeriesEditPage>(services));
        Routing.RegisterRoute(nameof(SeriesDetailPage), new DiRouteFactory<SeriesDetailPage>(services));
        Routing.RegisterRoute(nameof(LeagueEditPage), new DiRouteFactory<LeagueEditPage>(services));
        Routing.RegisterRoute(nameof(LeagueManageEditPage), new DiRouteFactory<LeagueManageEditPage>(services));
        Routing.RegisterRoute(nameof(LeagueSubscriptionPage), new DiRouteFactory<LeagueSubscriptionPage>(services));
    }

    private async Task RefreshLeagueNameAsync()
    {
        if (_workspace.Current == AppWorkspace.Users)
            return;
        if (_league.CurrentLeagueId is not Guid id)
            return;
        try
        {
            var name = _league.CurrentLeagueName;
            if (string.IsNullOrWhiteSpace(name))
            {
                var league = await _services.GetRequiredService<ILeagueService>().GetAsync(id).ConfigureAwait(true);
                if (league is not null)
                {
                    _league.Set(league.Id, league.Name);
                    name = league.Name;
                }
            }

            if (!string.IsNullOrWhiteSpace(name))
                _leagueLabel.Text = name;
        }
        catch
        {
            /* keep placeholder */
        }
    }

    private async Task RefreshPendingAsync()
    {
        if (_workspace.Current == AppWorkspace.Users)
        {
            _pendingLabel.Text = "Accounts";
            return;
        }
        try
        {
            var live = _services.GetRequiredService<ILivePublisher>();
            var pendingLive = await live.GetPendingCountAsync().ConfigureAwait(true);
            var pendingSync = await _services.GetRequiredService<ISyncService>()
                .GetPendingCountAsync().ConfigureAwait(true);
            _pendingLabel.Text = pendingLive == 0 && pendingSync == 0
                ? "Synced"
                : $"Pending · Live {pendingLive} · Sync {pendingSync}";
        }
        catch
        {
            _pendingLabel.Text = "Live status unavailable";
        }
    }

    internal void EnsureDesktopSidebar()
    {
        if (CurrentPage is not null)
            Shell.SetFlyoutBehavior(CurrentPage, PlatformFlyoutBehavior);

        if (PlatformFlyoutBehavior == FlyoutBehavior.Locked)
            FlyoutIsPresented = true;

#if WINDOWS
        ConfigureWindowsPane();
#endif
    }

    internal void ApplyPlatformFlyout()
    {
        if (Interlocked.Exchange(ref _applyingFlyout, 1) == 1)
            return;

        try
        {
            var behavior = PlatformFlyoutBehavior;
            FlyoutBehavior = behavior;
            FlyoutWidth = ResolveFlyoutWidth();
            if (behavior == FlyoutBehavior.Locked)
                FlyoutIsPresented = true;

            if (CurrentPage is not null)
                Shell.SetFlyoutBehavior(CurrentPage, behavior);

#if WINDOWS
            ConfigureWindowsPane();
#endif
        }
        finally
        {
            Interlocked.Exchange(ref _applyingFlyout, 0);
        }
    }

    private static double ResolveFlyoutWidth()
    {
        if (PlatformFlyoutBehavior == FlyoutBehavior.Locked)
            return SidebarWidth;

        try
        {
            var display = DeviceDisplay.MainDisplayInfo;
            var pageWidth = display.Width / display.Density;
            if (pageWidth > 0)
                return Math.Clamp(pageWidth * 0.82, 240, SidebarWidth);
        }
        catch
        {
            /* keep default */
        }

        return SidebarWidth;
    }

    private static FlyoutBehavior PlatformFlyoutBehavior =>
#if WINDOWS || MACCATALYST
        FlyoutBehavior.Flyout;
#else
        DeviceInfo.Idiom == DeviceIdiom.Desktop ? FlyoutBehavior.Locked : FlyoutBehavior.Flyout;
#endif

    private void OnShellHandlerChanged(object? sender, EventArgs e)
    {
#if WINDOWS
        _winNav = null;
#endif
        ApplyPlatformFlyout();
#if WINDOWS
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(50), ConfigureWindowsPane);
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(250), ConfigureWindowsPane);
#endif
    }

    private void BuildSidebarContent()
    {
        _sidebarButtons.Clear();
        _sidebarLabels.Clear();
        var menu = new VerticalStackLayout
        {
            Padding = new Thickness(10, 0, 10, 12),
            Spacing = 2,
            HorizontalOptions = LayoutOptions.Fill
        };

        _sidebarIcons.Clear();
        var items = Items.OfType<FlyoutItem>()
            .Where(f => !string.IsNullOrWhiteSpace(f.Route))
            .ToList();
        var sectioned = SidebarSections.SelectMany(x => x.Routes).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items.Where(i => !sectioned.Contains(i.Route)))
            menu.Children.Add(CreateSidebarButton(item.Route, item.Title));

        foreach (var (title, routes) in SidebarSections)
        {
            var inSection = routes
                .Select(r => items.FirstOrDefault(i => string.Equals(i.Route, r, StringComparison.OrdinalIgnoreCase)))
                .OfType<FlyoutItem>()
                .ToList();
            if (inSection.Count == 0)
                continue;

            menu.Children.Add(new Label
            {
                Text = title,
                FontFamily = "OpenSansSemibold",
                FontSize = 11,
                CharacterSpacing = 1,
                TextColor = Theme.Palette.Get("NightDim"),
                Margin = new Thickness(12, 14, 0, 4)
            });
            foreach (var item in inSection)
                menu.Children.Add(CreateSidebarButton(item.Route, item.Title));
        }

        var scroll = new ScrollView
        {
            Content = menu,
            Orientation = ScrollOrientation.Vertical,
            VerticalScrollBarVisibility = ScrollBarVisibility.Default,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            VerticalOptions = LayoutOptions.Fill,
            HorizontalOptions = LayoutOptions.Fill
        };
        scroll.HandlerChanged += OnFlyoutScrollHandlerChanged;

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto)
            },
            VerticalOptions = LayoutOptions.Fill,
            HorizontalOptions = LayoutOptions.Fill,
            BackgroundColor = Theme.Palette.Get("Night")
        };
        if (_flyoutHeaderView is not null)
            root.Add(_flyoutHeaderView, 0, 0);
        root.Add(scroll, 0, 1);
        if (_flyoutFooterView is not null)
            root.Add(_flyoutFooterView, 0, 2);

        var busyLayer = AppBusy.CreateLayer();
        Grid.SetRowSpan(busyLayer, 3);
        root.Add(busyLayer, 0, 0);

        AppBusy.Changed += visible =>
        {
            if (_flyoutHeaderView is not null)
                _flyoutHeaderView.IsEnabled = !visible;
            scroll.IsEnabled = !visible;
            if (_flyoutFooterView is not null)
                _flyoutFooterView.IsEnabled = !visible;
        };

        FlyoutContent = root;
        UpdateSidebarSelection();
    }

    private Border CreateSidebarButton(string route, string title)
    {
        var icon = new AppIcon { Glyph = route, Size = 20, Color = SidebarText };
        var label = new Label
        {
            Text = title,
            TextColor = SidebarText,
            FontFamily = "OpenSansSemibold",
            FontSize = 14,
            VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 1
        };
        var border = SidebarRow(icon, label, 44);
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
            await AppBusy.RunAsync(() => GoToFlyoutRootAsync(route, title)).ConfigureAwait(true);
        border.GestureRecognizers.Add(tap);
        var hover = new PointerGestureRecognizer();
        hover.PointerEntered += (_, _) =>
        {
            if (!IsSelectedRoute(route))
                border.BackgroundColor = Theme.Palette.Get("NightCard");
        };
        hover.PointerExited += (_, _) =>
        {
            if (!IsSelectedRoute(route))
                border.BackgroundColor = Colors.Transparent;
        };
        border.GestureRecognizers.Add(hover);
        SemanticProperties.SetDescription(border, title);

        _sidebarButtons[route] = border;
        _sidebarLabels[route] = label;
        _sidebarIcons[route] = icon;
        return border;
    }

    /// <summary>Outlined row above and below the menu: Home, Sync logs.</summary>
    private static Border CreateSidebarAction(string glyph, string title, Func<Task> run)
    {
        var border = SidebarRow(
            new AppIcon { Glyph = glyph, Size = 18, Color = Colors.White },
            new Label
            {
                Text = title,
                TextColor = Colors.White,
                FontFamily = "OpenSansSemibold",
                FontSize = 14,
                VerticalOptions = LayoutOptions.Center
            },
            44);
        border.BackgroundColor = Theme.Palette.Get("NightCard");
        border.Stroke = new SolidColorBrush(Theme.Palette.Get("NightLine"));
        border.StrokeThickness = 1;
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await run().ConfigureAwait(true);
        border.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(border, title);
        return border;
    }

    private static Border SidebarRow(View icon, View label, double height)
    {
        var row = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
            ColumnSpacing = 12,
            VerticalOptions = LayoutOptions.Center
        };
        row.Add(icon);
        row.Add(label, 1);
        return new Border
        {
            StrokeThickness = 0,
            Padding = new Thickness(12, 0),
            HeightRequest = height,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            BackgroundColor = Colors.Transparent,
            HorizontalOptions = LayoutOptions.Fill,
            Content = row
        };
    }

    /// <summary>Who is signed in, with sign out beside it.</summary>
    private Border CreateAccountCard(AuthSession? session)
    {
        var name = session?.SignedInName ?? string.Empty;
        var role = session?.RoleLabel ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
            (name, role) = (role, string.Empty);
        if (string.Equals(name, role, StringComparison.OrdinalIgnoreCase))
            role = string.Empty;

        var text = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label
                {
                    Text = string.IsNullOrWhiteSpace(name) ? "Guest" : name,
                    TextColor = Colors.White,
                    FontFamily = "OpenSansSemibold",
                    FontSize = 14,
                    LineBreakMode = LineBreakMode.TailTruncation,
                    MaxLines = 1
                }
            }
        };
        if (!string.IsNullOrWhiteSpace(role))
        {
            text.Children.Add(new Label
            {
                Text = role,
                TextColor = SidebarText,
                FontSize = 12,
                LineBreakMode = LineBreakMode.TailTruncation,
                MaxLines = 1
            });
        }

        var logout = new Border
        {
            WidthRequest = 44,
            HeightRequest = 44,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            BackgroundColor = Theme.Palette.Get("NightRaised"),
            Content = new AppIcon { Glyph = "logout", Size = 18, Color = Color.FromArgb("#FF8A85") }
        };
        SemanticProperties.SetDescription(logout, "Logout");
        ToolTipProperties.SetText(logout, "Logout");
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await ConfirmLogoutAsync().ConfigureAwait(true);
        logout.GestureRecognizers.Add(tap);

        var row = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 10
        };
        row.Add(text);
        row.Add(logout, 1);
        return new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            BackgroundColor = Theme.Palette.Get("NightCard"),
            Padding = new Thickness(14, 8, 8, 8),
            Content = row
        };
    }

    private async Task ConfirmLogoutAsync()
    {
        if (!await DisplayAlert("Logout", "Sign out of Cric360?", "Logout", "Cancel"))
            return;

        await AppBusy.RunAsync(async () =>
        {
            await _auth.LogoutAsync();
            await _navigator.ShowLoginAsync();
        }).ConfigureAwait(true);
    }

    private bool IsSelectedRoute(string route)
        => string.Equals(route, CurrentItem?.Route, StringComparison.OrdinalIgnoreCase);

    private static void OnFlyoutScrollHandlerChanged(object? sender, EventArgs e)
    {
#if WINDOWS
        if (sender is not ScrollView scroll)
            return;
        if (scroll.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.ScrollViewer win)
            return;

        win.VerticalScrollBarVisibility = Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Auto;
        win.VerticalScrollMode = Microsoft.UI.Xaml.Controls.ScrollMode.Enabled;
        win.HorizontalScrollMode = Microsoft.UI.Xaml.Controls.ScrollMode.Disabled;
        win.HorizontalScrollBarVisibility = Microsoft.UI.Xaml.Controls.ScrollBarVisibility.Hidden;
#endif
    }

    private void UpdateSidebarSelection()
    {
        foreach (var (route, border) in _sidebarButtons)
        {
            var selected = IsSelectedRoute(route);
            border.BackgroundColor = selected ? SidebarSelectedBg : Colors.Transparent;
            if (_sidebarLabels.TryGetValue(route, out var label))
                label.TextColor = selected ? Colors.White : SidebarText;
            if (_sidebarIcons.TryGetValue(route, out var icon))
                icon.Color = selected ? SidebarAccent : SidebarText;
        }
    }

    protected override bool OnBackButtonPressed()
    {
        if (FlyoutBehavior != FlyoutBehavior.Locked && FlyoutIsPresented)
        {
            FlyoutIsPresented = false;
            return true;
        }

        if (FilterDrawer.TryCloseCurrent())
            return true;

        var visible = CurrentPage;
        if (visible is not null && visible != this && visible.SendBackButtonPressed())
            return true;

        var nav = Current?.Navigation ?? Navigation;
        if (nav.ModalStack.Count > 0)
        {
            DispatchNav(() => nav.PopModalAsync());
            return true;
        }

        var sectionStack = CurrentItem?.CurrentItem?.Stack?.Count ?? 0;
        if (sectionStack > 1 || nav.NavigationStack.Count > 1 || CanPopShellLocation())
        {
            DispatchNav(async () =>
            {
                try
                {
                    await GoToAsync("..").ConfigureAwait(true);
                }
                catch
                {
                    if (nav.NavigationStack.Count > 1)
                        await nav.PopAsync().ConfigureAwait(true);
                }
            });
            return true;
        }

        // Root screen of a module — go Home instead of exiting the app.
        if (_auth.IsAuthenticated)
        {
            DispatchNav(async () =>
            {
                _workspace.Clear();
                await _navigator.ShowModeChooserAsync().ConfigureAwait(true);
            });
            return true;
        }

        return false;
    }

    private bool CanPopShellLocation()
    {
        try
        {
            var loc = CurrentState?.Location?.OriginalString ?? string.Empty;
            var parts = loc.Split('/', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 2;
        }
        catch
        {
            return false;
        }
    }

    private void DispatchNav(Func<Task> action)
    {
        Dispatcher.Dispatch(() => _ = SafeNavAsync(action));
    }

    private static async Task SafeNavAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch
        {
            /* ignore */
        }
    }

    protected override void OnNavigating(ShellNavigatingEventArgs args)
    {
        if (args.Source == ShellNavigationSource.ShellItemChanged)
            RemovePushedPages();
        base.OnNavigating(args);
    }

    private void RemovePushedPages()
    {
        try
        {
            var nav = Current?.Navigation;
            if (nav is null)
                return;
            foreach (var page in nav.NavigationStack.Skip(1).ToList())
                nav.RemovePage(page);
        }
        catch
        {
            /* ignore */
        }
    }

    private async Task GoToFlyoutRootAsync(string? route, string? title = null)
    {
        if (Interlocked.Exchange(ref _flyoutNavBusy, 1) == 1)
            return;

        try
        {
            var item = Items.OfType<FlyoutItem>().FirstOrDefault(f =>
                (!string.IsNullOrWhiteSpace(route) &&
                 string.Equals(f.Route, route, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(title) &&
                 string.Equals(f.Title, title, StringComparison.OrdinalIgnoreCase)));
            if (item is null || string.IsNullOrWhiteSpace(item.Route))
                return;

            // Close the flyout before Shell constructs the destination page. StatsPage
            // has a large visual tree and its first load can take several seconds;
            // keeping the pane open makes that work look like a frozen sidebar.
            if (PlatformFlyoutBehavior != FlyoutBehavior.Locked)
            {
                FlyoutIsPresented = false;
                await Task.Yield();
            }

            try
            {
                await GoToAsync($"//{item.Route}").ConfigureAwait(true);
            }
            catch
            {
                CurrentItem = item;
                var nav = Current?.Navigation;
                if (nav is not null && nav.NavigationStack.Count > 1)
                    await nav.PopToRootAsync().ConfigureAwait(true);
            }

            UpdateSidebarSelection();
            EnsureDesktopSidebar();
        }
        finally
        {
            Interlocked.Exchange(ref _flyoutNavBusy, 0);
        }
    }

#if WINDOWS
    private void ConfigureWindowsPane()
    {
        var nav = _winNav ?? FindNavigationView(Handler?.PlatformView);
        if (nav is null)
            return;

        _winNav = nav;
        nav.IsSettingsVisible = false;
        nav.IsPaneToggleButtonVisible = true;
        nav.OpenPaneLength = SidebarWidth;
        nav.PaneDisplayMode = Microsoft.UI.Xaml.Controls.NavigationViewPaneDisplayMode.LeftMinimal;
        FlyoutWidth = SidebarWidth;
        CentreWindowsTitle(nav);
    }

    /// <summary>The stock page title is 28px and sits against the top edge of the bar. Make it 20px and centre it.</summary>
    private static void CentreWindowsTitle(Microsoft.UI.Xaml.DependencyObject root)
    {
        var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is not Microsoft.Maui.Platform.MauiToolbar toolbar)
            {
                CentreWindowsTitle(child);
                continue;
            }

            toolbar.VerticalContentAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center;
            if (toolbar.FindName("title") is Microsoft.UI.Xaml.Controls.TextBlock title)
            {
                title.FontSize = 20;
                title.VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center;
                for (var parent = title.Parent as Microsoft.UI.Xaml.FrameworkElement;
                     parent is not null && parent != toolbar;
                     parent = parent.Parent as Microsoft.UI.Xaml.FrameworkElement)
                    parent.VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center;
            }
        }
    }

    private static Microsoft.UI.Xaml.Controls.NavigationView? FindNavigationView(object? platformView)
    {
        if (platformView is Microsoft.UI.Xaml.Controls.NavigationView nav)
            return nav;
        if (platformView is not Microsoft.UI.Xaml.DependencyObject root)
            return null;

        var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindNavigationView(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i));
            if (found is not null)
                return found;
        }

        return null;
    }
#endif

    private static FlyoutItem CreateFlyout(string title, string route, string contentRoute, Func<Page> factory)
    {
        var item = new FlyoutItem
        {
            Title = title,
            Route = route,
            FlyoutDisplayOptions = FlyoutDisplayOptions.AsSingleItem,
            Items =
            {
                new ShellContent
                {
                    Title = title,
                    Route = contentRoute,
                    ContentTemplate = new DataTemplate(() => factory())
                }
            }
        };
        // Keep the item in Shell.Items for navigation, but do not draw the default
        // flyout row (Android otherwise stacks those separator lines over our labels).
        Shell.SetFlyoutItemIsVisible(item, false);
        return item;
    }
}

file sealed class DiRouteFactory<TPage> : RouteFactory where TPage : Page
{
    private readonly IServiceProvider _services;

    public DiRouteFactory(IServiceProvider services) => _services = services;

    public override Element GetOrCreate() => _services.GetRequiredService<TPage>();

    public override Element GetOrCreate(IServiceProvider services)
        => services.GetRequiredService<TPage>();
}
