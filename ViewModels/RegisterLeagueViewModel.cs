using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JPL.Services;

namespace JPL.ViewModels;

/// <summary>
/// Public sign-up: a visitor registers a new league and becomes its League Admin,
/// then is signed straight in. Opened from the login page and from the league list.
/// </summary>
public partial class RegisterLeagueViewModel : ObservableObject
{
    private readonly IApiClient _api;
    private readonly IAuthService _auth;
    private readonly IAppNavigator _navigator;
    private readonly ISyncService _sync;
    private byte[]? _logo;
    private bool _submitted;

    [ObservableProperty] private string leagueName = string.Empty;
    [ObservableProperty] private string whatsApp = string.Empty;
    [ObservableProperty] private string username = string.Empty;
    [ObservableProperty] private string password = string.Empty;
    [ObservableProperty] private string confirmPassword = string.Empty;
    [ObservableProperty] private bool isPasswordHidden = true;

    [ObservableProperty] private string? leagueNameError;
    [ObservableProperty] private string? whatsAppError;
    [ObservableProperty] private string? usernameError;
    [ObservableProperty] private string? passwordError;
    [ObservableProperty] private string? confirmError;
    [ObservableProperty] private string? errorMessage;

    [ObservableProperty] private ImageSource logoPreview = "cric360_logo.png";
    [ObservableProperty] private bool hasLogo;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool isBusy;
    [ObservableProperty] private string busyMessage = string.Empty;

    public RegisterLeagueViewModel(IApiClient api, IAuthService auth, IAppNavigator navigator, ISyncService sync)
    {
        _api = api;
        _auth = auth;
        _navigator = navigator;
        _sync = sync;
    }

    public bool IsIdle => !IsBusy;
    public string PasswordToggleIcon => IsPasswordHidden ? "👁" : "🙈";
    public string WhatsAppHelp => $"Need help? WhatsApp {LeagueRegistrationContact.WhatsAppDisplay}";

    partial void OnIsPasswordHiddenChanged(bool value) => OnPropertyChanged(nameof(PasswordToggleIcon));
    // After the first try, each message clears as soon as that field is right.
    partial void OnLeagueNameChanged(string value) => Recheck();
    partial void OnWhatsAppChanged(string value) => Recheck();
    partial void OnUsernameChanged(string value) => Recheck();
    partial void OnPasswordChanged(string value) => Recheck();
    partial void OnConfirmPasswordChanged(string value) => Recheck();

    private void Recheck()
    {
        if (_submitted)
            Validate();
    }

    private bool Validate()
    {
        LeagueNameError = null;
        try
        {
            LeagueAdminService.ValidateName(LeagueName);
        }
        catch (ArgumentException ex)
        {
            LeagueNameError = ex.Message;
        }

        WhatsAppError = PakistanWhatsApp.TryNormalize(WhatsApp, out _) ? null : PakistanWhatsApp.RequiredError;

        var user = (Username ?? string.Empty).Trim();
        UsernameError =
            user.Length is < 3 or > 40 ? "Username must be 3 to 40 characters." :
            !user.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')
                ? "Use letters, numbers, dot, dash and underscore only (no spaces)." : null;

        PasswordError =
            string.IsNullOrWhiteSpace(Password) || Password.Length < 6 ? "Password must be at least 6 characters." :
            Password != Password.Trim() ? "Password cannot start or end with a space." :
            string.Equals(Password, user, StringComparison.OrdinalIgnoreCase)
                ? "Password cannot be the same as the username." : null;
        ConfirmError = PasswordError is null && ConfirmPassword != Password ? "The two passwords do not match." : null;

        return LeagueNameError is null && WhatsAppError is null && UsernameError is null
               && PasswordError is null && ConfirmError is null;
    }

    [RelayCommand]
    private void TogglePassword() => IsPasswordHidden = !IsPasswordHidden;

