using System.Collections.Concurrent;
using System.Globalization;

namespace JPL.Services;

/// <summary>Subscription dates for one league as last reported by the server.</summary>
public sealed record LeagueSubscriptionInfo(DateOnly ExpiresOn, DateOnly GraceEndsOn, DateOnly TrialEndsOn);

/// <summary>Where a league stands today (device calendar), using the same rules as the API.</summary>
public sealed record LeagueSubscriptionStatus(
    Guid LeagueId,
    string Phase,
    DateOnly ExpiresOn,
    DateOnly GraceEndsOn,
    int DaysLeft,
    bool IsReadOnly,
    bool ShowWarning,
    string Message);

/// <summary>
/// Client copy of the league subscription (6 months free → annual fee → 7 grace days → read-only).
/// The server sends the dates on login and in the X-Cric360-Subscription header of every league
/// call (sync calls for the League Admin). They are kept per league on the device so an offline
/// League Admin still knows the status. Mirrors JPL.Api SubscriptionRules — keep the two in step.
/// </summary>
public static class LeagueSubscriptionState
{
    public const string HeaderName = "X-Cric360-Subscription";
    public const int WarnDaysBefore = 15;

    private const string KeyPrefix = "cric360.subscription.";
    private static readonly ConcurrentDictionary<Guid, LeagueSubscriptionInfo?> Known = new();

    /// <summary>Raised (any thread) when a league's phase changes, e.g. Grace → Expired or Expired → Active.</summary>
    public static event Action<Guid>? Changed;

    public static LeagueSubscriptionInfo? Get(Guid leagueId)
    {
        if (leagueId == Guid.Empty)
            return null;
        return Known.GetOrAdd(leagueId, static id => Load(id));
    }

    public static void Update(Guid leagueId, LeagueSubscriptionInfo info)
    {
        if (leagueId == Guid.Empty)
            return;
        var before = Evaluate(leagueId)?.Phase;
        var previous = Get(leagueId);
        if (previous == info)
            return;

        Known[leagueId] = info;
        try
        {
            Preferences.Default.Set(KeyPrefix + leagueId.ToString("N"), Serialize(info));
        }
        catch
        {
            /* storage unavailable — keep the in-memory copy */
        }

        if (!string.Equals(before, Evaluate(leagueId)?.Phase, StringComparison.Ordinal))
        {
            // Pages show/hide Add/Edit from CanWrite — make them reload with the new state.
            DataFreshness.Bump();
            try { Changed?.Invoke(leagueId); }
            catch { /* UI listeners must not break callers */ }
        }
    }

    /// <summary>Parses "phase=…;expires=yyyy-MM-dd;grace=yyyy-MM-dd;trial=yyyy-MM-dd".</summary>
    public static bool TryParseHeader(string? value, out LeagueSubscriptionInfo info)
    {
        info = null!;
        if (string.IsNullOrWhiteSpace(value))
            return false;
        DateOnly? expires = null, grace = null, trial = null;
        foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0)
                continue;
            var key = part[..eq];
            if (!DateOnly.TryParseExact(part[(eq + 1)..], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date))
                continue;
            switch (key)
            {
                case "expires": expires = date; break;
                case "grace": grace = date; break;
                case "trial": trial = date; break;
            }
        }

        if (expires is null || grace is null || trial is null)
            return false;
        info = new LeagueSubscriptionInfo(expires.Value, grace.Value, trial.Value);
        return true;
    }

    public static LeagueSubscriptionStatus? Evaluate(Guid? leagueId)
    {
        if (leagueId is not Guid id || Get(id) is not { } info)
            return null;
        return Evaluate(id, info, DateOnly.FromDateTime(DateTime.Now));
    }

    /// <summary>True only after the grace days have passed. Unknown status never locks anyone out.</summary>
    public static bool IsReadOnly(Guid? leagueId) => Evaluate(leagueId)?.IsReadOnly == true;

    public static LeagueSubscriptionStatus Evaluate(Guid leagueId, LeagueSubscriptionInfo info, DateOnly today)
    {
        string phase;
        int daysLeft;
        if (today <= info.ExpiresOn)
        {
            phase = today <= info.TrialEndsOn && info.ExpiresOn <= info.TrialEndsOn ? "Trial" : "Active";
            daysLeft = info.ExpiresOn.DayNumber - today.DayNumber;
        }
        else if (today <= info.GraceEndsOn)
        {
            phase = "Grace";
            daysLeft = info.GraceEndsOn.DayNumber - today.DayNumber;
        }
        else
        {
            phase = "Expired";
            daysLeft = 0;
        }

        var warn = phase is "Grace" or "Expired" || daysLeft <= WarnDaysBefore;
        return new LeagueSubscriptionStatus(
            leagueId, phase, info.ExpiresOn, info.GraceEndsOn, daysLeft,
            IsReadOnly: phase == "Expired", warn, Describe(phase, info, daysLeft, warn));
    }

    private static string Describe(string phase, LeagueSubscriptionInfo info, int daysLeft, bool warn)
    {
        var end = info.ExpiresOn.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        var graceEnd = info.GraceEndsOn.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        var left = daysLeft switch
        {
            0 => "today",
            1 => "in 1 day",
            _ => $"in {daysLeft} days"
        };
        return phase switch
        {
            "Trial" when warn => $"Free trial ends {left} ({end}). Pay the annual fee to keep using this league.",
            "Trial" => $"Free trial until {end}.",
            "Active" when warn => $"Subscription ends {left} ({end}). Please pay the annual fee to renew.",
            "Active" => $"Subscription active until {end}.",
            "Grace" => $"Subscription ended on {end}. Pay the annual fee "
                       + (daysLeft == 0 ? "today" : $"within {daysLeft} day{(daysLeft == 1 ? "" : "s")}")
                       + $" (by {graceEnd}) or this league becomes read-only.",
            _ => $"Subscription expired on {end}. This league is read-only until the annual fee is paid."
        };
    }

    private static LeagueSubscriptionInfo? Load(Guid leagueId)
    {
        try
        {
            var raw = Preferences.Default.Get(KeyPrefix + leagueId.ToString("N"), string.Empty);
            return TryParseHeader(raw, out var info) ? info : null;
        }
        catch
        {
            return null;
        }
    }

    private static string Serialize(LeagueSubscriptionInfo info)
        => $"expires={info.ExpiresOn:yyyy-MM-dd};grace={info.GraceEndsOn:yyyy-MM-dd};trial={info.TrialEndsOn:yyyy-MM-dd}";
}

