using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using JPL.Api.Data;
using JPL.Api.Models;

namespace JPL.Api.Services;

/// <summary>Where a league stands. Phase: Trial, Active, Grace (expired but still writable) or Expired (read-only).</summary>
public sealed record SubscriptionStatus(
    Guid LeagueId,
    string Phase,
    DateOnly TrialEndsOn,
    DateOnly? PaidThrough,
    DateOnly ExpiresOn,
    DateOnly GraceEndsOn,
    int DaysLeft,
    bool IsReadOnly,
    bool ShowWarning,
    string Message);

/// <summary>
/// The subscription rules in one place:
/// a new league gets 6 months free; each recorded payment adds 1+ years; after the paid/free
/// period ends there are 7 grace days (everything works, with a warning); after that the league
/// is read-only until a payment is recorded. The app mirrors these rules (Services/LeagueSubscriptionState.cs).
/// </summary>
public static class SubscriptionRules
{
    public const int TrialMonths = 6;
    public const int GraceDays = 7;
    /// <summary>Start warning this many days before the end date.</summary>
    public const int WarnDaysBefore = 15;

    public const string Trial = "Trial";
    public const string Active = "Active";
    public const string Grace = "Grace";
    public const string Expired = "Expired";

    /// <summary>The server runs on Pakistan time; subscription days follow the local calendar.</summary>
    public static DateOnly Today() => DateOnly.FromDateTime(DateTime.Now);

    public static DateOnly NewTrialEnd(DateOnly from) => from.AddMonths(TrialMonths);

    public static DateOnly TrialEnd(League league)
        => league.TrialEndsOn ?? NewTrialEnd(DateOnly.FromDateTime(league.CreatedAtUtc));

    /// <summary>
    /// Period a new payment covers. Paying early or within grace continues from the current end
    /// date (no days lost, no free days gained); paying after the league went read-only starts
    /// from the payment date.
    /// </summary>
    public static (DateOnly Start, DateOnly End) NextPeriod(DateOnly currentExpiresOn, DateOnly paidOn, int years)
    {
        var start = paidOn <= currentExpiresOn.AddDays(GraceDays)
            ? currentExpiresOn.AddDays(1)
            : paidOn;
        return (start, start.AddYears(years).AddDays(-1));
    }

    public static SubscriptionStatus Evaluate(Guid leagueId, DateOnly trialEnd, DateOnly? paidThrough, DateOnly today)
    {
        var expires = paidThrough is DateOnly paid && paid > trialEnd ? paid : trialEnd;
        var graceEnd = expires.AddDays(GraceDays);

        string phase;
        int daysLeft;
        if (today <= expires)
        {
            // Still "Trial" only while nothing has been paid beyond the free period.
            phase = today <= trialEnd && (paidThrough is null || paidThrough <= trialEnd) ? Trial : Active;
            daysLeft = expires.DayNumber - today.DayNumber;
        }
        else if (today <= graceEnd)
        {
            phase = Grace;
            daysLeft = graceEnd.DayNumber - today.DayNumber;
        }
        else
        {
            phase = Expired;
            daysLeft = 0;
        }

        var showWarning = phase is Grace or Expired || daysLeft <= WarnDaysBefore;
        var message = Describe(phase, expires, graceEnd, daysLeft, showWarning);
        return new SubscriptionStatus(
            leagueId, phase, trialEnd, paidThrough, expires, graceEnd, daysLeft,
            IsReadOnly: phase == Expired, showWarning, message);
    }

    private static string Describe(string phase, DateOnly expires, DateOnly graceEnd, int daysLeft, bool warn)
    {
        var end = expires.ToString("dd MMM yyyy");
        var left = daysLeft switch
        {
            0 => "today",
            1 => "in 1 day",
            _ => $"in {daysLeft} days"
        };
        return phase switch
        {
            Trial when warn => $"Free trial ends {left} ({end}). Pay the annual fee to keep using this league.",
            Trial => $"Free trial until {end}.",
            Active when warn => $"Subscription ends {left} ({end}). Please pay the annual fee to renew.",
            Active => $"Subscription active until {end}.",
            Grace => $"Subscription ended on {end}. Pay the annual fee {(daysLeft == 0 ? "today" : $"within {daysLeft} day{(daysLeft == 1 ? "" : "s")}")} "
                     + $"(by {graceEnd:dd MMM yyyy}) or this league becomes read-only.",
            _ => $"Subscription expired on {end}. This league is read-only until the annual fee is paid."
        };
    }
}

