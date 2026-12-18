using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using JPL.Data;
using JPL.Domain;

namespace JPL.Services;

public sealed class AuthFailedException : Exception
{
    public AuthFailedException(string message) : base(message) { }
}

public static class AuthMessages
{
    public const string MissingCredentials = "Enter your username and password.";
    public const string UserNotFound = "This user does not exist.";
    public const string WrongPassword = "Password is not correct.";
    public const string Generic = "Could not sign in. Please try again.";

    public static bool IsAccountGone(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return false;
        return body.Contains("deleted", StringComparison.OrdinalIgnoreCase)
               || body.Contains("deactivated", StringComparison.OrdinalIgnoreCase)
               || body.Contains("no longer active", StringComparison.OrdinalIgnoreCase);
    }

    public static string ForLogin(Exception ex)
    {
        if (ex is AuthFailedException)
            return ex.Message;
        if (NetworkUi.IsNetworkFailure(ex))
            return NetworkUi.OfflineMessage;
        if (LooksTechnical(ex))
            return Generic;
        var text = NetworkUi.UserMessage(ex);
        return LooksTechnical(text) ? Generic : text;
    }

    public static bool TryFromApiBody(string? body, out AuthFailedException error)
    {
        error = new AuthFailedException(Generic);
        if (string.IsNullOrWhiteSpace(body))
            return false;

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var root = doc.RootElement;
            var code = ReadJsonString(root, "code");
            var message = ReadJsonString(root, "message");
            if (string.Equals(code, "user_not_found", StringComparison.OrdinalIgnoreCase)
                || string.Equals(message, UserNotFound, StringComparison.OrdinalIgnoreCase))
            {
                error = new AuthFailedException(UserNotFound);
                return true;
            }

            if (string.Equals(code, "wrong_password", StringComparison.OrdinalIgnoreCase)
                || string.Equals(message, WrongPassword, StringComparison.OrdinalIgnoreCase))
            {
                error = new AuthFailedException(WrongPassword);
                return true;
            }

            if (string.Equals(code, "missing_credentials", StringComparison.OrdinalIgnoreCase)
                || string.Equals(message, MissingCredentials, StringComparison.OrdinalIgnoreCase))
            {
                error = new AuthFailedException(MissingCredentials);
                return true;
            }

            if (!string.IsNullOrWhiteSpace(message) && !LooksTechnical(message))
            {
                error = new AuthFailedException(message);
                return true;
            }
        }
        catch
        {
            /* empty / non-JSON 401 from older API */
        }

        return false;
    }

    private static string? ReadJsonString(System.Text.Json.JsonElement root, string name)
    {
        foreach (var prop in root.EnumerateObject())
        {
            if (!string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                continue;
            return prop.Value.ValueKind == System.Text.Json.JsonValueKind.String
                ? prop.Value.GetString()
                : prop.Value.ToString();
        }

        return null;
    }

    private static bool LooksTechnical(Exception ex)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            if (LooksTechnical(e.Message))
                return true;
        }

        return false;
    }

    private static bool LooksTechnical(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return true;
        return text.Contains("SQLite", StringComparison.OrdinalIgnoreCase)
               || text.Contains("SqlException", StringComparison.OrdinalIgnoreCase)
               || text.Contains("no such column", StringComparison.OrdinalIgnoreCase)
               || text.Contains("Microsoft.Data", StringComparison.OrdinalIgnoreCase)
               || text.Contains("at Microsoft.", StringComparison.Ordinal);
    }
}

