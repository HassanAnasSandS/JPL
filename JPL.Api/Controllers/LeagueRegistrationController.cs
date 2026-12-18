using System.Collections.Concurrent;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using JPL.Api.Contracts;
using JPL.Api.Data;
using JPL.Api.Models;
using JPL.Api.Services;

namespace JPL.Api.Controllers;

/// <summary>
/// Public sign-up: anyone can register a new league and becomes its League Admin.
/// Always a brand-new league with its own database and the standard free trial; the caller can
/// never pick a role, an existing league or a trial date.
/// </summary>
[ApiController]
[Route("api/public/leagues")]
public sealed class LeagueRegistrationController : ControllerBase
{
    /// <summary>One registration at a time: keeps the name checks and the database creation race-free.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Accounts the platform itself looks up by name; nobody may sign up as one of these.</summary>
    private static readonly HashSet<string> ReservedUsernames = new(StringComparer.OrdinalIgnoreCase)
    {
        PlatformAdmin.Username, "user", "guest", "admin", "superadmin", "JPAdmin", "Hassan", "Cric360"
    };

    private readonly IApiDbFactory _dbs;
    private readonly LeagueDatabaseManager _manager;
    private readonly LeagueRegistrationThrottle _throttle;
    private readonly ILogger<LeagueRegistrationController> _log;
    private readonly PasswordHasher<AppUser> _hasher = new();

    public LeagueRegistrationController(
        IApiDbFactory dbs, LeagueDatabaseManager manager, LeagueRegistrationThrottle throttle,
        ILogger<LeagueRegistrationController> log)
    {
        _dbs = dbs;
        _manager = manager;
        _throttle = throttle;
        _log = log;
    }

