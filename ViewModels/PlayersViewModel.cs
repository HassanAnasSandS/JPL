using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;
using JPL.Domain;
using JPL.Services;

namespace JPL.ViewModels;

public sealed class PlayerRow
{
    public required Player Player { get; init; }
    public ImageSource? Photo { get; init; }
    public string Initials { get; init; } = "?";
    public bool HasPhoto => Photo is not null;
    public bool ShowInitials => !HasPhoto;
    public Guid Id => Player.Id;
    public string FullName => Player.FullName;
    public bool IsActive => Player.IsActive;
    public string StatusText => Player.StatusText;
    public Color StatusColor => StatusColors.For(IsActive);
    public string ToggleActiveLabel => Player.ToggleActiveLabel;
    public Color StatusBackground => Theme.Palette.Get(IsActive ? "SuccessSoft" : "SurfaceMuted");
    public Color StatusTextColor => Theme.Palette.Get(IsActive ? "Success" : "TextSecondary");
    public string? RoleText => string.IsNullOrWhiteSpace(Player.PlayingRole) ? null : Player.PlayingRole.Trim();
    public bool HasRole => RoleText is not null;

    /// <summary>"Shaani · Right-hand · Off-spin" — only the parts the player has filled in.</summary>
    public string Details => string.Join("  ·  ", new[] { Player.NickName, Player.BattingStyle, Player.BowlingStyle }
        .Where(part => !string.IsNullOrWhiteSpace(part))
        .Select(part => part!.Trim()));
    public bool HasDetails => Details.Length > 0;
}

public partial class PlayersViewModel : ObservableObject
{
    private readonly IPlayerService _players;
    private readonly IPlayerImageService _images;
    private readonly IAuthService _auth;
    private readonly ILeagueContext _league;
    private readonly IOptions<ApiOptions> _api;
    private int _loadBusy;
    private int _filterGen;
    private int _reloadGen;

    public ObservableCollection<PlayerRow> Items { get; } = new();

    /// <summary>0 = All, 1 = Active, 2 = Deactive</summary>
    [ObservableProperty] private int statusFilter;
    /// <summary>all, batter, bowler, allrounder, keeper</summary>
    [ObservableProperty] private string roleFilter = "all";
    /// <summary>all, right, left</summary>
    [ObservableProperty] private string handFilter = "all";
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private string? errorMessage;
    [ObservableProperty] private bool canWrite;
    [ObservableProperty] private string nameFilter = string.Empty;
    [ObservableProperty] private int totalCount;
    [ObservableProperty] private int activeCount;
    [ObservableProperty] private int inactiveCount;
    [ObservableProperty] private bool isLoadingMore;
    [ObservableProperty] private bool hasMore = true;

    public string CountLabel => TotalCount switch
    {
        <= 0 => "No players",
        1 => "1 player",
        _ => $"{TotalCount} players"
    };

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(NameFilter) || StatusFilter != 0 || RoleFilter != "all" || HandFilter != "all";

    /// <summary>Status as a chip key, for the Filters sheet.</summary>
    public string StatusKey
    {
        get => StatusFilter switch { 1 => "active", 2 => "deactive", _ => "all" };
        set => SelectStatus(value);
    }

    public bool IsAllFilter => StatusFilter == 0;
    public bool IsActiveFilter => StatusFilter == 1;
    public bool IsInactiveFilter => StatusFilter == 2;

    public string AllFilterLabel => $"All ({ActiveCount + InactiveCount})";
    public string ActiveFilterLabel => $"Active ({ActiveCount})";
    public string InactiveFilterLabel => $"Deactive ({InactiveCount})";

    public PlayersViewModel(
        IPlayerService players,
        IPlayerImageService images,
        IAuthService auth,
        ILeagueContext league,
        IOptions<ApiOptions> api)
    {
        _players = players;
        _images = images;
        _auth = auth;
        _league = league;
        _api = api;
        CanWrite = _auth.CanWrite;
    }

    partial void OnNameFilterChanged(string value)
    {
        OnPropertyChanged(nameof(HasActiveFilters));
        _ = ReloadDebouncedAsync();
    }

