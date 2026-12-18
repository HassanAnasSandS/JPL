using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using JPL.Api.Contracts;
using JPL.Api.Data;
using JPL.Api.Models;
using JPL.Api.Services;

namespace JPL.Api.Controllers;

/// <summary>
/// Platform admin records league fees that were collected outside the app (cash, bank, wallet).
/// Every payment extends the league; mistakes are voided (never deleted) so history stays complete.
/// </summary>
[ApiController]
[Route("api/leagues/{leagueId:guid}/subscription")]
public sealed class LeagueSubscriptionsController : ControllerBase
{
    private const decimal MaxAmount = 100_000_000m;
    private static readonly string[] KnownMethods = ["Cash", "Bank transfer", "JazzCash", "Easypaisa", "Cheque", "Other"];

    private readonly IApiDbFactory _dbs;
    private readonly LeagueSubscriptionService _subscriptions;
    private readonly ILogger<LeagueSubscriptionsController> _log;

    public LeagueSubscriptionsController(
        IApiDbFactory dbs, LeagueSubscriptionService subscriptions, ILogger<LeagueSubscriptionsController> log)
    {
        _dbs = dbs;
        _subscriptions = subscriptions;
        _log = log;
    }

    [HttpGet]
    public async Task<ActionResult<LeagueSubscriptionDetailDto>> Get(Guid leagueId, CancellationToken ct)
    {
        if (!CallerIsPlatformAdmin())
            return PlatformOnly();
        await using var db = _dbs.CreateMaster();
        var detail = await DetailAsync(db, leagueId, ct).ConfigureAwait(false);
        return detail is null ? NotFound("League not found.") : Ok(detail);
    }

