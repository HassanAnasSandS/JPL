using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using JPL.Api.Data;
using JPL.Api.Models;

namespace JPL.Api.Services;

/// <summary>
/// Server-side bearer sessions. Token format stays "{random}.{userId:N}" so existing clients
/// parse it the same way, but the random part is now 256 bits and must match a stored,
/// unexpired, unrevoked session — knowing a user id is no longer enough to sign in as them.
/// </summary>
public sealed class SessionTokenService
{
    /// <summary>Message text deliberately contains "no longer active" so already-installed apps
    /// (which force a re-login on that phrase) send the user back to Login without losing local data.</summary>
    public const string ExpiredMessage = "Your sign-in is no longer active. Please sign in again.";

    private static readonly TimeSpan ValidationCacheTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan SlideEvery = TimeSpan.FromHours(1);

    private readonly IMemoryCache _cache;
    private readonly TimeSpan _lifetime;
    private readonly ConcurrentDictionary<Guid, int> _generation = new();

    public SessionTokenService(IMemoryCache cache, IConfiguration config)
    {
        _cache = cache;
        var days = config.GetValue<int?>("Auth:SessionDays") ?? 60;
        _lifetime = TimeSpan.FromDays(Math.Clamp(days, 1, 365));
    }

    public static string Hash(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static bool TryParseUserId(string? token, out Guid userId)
    {
        userId = Guid.Empty;
        if (string.IsNullOrWhiteSpace(token))
            return false;
        var dot = token.LastIndexOf('.');
        if (dot <= 0 || dot >= token.Length - 1)
            return false;
        return Guid.TryParseExact(token[(dot + 1)..], "N", out userId);
    }

    public async Task<string> IssueAsync(MasterDbContext db, Guid userId, string? device, CancellationToken ct)
    {
        var random = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var token = random + "." + userId.ToString("N");
        var now = NowMs();
        db.UserSessions.Add(new UserSession
        {
            UserId = userId,
            TokenHash = Hash(token),
            CreatedAtUnixMs = now,
            LastSeenAtUnixMs = now,
            ExpiresAtUnixMs = now + (long)_lifetime.TotalMilliseconds,
            Device = string.IsNullOrWhiteSpace(device) ? null : device.Trim()[..Math.Min(device.Trim().Length, 120)]
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return token;
    }

    /// <summary>True when the token belongs to <paramref name="userId"/> and is live. Slides expiry while used.</summary>
    public async Task<bool> ValidateAsync(MasterDbContext db, string token, Guid userId, CancellationToken ct)
    {
        var hash = Hash(token);
        var key = CacheKey(userId, hash);
        if (_cache.TryGetValue(key, out _))
            return true;

        var now = NowMs();
        var session = await db.UserSessions.AsNoTracking()
            .Where(s => s.TokenHash == hash)
            .Select(s => new { s.Id, s.UserId, s.ExpiresAtUnixMs, s.RevokedAtUnixMs, s.LastSeenAtUnixMs })
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);

        if (session is null || session.UserId != userId || session.RevokedAtUnixMs is not null
            || session.ExpiresAtUnixMs <= now)
            return false;

        if (now - session.LastSeenAtUnixMs >= (long)SlideEvery.TotalMilliseconds)
        {
            var newExpiry = now + (long)_lifetime.TotalMilliseconds;
            await db.UserSessions.Where(s => s.Id == session.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.LastSeenAtUnixMs, now)
                    .SetProperty(x => x.ExpiresAtUnixMs, newExpiry), ct)
                .ConfigureAwait(false);
        }

        _cache.Set(key, true, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = ValidationCacheTtl,
            Size = 1
        });
        return true;
    }

    public async Task RevokeAsync(MasterDbContext db, string token, CancellationToken ct)
    {
        var hash = Hash(token);
        var now = NowMs();
        await db.UserSessions.Where(s => s.TokenHash == hash && s.RevokedAtUnixMs == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAtUnixMs, (long?)now), ct)
            .ConfigureAwait(false);
        if (TryParseUserId(token, out var userId))
            _cache.Remove(CacheKey(userId, hash));
    }

    /// <summary>Signs a user out everywhere (password change, deactivation, delete).</summary>
    public async Task RevokeAllAsync(MasterDbContext db, Guid userId, CancellationToken ct)
    {
        var now = NowMs();
        await db.UserSessions.Where(s => s.UserId == userId && s.RevokedAtUnixMs == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAtUnixMs, (long?)now), ct)
            .ConfigureAwait(false);
        _generation.AddOrUpdate(userId, 1, (_, g) => g + 1);
    }

    /// <summary>Drops sessions that expired or were revoked more than a week ago.</summary>
    public static async Task PurgeOldAsync(MasterDbContext db, CancellationToken ct = default)
    {
        var cutoff = NowMs() - (long)TimeSpan.FromDays(7).TotalMilliseconds;
        await db.UserSessions
            .Where(s => s.ExpiresAtUnixMs < cutoff || (s.RevokedAtUnixMs != null && s.RevokedAtUnixMs < cutoff))
            .ExecuteDeleteAsync(ct)
            .ConfigureAwait(false);
    }

    private string CacheKey(Guid userId, string hash)
        => $"sess:{_generation.GetValueOrDefault(userId)}:{hash}";

    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

/// <summary>
/// Brute-force guard for /api/auth/login: per-username and per-client-IP failure windows.
/// In memory is enough here — the API runs as one process.
/// </summary>
public sealed class LoginThrottle
{
    private const int MaxFailuresPerUser = 8;
    private const int MaxFailuresPerIp = 30;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<string, Queue<DateTime>> _failures = new();

    public bool IsBlocked(string username, string? ip, out TimeSpan retryAfter)
    {
        retryAfter = TimeSpan.Zero;
        var now = DateTime.UtcNow;
        var userWait = WaitFor("u:" + username.ToLowerInvariant(), MaxFailuresPerUser, now);
        var ipWait = string.IsNullOrEmpty(ip) ? TimeSpan.Zero : WaitFor("ip:" + ip, MaxFailuresPerIp, now);
        retryAfter = userWait > ipWait ? userWait : ipWait;
        return retryAfter > TimeSpan.Zero;
    }

    public void RecordFailure(string username, string? ip)
    {
        var now = DateTime.UtcNow;
        Add("u:" + username.ToLowerInvariant(), now);
        if (!string.IsNullOrEmpty(ip))
            Add("ip:" + ip, now);
    }

    public void RecordSuccess(string username)
        => _failures.TryRemove("u:" + username.ToLowerInvariant(), out _);

    private void Add(string key, DateTime now)
    {
        var q = _failures.GetOrAdd(key, _ => new Queue<DateTime>());
        lock (q)
        {
            Trim(q, now);
            q.Enqueue(now);
        }

        if (_failures.Count > 50_000)
            Sweep(now);
    }

    private TimeSpan WaitFor(string key, int max, DateTime now)
    {
        if (!_failures.TryGetValue(key, out var q))
            return TimeSpan.Zero;
        lock (q)
        {
            Trim(q, now);
            if (q.Count < max)
                return TimeSpan.Zero;
            return q.Peek() + Window - now;
        }
    }

    private static void Trim(Queue<DateTime> q, DateTime now)
    {
        while (q.Count > 0 && now - q.Peek() > Window)
            q.Dequeue();
    }

    private void Sweep(DateTime now)
    {
        foreach (var (key, q) in _failures)
        {
            lock (q)
            {
                Trim(q, now);
                if (q.Count == 0)
                    _failures.TryRemove(key, out _);
            }
        }
    }
}