/// <summary>Shows the subscription warning popup — at most once a day per league and phase.</summary>
public static class LeagueSubscriptionNotice
{
    private const string ShownKeyPrefix = "cric360.subscription.notice.";
    private static int _showing;

    /// <param name="auth">Only the league's own Admin / User is asked to pay.</param>
    public static async Task ShowIfNeededAsync(IAuthService auth, ILeagueContext league, bool force = false)
    {
        var session = auth.Current;
        if (session is null || session.Role is not (Domain.AppRole.Admin or Domain.AppRole.User))
            return;
        if (session.LeagueId is not Guid home || home == Guid.Empty || league.CurrentLeagueId != home)
            return;
        var status = LeagueSubscriptionState.Evaluate(home);
        if (status is null || !status.ShowWarning)
            return;

        var stamp = $"{DateTime.Now:yyyy-MM-dd}|{status.Phase}";
        var key = ShownKeyPrefix + home.ToString("N");
        if (!force && string.Equals(Preferences.Default.Get(key, string.Empty), stamp, StringComparison.Ordinal))
            return;
        if (Interlocked.Exchange(ref _showing, 1) == 1)
            return;

        try
        {
            var page = Shell.Current ?? Application.Current?.Windows.FirstOrDefault()?.Page;
            if (page is null)
                return;
            Preferences.Default.Set(key, stamp);

            var title = status.Phase switch
            {
                "Expired" => "Subscription expired",
                "Grace" => "Subscription payment due",
                _ => "Subscription ending soon"
            };
            var body = status.Message
                       + Environment.NewLine + Environment.NewLine
                       + $"To renew, contact Cric360 on WhatsApp {LeagueRegistrationContact.WhatsAppDisplay}.";
            var contact = await page.DisplayAlert(title, body, "WhatsApp", "OK").ConfigureAwait(true);
            if (contact)
                await Launcher.Default.OpenAsync(RenewalWhatsAppUri(league.CurrentLeagueName)).ConfigureAwait(true);
        }
        catch
        {
            /* a notice must never crash navigation */
        }
        finally
        {
            Interlocked.Exchange(ref _showing, 0);
        }
    }

    private static Uri RenewalWhatsAppUri(string? leagueName)
    {
        var message = "Hello Cric360 team," + Environment.NewLine + Environment.NewLine
                      + "I would like to renew the annual subscription for my league"
                      + (string.IsNullOrWhiteSpace(leagueName) ? "." : $": {leagueName}.")
                      + Environment.NewLine + "Please share the payment details. Thank you.";
        return new Uri($"https://wa.me/{LeagueRegistrationContact.WhatsAppDigits}?text={Uri.EscapeDataString(message)}");
    }
}

/// <summary>Badge colours for subscription phases (league management screens).</summary>
public static class LeagueSubscriptionColors
{
    public static Color For(string? phase, bool warning) => phase switch
    {
        "Expired" => Color.FromArgb("#C62828"),
        "Grace" => Color.FromArgb("#EF6C00"),
        _ when warning => Color.FromArgb("#B7791F"),
        "Trial" => Color.FromArgb("#1565C0"),
        "Active" => Color.FromArgb("#2E7D32"),
        _ => Color.FromArgb("#6B7785")
    };
}