public sealed record AuthSession(Guid UserId, string Username, AppRole Role, Guid? LeagueId, string? WhatsAppNumber = null)
{
    /// <summary>League sports writes — League Admin only. SuperAdmin is users/platform, not league ops.</summary>
    public bool CanWrite => Role == AppRole.Admin;
    public bool IsGuest => Role == AppRole.Guest;
    public bool IsSuperAdmin => Role == AppRole.SuperAdmin;
    public bool NeedsLeaguePicker =>
        !IsGuest && !IsSuperAdmin && LeagueId is null;
    public bool NeedsModeChooser => true;
    public bool CanManagePlatform => Role == AppRole.SuperAdmin && PlatformAdmin.Is(Username);
    /// <summary>
    /// Platform SuperAdmin (HassanAnas) manages league *records* (create / edit / activate / delete)
    /// in addition to users. Never league sports data — see CanWrite.
    /// </summary>
    public bool CanManageLeagues => CanManagePlatform;
    public bool CanManageUsers => CanManagePlatform;
    public bool CanSwitchLeague => !IsSuperAdmin;

    public string RoleLabel => AppRoleLabels.Of(Role);

    public bool HasHomeLeague => LeagueId is Guid id && id != Guid.Empty;

    public bool IsHomeLeague(Guid? selectedLeagueId) =>
        LeagueId is Guid home && home != Guid.Empty && selectedLeagueId == home;

    public bool CanWriteLeague(Guid? selectedLeagueId)
        => Role == AppRole.Admin && IsHomeLeague(selectedLeagueId);

    public bool CanViewCatalogFor(Guid? selectedLeagueId)
    {
        if (IsGuest || IsSuperAdmin)
            return false;
        return Role is AppRole.Admin or AppRole.User && IsHomeLeague(selectedLeagueId);
    }

    public bool CanViewLeagueCatalog => !IsGuest && !IsSuperAdmin;

    public string SignedInName => Username;
    public string SignedInLabel => $"{Username}  ·  {RoleLabel}";
}

public interface IAuthService
{
    AuthSession? Current { get; }
    bool IsAuthenticated { get; }
    bool CanWrite { get; }

    /// <summary>Preferences-only restore — no network / no SQLite. Safe on UI thread at startup.</summary>
    void RestoreLocalSession();

    /// <summary>Re-write session to disk so a recents-swipe kill still remembers the login.</summary>
    void FlushPersistedSession();

    Task InitializeAsync(CancellationToken ct = default);

    /// <summary>Optional GetMe check after UI is up. Deletes/deactivates force logout.</summary>
    Task ValidateRemoteSessionAsync(CancellationToken ct = default);

    Task<bool> LoginAsync(string username, string password, CancellationToken ct = default);
    Task LogoutAsync();
    void EnsureCanWrite();
    void EnsureCanManageUsers();
}

public sealed class AuthService : IAuthService
{
    private const string SessionUserIdKey = "jpl.session.userId";
    private const string SessionUsernameKey = "jpl.session.username";
    private const string SessionRoleKey = "jpl.session.role";
    private const string SessionTokenKey = "jpl.session.token";
    private const string SessionLeagueIdKey = "jpl.session.leagueId";
    private const string SessionWhatsAppKey = "jpl.session.whatsApp";
    public const string SessionLastUsernameKey = "jpl.session.lastUsername";

    private readonly IMasterJplDbContextFactory _dbFactory;
    private readonly IDbContextFactory<JplDbContext> _accountDbFactory;
    private readonly IAccountDatabaseScope _databaseScope;
    private readonly IMatchSquadCache _matchSquadCache;
    private readonly IApiClient _api;
    private readonly IUsersModuleGate _usersGate;
    private readonly IAuctionsModuleGate _auctionsGate;
    private readonly AuthTokenStore _tokens;
    private readonly MasterDataCache _masterCache;
    private readonly ILeagueContext _league;
    private readonly ISessionLifetime _lifetime;
    private readonly PasswordHasher<AppUser> _hasher = new();
    private AuthSession? _current;

    public AuthService(
        IMasterJplDbContextFactory dbFactory,
        IDbContextFactory<JplDbContext> accountDbFactory,
        IAccountDatabaseScope databaseScope,
        IMatchSquadCache matchSquadCache,
        IApiClient api,
        IUsersModuleGate usersGate,
        IAuctionsModuleGate auctionsGate,
        AuthTokenStore tokens,
        MasterDataCache masterCache,
        ILeagueContext league,
        ISessionLifetime lifetime)
    {
        _dbFactory = dbFactory;
        _accountDbFactory = accountDbFactory;
        _databaseScope = databaseScope;
        _matchSquadCache = matchSquadCache;
        _api = api;
        _usersGate = usersGate;
        _auctionsGate = auctionsGate;
        _tokens = tokens;
        _masterCache = masterCache;
        _league = league;
        _lifetime = lifetime;
    }