/// <summary>Reads league subscription status (cached briefly — the write guard asks on every request).</summary>
public sealed class LeagueSubscriptionService
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);
    private readonly IMemoryCache _cache;

    public LeagueSubscriptionService(IMemoryCache cache) => _cache = cache;

    public async Task<SubscriptionStatus?> GetAsync(MasterDbContext db, Guid leagueId, CancellationToken ct)
    {
        if (leagueId == Guid.Empty)
            return null;
        var key = CacheKey(leagueId);
        if (_cache.TryGetValue(key, out SubscriptionStatus? cached))
            return cached;

        var status = await LoadAsync(db, leagueId, ct).ConfigureAwait(false);
        _cache.Set(key, status, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = CacheFor,
            Size = 1
        });
        return status;
    }

    /// <summary>Cached lookup that opens the master database only on a cache miss.</summary>
    public async Task<SubscriptionStatus?> GetAsync(IApiDbFactory dbs, Guid leagueId, CancellationToken ct)
    {
        if (leagueId == Guid.Empty)
            return null;
        if (_cache.TryGetValue(CacheKey(leagueId), out SubscriptionStatus? cached))
            return cached;
        await using var db = dbs.CreateMaster();
        return await GetAsync(db, leagueId, ct).ConfigureAwait(false);
    }

    /// <summary>Uncached — use right before recording a payment.</summary>
    public async Task<SubscriptionStatus?> LoadAsync(MasterDbContext db, Guid leagueId, CancellationToken ct)
    {
        var league = await db.Leagues.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == leagueId, ct)
            .ConfigureAwait(false);
        if (league is null)
            return null;
        var ends = await db.LeagueSubscriptionPayments.AsNoTracking()
            .Where(p => p.LeagueId == leagueId && !p.IsVoided)
            .Select(p => p.PeriodEnd)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return SubscriptionRules.Evaluate(
            leagueId, SubscriptionRules.TrialEnd(league), ends.Count == 0 ? null : ends.Max(), SubscriptionRules.Today());
    }

    /// <summary>Status for many leagues at once (league management list).</summary>
    public static async Task<Dictionary<Guid, SubscriptionStatus>> LoadManyAsync(
        MasterDbContext db, IReadOnlyCollection<League> leagues, CancellationToken ct)
    {
        var ids = leagues.Select(l => l.Id).ToList();
        var rows = ids.Count == 0
            ? new List<(Guid LeagueId, DateOnly PeriodEnd)>()
            : (await db.LeagueSubscriptionPayments.AsNoTracking()
                    .Where(p => ids.Contains(p.LeagueId) && !p.IsVoided)
                    .Select(p => new { p.LeagueId, p.PeriodEnd })
                    .ToListAsync(ct)
                    .ConfigureAwait(false))
                .Select(r => (r.LeagueId, r.PeriodEnd))
                .ToList();
        var paid = rows.GroupBy(r => r.LeagueId).ToDictionary(g => g.Key, g => g.Max(r => r.PeriodEnd));
        var today = SubscriptionRules.Today();
        return leagues.ToDictionary(
            l => l.Id,
            l => SubscriptionRules.Evaluate(
                l.Id, SubscriptionRules.TrialEnd(l), paid.TryGetValue(l.Id, out var p) ? p : null, today));
    }

    public void Invalidate(Guid leagueId) => _cache.Remove(CacheKey(leagueId));

    /// <summary>Compact form sent to the app in the X-Cric360-Subscription response header.</summary>
    public static string ToHeader(SubscriptionStatus s)
        => $"phase={s.Phase};expires={s.ExpiresOn:yyyy-MM-dd};grace={s.GraceEndsOn:yyyy-MM-dd};trial={s.TrialEndsOn:yyyy-MM-dd}";

    private static string CacheKey(Guid leagueId) => "sub:" + leagueId.ToString("N");
}