    [HttpPost("payments")]
    public async Task<ActionResult<LeagueSubscriptionDetailDto>> AddPayment(
        Guid leagueId, [FromBody] AddSubscriptionPaymentRequest request, CancellationToken ct)
    {
        if (!CallerIsPlatformAdmin())
            return PlatformOnly();
        if (request is null)
            return BadRequest("Payment details are required.");
        if (request.Amount <= 0 || request.Amount > MaxAmount)
            return BadRequest("Enter the amount received (more than 0).");
        if (request.Years is < 1 or > 5)
            return BadRequest("A payment can cover 1 to 5 years.");
        var today = SubscriptionRules.Today();
        if (request.PaidOn > today)
            return BadRequest("Payment date cannot be in the future.");
        if (request.PaidOn < today.AddYears(-2))
            return BadRequest("Payment date is too old.");
        var method = CleanMethod(request.Method);
        if (method is null)
            return BadRequest("Choose how the payment was received.");
        var reference = Clean(request.Reference, 100);
        var notes = Clean(request.Notes, 500);

        await using var db = _dbs.CreateMaster();
        var current = await _subscriptions.LoadAsync(db, leagueId, ct).ConfigureAwait(false);
        if (current is null)
            return NotFound("League not found.");

        var (start, end) = SubscriptionRules.NextPeriod(current.ExpiresOn, request.PaidOn, request.Years);
        db.LeagueSubscriptionPayments.Add(new LeagueSubscriptionPayment
        {
            LeagueId = leagueId,
            Amount = decimal.Round(request.Amount, 2),
            Currency = "PKR",
            PaidOn = request.PaidOn,
            Method = method,
            Reference = reference,
            Notes = notes,
            Years = request.Years,
            PeriodStart = start,
            PeriodEnd = end,
            RecordedByUserId = HttpContext.Items["JplUserId"] as Guid?,
            RecordedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        _subscriptions.Invalidate(leagueId);
        _log.LogInformation("Subscription payment recorded for league {LeagueId}: {Amount} PKR, covers {Start}..{End}",
            leagueId, request.Amount, start, end);
        return Ok(await DetailAsync(db, leagueId, ct).ConfigureAwait(false));
    }

    [HttpPost("payments/{paymentId:guid}/void")]
    public async Task<ActionResult<LeagueSubscriptionDetailDto>> VoidPayment(
        Guid leagueId, Guid paymentId, [FromBody] VoidSubscriptionPaymentRequest request, CancellationToken ct)
    {
        if (!CallerIsPlatformAdmin())
            return PlatformOnly();
        var reason = Clean(request?.Reason, 300);
        if (reason is null)
            return BadRequest("Write why this payment is being cancelled.");

        await using var db = _dbs.CreateMaster();
        var payment = await db.LeagueSubscriptionPayments
            .FirstOrDefaultAsync(p => p.Id == paymentId && p.LeagueId == leagueId, ct)
            .ConfigureAwait(false);
        if (payment is null)
            return NotFound("Payment not found.");
        if (!payment.IsVoided)
        {
            payment.IsVoided = true;
            payment.VoidReason = reason;
            payment.VoidedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            _subscriptions.Invalidate(leagueId);
            _log.LogWarning("Subscription payment {PaymentId} voided for league {LeagueId}: {Reason}",
                paymentId, leagueId, reason);
        }

        return Ok(await DetailAsync(db, leagueId, ct).ConfigureAwait(false));
    }

    /// <summary>Extend or shorten the free trial (e.g. a goodwill extension).</summary>
    [HttpPut("trial")]
    public async Task<ActionResult<LeagueSubscriptionDetailDto>> SetTrialEnd(
        Guid leagueId, [FromBody] SetTrialEndRequest request, CancellationToken ct)
    {
        if (!CallerIsPlatformAdmin())
            return PlatformOnly();
        if (request is null)
            return BadRequest("Trial end date is required.");

        await using var db = _dbs.CreateMaster();
        var league = await db.Leagues.FirstOrDefaultAsync(l => l.Id == leagueId, ct).ConfigureAwait(false);
        if (league is null)
            return NotFound("League not found.");
        var created = DateOnly.FromDateTime(league.CreatedAtUtc);
        if (request.TrialEndsOn < created)
            return BadRequest("Trial cannot end before the league was created.");
        if (request.TrialEndsOn > SubscriptionRules.Today().AddYears(3))
            return BadRequest("Trial end is too far in the future.");

        league.TrialEndsOn = request.TrialEndsOn;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        _subscriptions.Invalidate(leagueId);
        return Ok(await DetailAsync(db, leagueId, ct).ConfigureAwait(false));
    }

    private async Task<LeagueSubscriptionDetailDto?> DetailAsync(MasterDbContext db, Guid leagueId, CancellationToken ct)
    {
        var league = await db.Leagues.AsNoTracking().FirstOrDefaultAsync(l => l.Id == leagueId, ct).ConfigureAwait(false);
        if (league is null)
            return null;
        var payments = await db.LeagueSubscriptionPayments.AsNoTracking()
            .Where(p => p.LeagueId == leagueId)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var paidThrough = payments.Where(p => !p.IsVoided).Select(p => (DateOnly?)p.PeriodEnd).Max();
        var status = SubscriptionRules.Evaluate(leagueId, SubscriptionRules.TrialEnd(league), paidThrough, SubscriptionRules.Today());
        return new LeagueSubscriptionDetailDto(
            league.Id,
            league.Name,
            ToDto(status),
            payments
                .OrderByDescending(p => p.PaidOn)
                .ThenByDescending(p => p.RecordedAtUnixMs)
                .Select(p => new SubscriptionPaymentDto(
                    p.Id, p.Amount, p.Currency, p.PaidOn, p.Method, p.Reference, p.Notes, p.Years,
                    p.PeriodStart, p.PeriodEnd,
                    DateTimeOffset.FromUnixTimeMilliseconds(p.RecordedAtUnixMs).LocalDateTime,
                    p.IsVoided, p.VoidReason))
                .ToList());
    }

    public static SubscriptionStatusDto ToDto(SubscriptionStatus s)
        => new(s.Phase, s.TrialEndsOn, s.PaidThrough, s.ExpiresOn, s.GraceEndsOn, s.DaysLeft, s.IsReadOnly, s.ShowWarning, s.Message);

    private static string? CleanMethod(string? raw)
    {
        var text = Clean(raw, 40);
        if (text is null)
            return null;
        return KnownMethods.FirstOrDefault(m => string.Equals(m, text, StringComparison.OrdinalIgnoreCase)) ?? text;
    }

    private static string? Clean(string? raw, int max)
    {
        var text = raw?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;
        return text.Length <= max ? text : text[..max];
    }

    private ObjectResult PlatformOnly()
        => StatusCode(StatusCodes.Status403Forbidden, "Only the platform admin can manage league subscriptions.");

    private bool CallerIsPlatformAdmin()
    {
        var role = HttpContext.Items.TryGetValue("JplRole", out var roleObj) && roleObj is string r ? r : string.Empty;
        var name = HttpContext.Items.TryGetValue("JplUsername", out var nameObj) && nameObj is string n ? n : string.Empty;
        return string.Equals(role, nameof(AppRole.SuperAdmin), StringComparison.OrdinalIgnoreCase)
               && PlatformAdmin.Is(name);
    }
}