    public AuthSession? Current => _current;
    public bool IsAuthenticated => _current is not null;
    /// <summary>League Admin on their own league, unless the league subscription has expired (read-only).</summary>
    public bool CanWrite => _current?.CanWriteLeague(_league.CurrentLeagueId) == true
                            && !LeagueSubscriptionState.IsReadOnly(_league.CurrentLeagueId);

    public void RestoreLocalSession()
    {
        try
        {
            // Disk first: Android Preferences.Apply() can miss a recents-swipe kill.
            if (TryRestoreFromDisk())
                return;

            var idText = Preferences.Default.Get(SessionUserIdKey, string.Empty);
            var username = Preferences.Default.Get(SessionUsernameKey, string.Empty);
            var roleText = Preferences.Default.Get(SessionRoleKey, string.Empty);
            var token = Preferences.Default.Get(SessionTokenKey, string.Empty);
            var leagueText = Preferences.Default.Get(SessionLeagueIdKey, string.Empty);
            var whatsApp = Preferences.Default.Get(SessionWhatsAppKey, string.Empty);

            if (!Guid.TryParse(idText, out var userId) ||
                string.IsNullOrWhiteSpace(username) ||
                !Enum.TryParse<AppRole>(roleText, out var role))
            {
                _current = null;
                _tokens.Clear();
                return;
            }

            Guid? leagueId = Guid.TryParse(leagueText, out var lid) && lid != Guid.Empty ? lid : null;
            role = NormalizeBuiltInRole(username, role);
            if (role == AppRole.Guest)
                leagueId = null;

            if (!string.IsNullOrWhiteSpace(token))
                _tokens.Set(token, userId);
            else
                _tokens.Clear();

            _current = new AuthSession(
                userId,
                username,
                role,
                leagueId,
                string.IsNullOrWhiteSpace(whatsApp) ? null : whatsApp);
            if (leagueId is Guid bound)
                _league.Set(bound);
            else
                _league.Restore();
            ApplyModuleGates();
            PersistSession(_current, string.IsNullOrWhiteSpace(token) ? null : token);
        }
        catch
        {
            if (TryRestoreFromDisk())
                return;
            _current = null;
            _tokens.Clear();
        }
    }

    /// <summary>Re-write session to disk. Call on pause so a recents-swipe kill still remembers the login.</summary>
    public void FlushPersistedSession()
    {
        if (_current is null)
            return;
        var token = _tokens.Token ?? Preferences.Default.Get(SessionTokenKey, string.Empty);
        PersistSession(_current, string.IsNullOrWhiteSpace(token) ? null : token);
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        try
        {
            await SeedDefaultUsersAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            /* local seed must not block login */
        }

        if (_current is null)
            RestoreLocalSession();

        if (_current is not null)
        {
            try
            {
                await using var accountDb = await _accountDbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
                await DbBootstrap.InitializeAsync(accountDb, ct).ConfigureAwait(false);
            }
            catch
            {
                /* a local-cache bootstrap issue must not block an authenticated session */
            }
        }

        await HydrateWhatsAppFromLocalAsync(ct).ConfigureAwait(false);
    }