    partial void OnStatusFilterChanged(int value)
    {
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(StatusKey));
        OnPropertyChanged(nameof(IsAllFilter));
        OnPropertyChanged(nameof(IsActiveFilter));
        OnPropertyChanged(nameof(IsInactiveFilter));
        _ = ReloadAsync();
    }

    partial void OnRoleFilterChanged(string value)
    {
        OnPropertyChanged(nameof(HasActiveFilters));
        _ = ReloadAsync();
    }

    partial void OnHandFilterChanged(string value)
    {
        OnPropertyChanged(nameof(HasActiveFilters));
        _ = ReloadAsync();
    }

    partial void OnTotalCountChanged(int value) => OnPropertyChanged(nameof(CountLabel));

    partial void OnActiveCountChanged(int value)
    {
        OnPropertyChanged(nameof(ActiveFilterLabel));
        OnPropertyChanged(nameof(AllFilterLabel));
    }

    partial void OnInactiveCountChanged(int value)
    {
        OnPropertyChanged(nameof(InactiveFilterLabel));
        OnPropertyChanged(nameof(AllFilterLabel));
    }

    [RelayCommand]
    public Task LoadAsync() => ReloadAsync();

    [RelayCommand]
    private async Task ReloadAsync()
    {
        _reloadGen++;
        HasMore = true;
        Items.Clear();
        await LoadMoreAsync().ConfigureAwait(true);
    }

    private async Task ReloadDebouncedAsync()
    {
        var gen = Interlocked.Increment(ref _filterGen);
        await Task.Delay(350).ConfigureAwait(true);
        if (gen != _filterGen)
            return;
        await ReloadAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (!HasMore || Interlocked.Exchange(ref _loadBusy, 1) == 1)
            return;

        try
        {
            CanWrite = _auth.CanWrite;
            await MauiProgram.WhenReadyAsync().ConfigureAwait(true);

            // A filter changed while a page was loading: drop that page and load again with the new filter.
            int gen;
            do
            {
                gen = _reloadGen;
                await LoadPageAsync(gen).ConfigureAwait(true);
            }
            while (gen != _reloadGen);
        }
        catch (Exception ex)
        {
            ErrorMessage = NetworkUi.IsNetworkFailure(ex) ? NetworkUi.OfflineMessage : ex.Message;
            if (Items.Count == 0)
            {
                TotalCount = 0;
                ActiveCount = 0;
                InactiveCount = 0;
            }
        }
        finally
        {
            IsBusy = false;
            IsLoadingMore = false;
            Interlocked.Exchange(ref _loadBusy, 0);
        }
    }

    private async Task LoadPageAsync(int gen)
    {
        IsBusy = Items.Count == 0;
        IsLoadingMore = !IsBusy;
        ErrorMessage = null;

        var filter = new PlayerListFilter(
            NameFilter,
            StatusFilter,
            RoleFilter == "all" ? null : RoleFilter,
            HandFilter == "all" ? null : HandFilter);
        var page = await _players.GetPageAsync(Items.Count, filter).ConfigureAwait(true);
        if (gen != _reloadGen)
            return;

        IReadOnlyDictionary<Guid, ImageSource> photos = new Dictionary<Guid, ImageSource>();
        try
        {
            photos = await _images.GetPhotosAsync(page.Items.Select(p => p.Id)).ConfigureAwait(true);
        }
        catch
        {
            /* list still works if photos fail */
        }

        var avatars = new Dictionary<Guid, ImageSource?>();
        foreach (var p in page.Items.Where(p => !photos.ContainsKey(p.Id)))
            avatars[p.Id] = await PlayerAvatars.DefaultAsync(p.PlayingRole, p.BowlingStyle, p.Id).ConfigureAwait(true);

        if (gen != _reloadGen)
            return;

        TotalCount = page.TotalCount;
        ActiveCount = page.ActiveCount ?? ActiveCount;
        InactiveCount = page.InactiveCount ?? InactiveCount;
        ListPaging.Append(Items, page.Items.Select(p => new PlayerRow
        {
            Player = p,
            Photo = photos.GetValueOrDefault(p.Id) ?? avatars.GetValueOrDefault(p.Id),
            Initials = PlayerPhotos.Initials(p.FullName)
        }), r => r.Id);
        HasMore = page.HasMore;
    }

    [RelayCommand]
    private void SelectStatus(string? status)
    {
        StatusFilter = status switch
        {
            "active" => 1,
            "inactive" or "deactive" => 2,
            _ => 0
        };
    }

    [RelayCommand]
    private void ClearFilters()
    {
        NameFilter = string.Empty;
        StatusFilter = 0;
        RoleFilter = "all";
        HandFilter = "all";
    }

    [RelayCommand]
    private async Task AddAsync()
    {
        if (!CanWrite)
            return;
        await Shell.Current.GoToAsync(nameof(Pages.PlayerEditPage)).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ViewAsync(Player? player)
    {
        if (player is null)
            return;

        await Shell.Current.GoToAsync($"{nameof(Pages.PlayerEditPage)}?id={player.Id}&mode=view").ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task EditAsync(Player? player)
    {
        if (!CanWrite || player is null)
            return;

        await Shell.Current.GoToAsync($"{nameof(Pages.PlayerEditPage)}?id={player.Id}").ConfigureAwait(true);
    }

    /// <summary>Phone: one "more" button per row instead of a row of buttons.</summary>
    [RelayCommand]
    private async Task ShowActionsAsync(Player? player)
    {
        if (!CanWrite || player is null)
            return;

        var pick = await Shell.Current.DisplayActionSheet(
            player.FullName, "Cancel", "Delete", "Edit", player.ToggleActiveLabel).ConfigureAwait(true);
        if (pick == "Edit")
            await EditAsync(player).ConfigureAwait(true);
        else if (pick == "Delete")
            await DeleteAsync(player).ConfigureAwait(true);
        else if (pick == player.ToggleActiveLabel)
            await ToggleActiveAsync(player).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ToggleActiveAsync(Player? player)
    {
        if (!CanWrite || player is null)
            return;

        var next = !player.IsActive;
        var verb = next ? "Activate" : "Deactivate";
        var ok = await Shell.Current.DisplayAlert(
            $"{verb} player",
            $"{verb} {player.FullName}? Inactive players will not appear when creating or updating teams.",
            verb,
            "Cancel").ConfigureAwait(true);
        if (!ok)
            return;

        try
        {
            await _players.SetActiveAsync(player.Id, next).ConfigureAwait(true);
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    [RelayCommand]
    private async Task DeleteAsync(Player? player)
    {
        if (!CanWrite || player is null)
            return;

        var ok = await Shell.Current.DisplayAlert(
            "Delete player",
            $"Remove {player.FullName}?",
            "Delete",
            "Cancel").ConfigureAwait(true);

        if (!ok)
            return;

        try
        {
            await _players.SoftDeleteAsync(player.Id).ConfigureAwait(true);
            _images.Invalidate(player.Id);
            await LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ErrorMessage = NetworkUi.UserMessage(ex);
            if (NetworkUi.IsNetworkFailure(ex))
                await NetworkUi.ShowOfflinePopupAsync(ex).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private async Task OpenPublicDirectoryAsync()
    {
        var url = TryPublicDirectoryUrl();
        if (url is null)
        {
            ErrorMessage = "Select a league first to open public player profiles.";
            return;
        }

        try
        {
            await Browser.Default.OpenAsync(url, BrowserLaunchMode.SystemPreferred).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ErrorMessage = NetworkUi.UserMessage(ex);
        }
    }

    private string? TryPublicDirectoryUrl()
    {
        if (_league.CurrentLeagueId is not Guid leagueId || leagueId == Guid.Empty)
            return null;
        var root = (_api.Value.BaseUrl ?? string.Empty).TrimEnd('/');
        return string.IsNullOrWhiteSpace(root) ? null : $"{root}/p/{leagueId:D}";
    }
}