    [HttpPost("register")]
    [RequestSizeLimit(4_000_000)]
    public async Task<ActionResult<LeagueRegisteredDto>> Register([FromBody] LeagueRegisterRequest request)
    {
        if (!LeaguesController.TryValidateName(request.LeagueName, out var name, out var error))
            return BadRequest(error);
        if (!LeaguesController.TryDecodeImage(request.ImageBase64, out var image, out error))
            return BadRequest(error);
        if (image is not null && !LooksLikePhoto(image))
            return BadRequest("League logo must be a PNG or JPG image.");
        if (!PakistanWhatsApp.TryNormalize(request.WhatsAppNumber, out var whatsApp))
            return BadRequest(PakistanWhatsApp.RequiredError);
        if (!TryValidateUsername(request.Username, out var username, out error))
            return BadRequest(error);
        if (!TryValidatePassword(request.Password, username, out error))
            return BadRequest(error);

        // Not the request token: once the database is being created the work must finish, even if
        // the phone loses its connection, or a half-made league would be left behind.
        await Gate.WaitAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        try
        {
            var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
            if (_throttle.IsBlocked(ip))
                return StatusCode(StatusCodes.Status429TooManyRequests,
                    "Too many leagues were registered from here. Please try again later, or contact Cric360 on WhatsApp.");

            await using var db = _dbs.CreateMaster();
            var lowered = username.ToLowerInvariant();
            if (await db.Users.AsNoTracking().AnyAsync(u => u.Username.ToLower() == lowered).ConfigureAwait(false))
                return Conflict($"Username \"{username}\" is already taken. Choose another one.");

            // Names and database names only: no logos, this list can be long.
            var everyone = await db.Leagues.IgnoreQueryFilters().AsNoTracking()
                .Select(l => new { l.Id, l.Name, l.DatabaseName, l.IsDeleted })
                .ToListAsync()
                .ConfigureAwait(false);
            if (everyone.Any(l => !l.IsDeleted && LeaguesController.SameName(l.Name, name)))
                return Conflict($"A league named \"{name}\" already exists. Choose another name.");

            _throttle.Record(ip);

            var league = new League
            {
                Id = Guid.NewGuid(),
                Name = name,
                ImageBytes = image,
                IsActive = true,
                CreatedAtUtc = DateTime.Now,
                UpdatedAtUtc = DateTime.Now,
                TrialEndsOn = SubscriptionRules.NewTrialEnd(SubscriptionRules.Today())
            };
            var admin = new AppUser
            {
                Id = Guid.NewGuid(),
                Username = username,
                Role = AppRole.Admin,
                LeagueId = league.Id,
                WhatsAppNumber = whatsApp,
                IsActive = true,
                CreatedAtUtc = DateTime.Now
            };
            admin.PasswordHash = _hasher.HashPassword(admin, request.Password!);

            try
            {
                var reserved = everyone.Select(l => l.DatabaseName)
                    .Concat(everyone.Select(l => (string?)LeagueDatabaseManager.NameFor(l.Id, l.Name)));
                league.DatabaseName = await _manager.ProvisionNewAsync(league.Id, league.Name, reserved)
                    .ConfigureAwait(false);
                db.Leagues.Add(league);
                db.Users.Add(admin);
                await db.SaveChangesAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "League self-registration failed for {LeagueName} (db {Db})", name, league.DatabaseName);
                return StatusCode(StatusCodes.Status500InternalServerError,
                    "Your league could not be created. Please try again, or contact Cric360 on WhatsApp.");
            }

            _log.LogInformation("League self-registered {LeagueId} {LeagueName} admin={Username} db={Db}",
                league.Id, league.Name, admin.Username, league.DatabaseName);
            return Ok(new LeagueRegisteredDto(league.Id, league.Name, admin.Username, league.TrialEndsOn));
        }
        finally
        {
            Gate.Release();
        }
    }

    private static bool TryValidateUsername(string? raw, out string username, out string error)
    {
        username = raw?.Trim() ?? string.Empty;
        error = string.Empty;
        if (username.Length is < 3 or > 40)
            error = "Username must be 3 to 40 characters.";
        else if (!username.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
            error = "Username can use letters, numbers, dot, dash and underscore only.";
        else if (ReservedUsernames.Contains(username))
            error = $"Username \"{username}\" is not available. Choose another one.";
        return error.Length == 0;
    }

    private static bool TryValidatePassword(string? password, string username, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(password) || password.Length < 6)
            error = "Password must be at least 6 characters.";
        else if (password.Length > 128)
            error = "Password must be 128 characters or fewer.";
        else if (password != password.Trim())
            error = "Password cannot start or end with a space.";
        else if (string.Equals(password, username, StringComparison.OrdinalIgnoreCase))
            error = "Password cannot be the same as the username.";
        return error.Length == 0;
    }

    /// <summary>PNG, JPG or WebP by its first bytes — strangers' files are shown to every visitor.</summary>
    private static bool LooksLikePhoto(ReadOnlySpan<byte> bytes)
        => bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47 })
           || bytes.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF })
           || (bytes.Length > 12 && bytes.StartsWith("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8));
}

/// <summary>Every sign-up creates a database, so limit them per visitor and overall.</summary>
public sealed class LeagueRegistrationThrottle
{
    private const int MaxPerVisitor = 5;
    private const int MaxOverall = 100;
    private static readonly TimeSpan VisitorWindow = TimeSpan.FromHours(1);
    private static readonly TimeSpan OverallWindow = TimeSpan.FromHours(24);

    private readonly ConcurrentQueue<(DateTime At, string Ip)> _recent = new();

    public bool IsBlocked(string? ip)
    {
        var now = DateTime.UtcNow;
        while (_recent.TryPeek(out var oldest) && now - oldest.At > OverallWindow)
            _recent.TryDequeue(out _);
        return _recent.Count >= MaxOverall
               || _recent.Count(r => r.Ip == (ip ?? string.Empty) && now - r.At < VisitorWindow) >= MaxPerVisitor;
    }

    public void Record(string? ip) => _recent.Enqueue((DateTime.UtcNow, ip ?? string.Empty));
}