    public async Task ValidateRemoteSessionAsync(CancellationToken ct = default)
    {
        if (_current is null)
            return;

        // League Admin should not make a standalone /me request on app resume.
        // The token is validated by the next explicit/automatic Sync request instead.
        if (LeagueSyncPolicy.UsesLocalStorage(_current))
            return;

        var token = Preferences.Default.Get(SessionTokenKey, string.Empty);
        if (string.IsNullOrWhiteSpace(token))
            return;

        _tokens.Set(token, _current.UserId);
        _tokens.SuppressForcedLogout = true;
        try
        {
            var me = await _api.GetMeAsync(ct).ConfigureAwait(false);
            if (me is null)
            {
                // Generic 401 / timeout already mapped: keep the saved login.
                return;
            }

            if (!Enum.TryParse<AppRole>(me.Role, true, out var role))
                role = _current.Role;
            role = NormalizeBuiltInRole(me.Username, role);

            var whatsApp = !string.IsNullOrWhiteSpace(me.WhatsAppNumber)
                ? me.WhatsAppNumber
                : _current.WhatsAppNumber;
            _current = new AuthSession(me.UserId, me.Username, role, role == AppRole.Guest ? null : me.LeagueId, whatsApp);
            PersistSession(_current, token);
            if (!_league.HasSelection && me.LeagueId is Guid bound && bound != Guid.Empty)
                _league.Set(bound);
        }
        catch (SessionExpiredException)
        {
            await LogoutAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Timeout / cancel — keep local session; next API call will re-check.
        }
        catch
        {
            // Offline / transient — keep local session.
        }
        finally
        {
            _tokens.SuppressForcedLogout = false;
        }
    }

    public async Task<bool> LoginAsync(string username, string password, CancellationToken ct = default)
    {
        username = username?.Trim() ?? string.Empty;
        if (username.Length == 0 || string.IsNullOrEmpty(password))
            throw new AuthFailedException(AuthMessages.MissingCredentials);

        // A new sign-in (same or different League Admin) must never inherit a sync that is
        // still running for the previous account: cancel it and let it unwind first.
        await _lifetime.EndSessionAsync().ConfigureAwait(false);

        var apiServerError = false;
        try
        {
            var remote = await _api.LoginAsync(username, password, ct).ConfigureAwait(false);
            if (remote is not null)
            {
                if (!Enum.TryParse<AppRole>(remote.Role, ignoreCase: true, out var role))
                    role = AppRole.User;
                role = NormalizeBuiltInRole(remote.Username, role);

                _current = new AuthSession(remote.UserId, remote.Username, role, remote.LeagueId, remote.WhatsAppNumber);
                if (remote.LeagueId is Guid subscriptionLeague && remote.Subscription is { } sub)
                    LeagueSubscriptionState.Update(subscriptionLeague,
                        new LeagueSubscriptionInfo(sub.ExpiresOn, sub.GraceEndsOn, sub.TrialEndsOn));
                PersistSession(_current, remote.Token);
                ApplyLeagueAfterLogin(_current, remote.LeagueName);
                ApplyModuleGates();
                await InitializeAccountDatabaseAsync(ct).ConfigureAwait(false);
                await CacheAdminHomeLeagueAsync(_current, remote.LeagueName, ct).ConfigureAwait(false);
                await CacheLocalLoginAsync(
                        remote.UserId, remote.Username, role, password, remote.LeagueId, remote.WhatsAppNumber, ct)
                    .ConfigureAwait(false);
                return true;
            }
        }
        catch (AuthFailedException)
        {
            throw;
        }
        catch (OfflineException)
        {
            // Use local cache; keep user-not-found / wrong-password wording.
        }
        catch
        {
            apiServerError = true;
        }

        try
        {
            return await LoginLocalAsync(username, password, ct).ConfigureAwait(false);
        }
        catch (AuthFailedException ex) when (apiServerError && ex.Message == AuthMessages.UserNotFound)
        {
            throw new AuthFailedException(AuthMessages.Generic);
        }
    }

    public async Task LogoutAsync()
    {
        // Stop background sync for this admin BEFORE token/league are cleared; otherwise the
        // in-flight run keeps going with an empty (or the next admin's) league filter and token.
        await _lifetime.EndSessionAsync().ConfigureAwait(true);

        // End the session on the server too (fire-and-forget; never blocks or fails logout).
        var endingToken = _tokens.Token;
        if (!string.IsNullOrWhiteSpace(endingToken))
        {
            _ = Task.Run(async () =>
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                await _api.LogoutAsync(endingToken, cts.Token).ConfigureAwait(false);
            });
        }