    [RelayCommand]
    private async Task PickLogoAsync()
    {
        try
        {
            var file = await MediaPicker.Default.PickPhotoAsync(new MediaPickerOptions { Title = "League logo" })
                .ConfigureAwait(true);
            if (file is null)
                return;

            await using var stream = await file.OpenReadAsync().ConfigureAwait(true);
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy).ConfigureAwait(true);
            var bytes = copy.ToArray();
            // Keep a normal PNG/JPG as it is (transparent logos stay transparent); shrink anything else.
            if (bytes.Length > LeagueAdminService.ImageMaxBytes || !IsPngOrJpeg(bytes))
            {
                copy.Position = 0;
                bytes = await PlayerPhotos.ToJpegAsync(copy).ConfigureAwait(true);
            }

            SetLogo(bytes);
            ErrorMessage = null;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void RemoveLogo() => SetLogo(null);

    private void SetLogo(byte[]? bytes)
    {
        _logo = bytes is { Length: > 0 } ? bytes : null;
        HasLogo = _logo is not null;
        LogoPreview = LeagueImages.ToImageSource(_logo);
    }

    private static bool IsPngOrJpeg(byte[] b)
        => b.Length > 4 && ((b[0] == 0x89 && b[1] == 0x50) || (b[0] == 0xFF && b[1] == 0xD8));

    [RelayCommand]
    private async Task HelpAsync()
    {
        try
        {
            await LeagueRegistrationContact.OpenWhatsAppAsync().ConfigureAwait(true);
        }
        catch
        {
            ErrorMessage = $"Could not open WhatsApp. Message Cric360 at {LeagueRegistrationContact.WhatsAppDisplay}.";
        }
    }

    /// <summary>Back to where the form was opened from.</summary>
    [RelayCommand]
    public Task CancelAsync()
        => IsBusy ? Task.CompletedTask
            : _auth.Current is null ? _navigator.ShowLoginAsync()
            : _navigator.ShowLeaguePickerAsync();

    [RelayCommand]
    private async Task RegisterAsync()
    {
        if (IsBusy)
            return;

        _submitted = true;
        ErrorMessage = null;
        if (!Validate())
        {
            ErrorMessage = "Please correct the fields marked in red.";
            return;
        }

        var user = Username.Trim();
        try
        {
            IsBusy = true;
            BusyMessage = "Creating your league… this can take a minute. Please keep the app open.";
            await MauiProgram.WhenReadyAsync().ConfigureAwait(true);

            var slow = false;
            try
            {
                await _api.RegisterLeagueAsync(new
                {
                    leagueName = LeagueAdminService.ValidateName(LeagueName),
                    imageBase64 = _logo is null ? null : Convert.ToBase64String(_logo),
                    whatsAppNumber = WhatsApp.Trim(),
                    username = user,
                    password = Password
                }).ConfigureAwait(true);
            }
            catch (TimeoutException)
            {
                // The server finishes a league it has started, so signing in may already work.
                slow = true;
            }

            await SignInAsync(user, slow).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ErrorMessage = NetworkUi.IsNetworkFailure(ex) ? NetworkUi.OfflineMessage : NetworkUi.UserMessage(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SignInAsync(string user, bool slow)
    {
        BusyMessage = "Your league is ready. Signing you in…";
        try
        {
            // Opened by a guest or a user of another league: that session ends here.
            if (_auth.Current is not null)
                await _auth.LogoutAsync().ConfigureAwait(true);
            if (!await _auth.LoginAsync(user, Password).ConfigureAwait(true))
                throw new AuthFailedException(AuthMessages.Generic);
            await _sync.SyncAllAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            CrashGuard.Log(ex, "RegisterLeague.SignIn");
            if (_auth.Current is not null)
                await _auth.LogoutAsync().ConfigureAwait(true);
            Preferences.Default.Set(AuthService.SessionLastUsernameKey, user);
            await _navigator.ShowLoginAsync().ConfigureAwait(true);
            var page = Application.Current?.Windows.Count > 0 ? Application.Current.Windows[0].Page : null;
            if (page is not null)
                await page.DisplayAlert(
                    slow ? "Still working" : "League registered",
                    slow
                        ? $"The server is taking longer than usual. Wait a minute, then sign in as \"{user}\". If that fails, register again."
                        : $"Your league is ready. Sign in as \"{user}\" with the password you just chose.",
                    "OK").ConfigureAwait(true);
            return;
        }

        _submitted = false;
        Password = ConfirmPassword = string.Empty;
        await _navigator.ContinueAfterAuthAsync(freshLogin: true).ConfigureAwait(true);
    }
}