        _current = null;
        DataFreshness.Bump();
        _matchSquadCache.ClearAll();
        LiveMasterNames.ClearCache();
        _databaseScope.Clear();
        _tokens.Clear();
        _league.Clear();
        _masterCache.Invalidate();
        _usersGate.Lock();
        _auctionsGate.Lock();
        Preferences.Default.Remove(SessionUserIdKey);
        Preferences.Default.Remove(SessionUsernameKey);
        Preferences.Default.Remove(SessionRoleKey);
        Preferences.Default.Remove(SessionTokenKey);
        Preferences.Default.Remove(SessionLeagueIdKey);
        Preferences.Default.Remove(SessionWhatsAppKey);
        SessionDisk.Clear();
    }

    public void EnsureCanWrite()
    {
        if (CanWrite)
            return;
        if (_current?.CanWriteLeague(_league.CurrentLeagueId) == true
            && LeagueSubscriptionState.Evaluate(_league.CurrentLeagueId) is { IsReadOnly: true } expired)
            throw new UnauthorizedAccessException(expired.Message);
        throw new UnauthorizedAccessException("Read-only user cannot create, edit, or delete.");
    }

    public void EnsureCanManageUsers()
    {
        if (_current?.CanManageUsers != true)
            throw new UnauthorizedAccessException("Only HassanAnas can manage users.");
    }

    private async Task<bool> LoginLocalAsync(string username, string password, CancellationToken ct)
    {
        AppUser? user;
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
            user = await db.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Username == username, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new AuthFailedException(AuthMessages.ForLogin(ex));
        }

        if (user is null || !user.IsActive)
            throw new AuthFailedException(AuthMessages.UserNotFound);

        var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (result == PasswordVerificationResult.Failed)
            throw new AuthFailedException(AuthMessages.WrongPassword);

        var role = NormalizeBuiltInRole(user.Username, user.Role);
        _current = new AuthSession(
            user.Id, user.Username, role, role == AppRole.Guest ? null : user.LeagueId, user.WhatsAppNumber);
        PersistSession(_current, token: null);
        ApplyLeagueAfterLogin(_current);
        ApplyModuleGates();
        await InitializeAccountDatabaseAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Keep a local password cache so login still works briefly offline.</summary>
    private async Task CacheLocalLoginAsync(
        Guid userId,
        string username,
        AppRole role,
        string password,
        Guid? leagueId,
        string? whatsApp,
        CancellationToken ct)
    {
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
            var local = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct).ConfigureAwait(false);
            if (local is null)
            {
                var byName = await db.Users.FirstOrDefaultAsync(u => u.Username == username, ct)
                    .ConfigureAwait(false);
                if (byName is not null && byName.Id != userId)
                    db.Users.Remove(byName);

                local = new AppUser
                {
                    Id = userId,
                    Username = username,
                    Role = role,
                    LeagueId = leagueId,
                    WhatsAppNumber = whatsApp,
                    IsActive = true,
                    CreatedAtUtc = DateTime.Now
                };
                local.PasswordHash = _hasher.HashPassword(local, password);
                db.Users.Add(local);
            }
            else
            {
                local.Username = username;
                local.Role = role;
                local.LeagueId = leagueId;
                local.IsActive = true;
                local.PasswordHash = _hasher.HashPassword(local, password);
                if (!string.IsNullOrWhiteSpace(whatsApp))
                    local.WhatsAppNumber = whatsApp;
            }

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            /* login succeeded via API even if cache fails */
        }
    }

    private async Task HydrateWhatsAppFromLocalAsync(CancellationToken ct)
    {
        if (_current is null || !string.IsNullOrWhiteSpace(_current.WhatsAppNumber))
            return;

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
            var local = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == _current.UserId, ct)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(local?.WhatsAppNumber))
                return;

            var token = Preferences.Default.Get(SessionTokenKey, string.Empty);
            _current = _current with { WhatsAppNumber = local.WhatsAppNumber };
            PersistSession(_current, string.IsNullOrWhiteSpace(token) ? null : token);
        }
        catch
        {
            /* local cache is optional */
        }
    }

    private static AppRole NormalizeBuiltInRole(string username, AppRole role)
        => AppRoleLabels.IsGuestUsername(username) ? AppRole.Guest : role;

    private void PersistSession(AuthSession session, string? token)
    {
        if (_databaseScope.UserId is Guid priorUserId && priorUserId != session.UserId)
        {
            _masterCache.Invalidate();
            _matchSquadCache.ClearAll();
            LiveMasterNames.ClearCache();
        }
        _databaseScope.Set(session.UserId, session.Role);
        Preferences.Default.Set(SessionUserIdKey, session.UserId.ToString());
        Preferences.Default.Set(SessionUsernameKey, session.Username);
        Preferences.Default.Set(SessionRoleKey, session.Role.ToString());
        if (session.LeagueId is Guid leagueId)
            Preferences.Default.Set(SessionLeagueIdKey, leagueId.ToString("D"));
        else
            Preferences.Default.Remove(SessionLeagueIdKey);

        if (!string.IsNullOrWhiteSpace(session.WhatsAppNumber))
            Preferences.Default.Set(SessionWhatsAppKey, session.WhatsAppNumber);
        else
            Preferences.Default.Remove(SessionWhatsAppKey);

        Preferences.Default.Set(SessionLastUsernameKey, session.Username);

        var savedToken = token;
        if (!string.IsNullOrWhiteSpace(token))
        {
            Preferences.Default.Set(SessionTokenKey, token);
            _tokens.Set(token, session.UserId);
        }
        else
        {
            // Offline / local login must not erase a previously saved API token.
            var existing = Preferences.Default.Get(SessionTokenKey, string.Empty);
            if (!string.IsNullOrWhiteSpace(existing))
            {
                savedToken = existing;
                _tokens.Set(existing, session.UserId);
            }
        }

        SessionDisk.Save(new SessionDisk.Payload(
            session.UserId.ToString("D"),
            session.Username,
            session.Role.ToString(),
            string.IsNullOrWhiteSpace(savedToken) ? null : savedToken,
            session.LeagueId is Guid lid ? lid.ToString("D") : null,
            session.WhatsAppNumber,
            ReadPersistedWorkspace()));
    }

    private async Task InitializeAccountDatabaseAsync(CancellationToken ct)
    {
        try
        {
            await using var db = await _accountDbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
            await DbBootstrap.InitializeAsync(db, ct).ConfigureAwait(false);
        }
        catch
        {
            /* account cache initialization must not reject a valid live API login */
        }
    }

    private static int? ReadPersistedWorkspace()
    {
        try
        {
            if (!Preferences.Default.ContainsKey(AppWorkspaceStore.Key))
                return null;
            var raw = Preferences.Default.Get(AppWorkspaceStore.Key, -1);
            var parsed = AppWorkspaceStore.FromStored(raw);
            return (int)parsed == raw ? raw : null;
        }
        catch
        {
            return null;
        }
    }

    private bool TryRestoreFromDisk()
    {
        var disk = SessionDisk.Load();
        if (disk is null ||
            !Guid.TryParse(disk.UserId, out var userId) ||
            string.IsNullOrWhiteSpace(disk.Username) ||
            !Enum.TryParse<AppRole>(disk.Role, out var role))
            return false;

        Guid? leagueId = Guid.TryParse(disk.LeagueId, out var lid) && lid != Guid.Empty ? lid : null;
        role = NormalizeBuiltInRole(disk.Username, role);
        if (role == AppRole.Guest)
            leagueId = null;

        if (!string.IsNullOrWhiteSpace(disk.Token))
            _tokens.Set(disk.Token, userId);
        else
            _tokens.Clear();

        _current = new AuthSession(
            userId,
            disk.Username,
            role,
            leagueId,
            string.IsNullOrWhiteSpace(disk.WhatsApp) ? null : disk.WhatsApp);
        if (leagueId is Guid bound)
            _league.Set(bound);
        else
            _league.Restore();
        ApplyModuleGates();
        if (disk.Workspace is int workspace && (int)AppWorkspaceStore.FromStored(workspace) == workspace)
        {
            Preferences.Default.Set(AppWorkspaceStore.Key, workspace);
            SessionDisk.FlushPlatformPrefs();
        }
        PersistSession(_current, disk.Token);
        return true;
    }

    private void ApplyLeagueAfterLogin(AuthSession session, string? leagueName = null)
    {
        if (session.LeagueId is Guid bound && bound != Guid.Empty)
            _league.Set(bound, leagueName);
        else
            _league.Clear();
    }

    private async Task CacheAdminHomeLeagueAsync(AuthSession session, string? leagueName, CancellationToken ct)
    {
        if (session.Role != AppRole.Admin || session.LeagueId is not Guid homeLeagueId || homeLeagueId == Guid.Empty)
            return;

        await using var db = await _accountDbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        var local = await db.Leagues.FirstOrDefaultAsync(league => league.Id == homeLeagueId, ct)
            .ConfigureAwait(false);
        var name = string.IsNullOrWhiteSpace(leagueName) ? local?.Name : leagueName.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException(
                "The server did not provide this League Admin's league name. Update the API, then sign in again.");

        if (local is null)
        {
            db.Leagues.Add(new League
            {
                Id = homeLeagueId,
                Name = name,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow
            });
        }
        else
        {
            local.Name = name;
            local.IsActive = true;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private void ApplyModuleGates()
    {
        if (_current?.Role == AppRole.SuperAdmin)
        {
            _usersGate.Unlock();
            _auctionsGate.Unlock();
        }
    }

    private async Task SeedDefaultUsersAsync(CancellationToken ct)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);

        // Role value 3 was GroundOwner; remove those legacy local accounts on upgrade.
        await db.Users.Where(u => (byte)u.Role == 3)
            .ExecuteDeleteAsync(ct).ConfigureAwait(false);

        async Task EnsureUser(string username, string password, AppRole role, Guid? leagueId)
        {
            if (await db.Users.AnyAsync(u => u.Username == username, ct).ConfigureAwait(false))
                return;
            var user = new AppUser
            {
                Username = username,
                Role = role,
                LeagueId = leagueId,
                IsActive = true,
                CreatedAtUtc = DateTime.Now
            };
            user.PasswordHash = _hasher.HashPassword(user, password);
            db.Users.Add(user);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        await EnsureUser("user", "user123", AppRole.Guest, null).ConfigureAwait(false);
        await EnsureSoleSuperAdminAsync(db, ct).ConfigureAwait(false);

        var guest = await db.Users.FirstOrDefaultAsync(u => u.Username == "user", ct).ConfigureAwait(false);
        if (guest is not null)
        {
            guest.Role = AppRole.Guest;
            guest.LeagueId = null;
            guest.IsActive = true;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Keeps only the platform admin as SuperAdmin in the offline login cache. No password is
    /// shipped in the app: the SuperAdmin signs in online once and <see cref="CacheLocalLoginAsync"/>
    /// stores the hash. (This used to re-hash a hard-coded password with PBKDF2 on every launch.)
    /// </summary>
    private async Task EnsureSoleSuperAdminAsync(JplDbContext db, CancellationToken ct)
    {
        const string username = PlatformAdmin.Username;

        var existing = await db.Users.FirstOrDefaultAsync(u => u.Username == username, ct).ConfigureAwait(false);
        if (existing is not null)
        {
            existing.Role = AppRole.SuperAdmin;
            existing.LeagueId = null;
            existing.IsActive = true;
        }

        var others = await db.Users
            .Where(u => u.Role == AppRole.SuperAdmin)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        foreach (var other in others)
        {
            if (string.Equals(other.Username, username, StringComparison.OrdinalIgnoreCase))
                continue;
            other.Role = AppRole.User;
            other.IsActive = false;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}
