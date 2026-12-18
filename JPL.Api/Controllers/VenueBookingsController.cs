using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using JPL.Api.Contracts;
using JPL.Api.Data;
using JPL.Api.Models;
using JPL.Api.Services;

namespace JPL.Api.Controllers;

[ApiController]
[Route("api/venuebookings")]
public sealed class VenueBookingsController : ControllerBase
{
    private readonly ApiDbContext _db;
    private readonly IApiDbFactory _dbs;

    public VenueBookingsController(ApiDbContext db, IApiDbFactory dbs)
    {
        _db = db;
        _dbs = dbs;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<VenueBookingDto>>> List(CancellationToken ct)
    {

        var list = await _db.VenueBookings.AsNoTracking()
            .Where(b => !b.IsDeleted)
            .Include(b => b.Participants)
            .OrderByDescending(b => b.BookingDateUtc)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var names = await LoadNamesAsync(list, ct).ConfigureAwait(false);
        return Ok(list.Select(b => ToDto(b, names)).ToList());
    }

    [HttpGet("page")]
    public async Task<ActionResult<PagedResult<VenueBookingDto>>> GetPage(
        int skip = 0, int take = 15, string? q = null, CancellationToken ct = default)
    {

        (skip, take) = Paging.Clamp(skip, take);
        var query = _db.VenueBookings.AsNoTracking().Where(b => !b.IsDeleted);
        var like = Paging.LikePattern(q);
        if (like is not null)
        {
            query = query.Where(b =>
                _db.Venues.Any(v => v.Id == b.VenueId && EF.Functions.Like(v.Name.ToLower(), like)) ||
                _db.Players.Any(p => p.Id == b.BookedByPlayerId && EF.Functions.Like(p.FullName.ToLower(), like)));
        }

        var total = await query.CountAsync(ct).ConfigureAwait(false);
        var list = await query
            .Include(b => b.Participants)
            .OrderByDescending(b => b.BookingDateUtc)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var names = await LoadNamesAsync(list, ct).ConfigureAwait(false);
        return Ok(new PagedResult<VenueBookingDto>(list.Select(b => ToDto(b, names)).ToList(), total, skip, take));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<VenueBookingDto>> Get(Guid id, CancellationToken ct)
    {

        var entity = await _db.VenueBookings.AsNoTracking()
            .Include(b => b.Participants)
            .FirstOrDefaultAsync(b => b.Id == id && !b.IsDeleted, ct)
            .ConfigureAwait(false);
        if (entity is null) return NotFound();

        var names = await LoadNamesAsync(new[] { entity }, ct).ConfigureAwait(false);
        return Ok(ToDto(entity, names));
    }

    [HttpPost]
    public async Task<ActionResult<VenueBookingDto>> Create([FromBody] VenueBookingUpsertRequest request, CancellationToken ct)
    {
        if (!TryGetCaller(out var userId, out var role))
            return Unauthorized();
        if (!IsLeagueWriter(role))
            return StatusCode(StatusCodes.Status403Forbidden, "Only admins can create venue bookings.");

        var err = await ValidateAsync(request, ct).ConfigureAwait(false);
        if (err is not null) return BadRequest(err);

        var id = request.Id is Guid g && g != Guid.Empty ? g : Guid.NewGuid();
        // Idempotent create: a retry after a lost response returns the saved booking.
        var already = await _db.VenueBookings.Include(b => b.Participants).FirstOrDefaultAsync(b => b.Id == id, ct)
            .ConfigureAwait(false);
        if (already is not null)
        {
            if (already.IsDeleted || already.CreatedByUserId != userId)
                return Conflict("This venue booking already exists.");
            var existingNames = await LoadNamesAsync(new[] { already }, ct).ConfigureAwait(false);
            return Ok(ToDto(already, existingNames));
        }
        var now = DateTime.Now;
        var entity = new VenueBooking
        {
            Id = id,
            CreatedByUserId = userId,
            VenueId = request.VenueId,
            BookingDateUtc = request.BookingDateUtc,
            BookedByPlayerId = request.BookedByPlayerId,
            BookingCost = Math.Max(0, request.BookingCost),
            Version = 1,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            Participants = DedupParticipants(request.Participants)
                .Select(p => new VenueBookingParticipant
                {
                    VenueBookingId = id,
                    PlayerId = p.PlayerId,
                    Status = VenueBookingPaymentStatus.Normalize(p.Status),
                    Amount = Math.Max(0, p.Amount)
                }).ToList()
        };

        _db.VenueBookings.Add(entity);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        var names = await LoadNamesAsync(new[] { entity }, ct).ConfigureAwait(false);
        return Ok(ToDto(entity, names));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<VenueBookingDto>> Update(Guid id, [FromBody] VenueBookingUpsertRequest request, CancellationToken ct)
    {
        if (!TryGetCaller(out var userId, out var role))
            return Unauthorized();
        if (!IsLeagueWriter(role))
            return StatusCode(StatusCodes.Status403Forbidden, "Only admins can edit venue bookings.");

        var err = await ValidateAsync(request, ct).ConfigureAwait(false);
        if (err is not null) return BadRequest(err);

        var entity = await _db.VenueBookings
            .FirstOrDefaultAsync(b => b.Id == id && !b.IsDeleted, ct)
            .ConfigureAwait(false);
        if (entity is null) return NotFound();

        if (entity.CreatedByUserId != userId)
            return StatusCode(StatusCodes.Status403Forbidden, "Only the admin who created this booking can edit it.");

        entity.VenueId = request.VenueId;
        entity.BookingDateUtc = request.BookingDateUtc;
        entity.BookedByPlayerId = request.BookedByPlayerId;
        entity.BookingCost = Math.Max(0, request.BookingCost);
        entity.UpdatedAtUtc = DateTime.Now;
        entity.Version++;

        await _db.Entry(entity).Collection(b => b.Participants).LoadAsync(ct).ConfigureAwait(false);
        var participantRequests = DedupParticipants(request.Participants).ToDictionary(p => p.PlayerId);
        foreach (var participant in entity.Participants.ToList())
        {
            if (!participantRequests.Remove(participant.PlayerId, out var desired))
            {
                entity.Participants.Remove(participant);
                _db.VenueBookingParticipants.Remove(participant);
                continue;
            }

            participant.Status = VenueBookingPaymentStatus.Normalize(desired.Status);
            participant.Amount = Math.Max(0, desired.Amount);
        }
        foreach (var participant in participantRequests.Values)
            entity.Participants.Add(new VenueBookingParticipant
            {
                VenueBookingId = id,
                PlayerId = participant.PlayerId,
                Status = VenueBookingPaymentStatus.Normalize(participant.Status),
                Amount = Math.Max(0, participant.Amount)
            });

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        await _db.Entry(entity).Collection(b => b.Participants).LoadAsync(ct).ConfigureAwait(false);

        var names = await LoadNamesAsync(new[] { entity }, ct).ConfigureAwait(false);
        return Ok(ToDto(entity, names));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        if (!TryGetCaller(out var userId, out var role))
            return Unauthorized();
        if (!IsLeagueWriter(role))
            return StatusCode(StatusCodes.Status403Forbidden, "Only admins can delete venue bookings.");

        var entity = await _db.VenueBookings.FirstOrDefaultAsync(b => b.Id == id && !b.IsDeleted, ct)
            .ConfigureAwait(false);
        if (entity is null) return NotFound();

        if (entity.CreatedByUserId != userId)
            return StatusCode(StatusCodes.Status403Forbidden, "Only the admin who created this booking can delete it.");

        entity.IsDeleted = true;
        entity.UpdatedAtUtc = DateTime.Now;
        entity.Version++;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        return NoContent();
    }

    private bool TryGetCaller(out Guid userId, out string role)
    {
        userId = Guid.Empty;
        role = string.Empty;

        if (HttpContext.Items.TryGetValue("JplUserId", out var idObj) && idObj is Guid g)
            userId = g;
        else
        {
            var idText = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!Guid.TryParse(idText, out userId))
                return false;
        }

        if (HttpContext.Items.TryGetValue("JplRole", out var roleObj) && roleObj is string r && !string.IsNullOrWhiteSpace(r))
            role = r;
        else
            role = User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value ?? string.Empty;

        return userId != Guid.Empty && role.Length > 0;
    }

    private bool IsLeagueWriter(string role)
    {
        if (!string.Equals(role, nameof(AppRole.Admin), StringComparison.OrdinalIgnoreCase))
            return false;

        if (!HttpContext.Items.TryGetValue("JplHomeLeagueId", out var homeObj)
            || homeObj is not Guid home
            || home == Guid.Empty)
            return false;

        if (HttpContext.Request.Headers.TryGetValue("X-League-Id", out var header)
            && Guid.TryParse(header.ToString(), out var selected)
            && selected != Guid.Empty)
            return selected == home;

        return true;
    }

    private async Task<(Dictionary<Guid, string> Players, Dictionary<Guid, string> Users, Dictionary<Guid, string> Venues)> LoadNamesAsync(
        IReadOnlyList<VenueBooking> bookings, CancellationToken ct)
    {
        var playerIds = bookings
            .SelectMany(b => b.Participants.Select(p => p.PlayerId).Append(b.BookedByPlayerId))
            .Distinct()
            .ToList();
        var userIds = bookings.Select(b => b.CreatedByUserId).Distinct().ToList();
        var venueIds = bookings.Select(b => b.VenueId).Distinct().ToList();

        var players = playerIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Players.AsNoTracking()
                .Where(p => playerIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.FullName, ct)
                .ConfigureAwait(false);

        var users = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await LoadUserNamesAsync(userIds, ct).ConfigureAwait(false);

        var venues = venueIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Venues.AsNoTracking()
                .Where(v => venueIds.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, v => v.Name, ct)
                .ConfigureAwait(false);

        return (players, users, venues);
    }

    private async Task<Dictionary<Guid, string>> LoadUserNamesAsync(IReadOnlyList<Guid> userIds, CancellationToken ct)
    {
        await using var master = _dbs.CreateMaster();
        var rows = await master.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Username })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return rows.ToDictionary(u => u.Id, u => FormatCreatorDisplay(u.Username));
    }

    /// <summary>Platform admin login is HassanAnas — show the friendly name on booking cards.</summary>
    private static string FormatCreatorDisplay(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
            return "?";
        if (PlatformAdmin.Is(username))
            return "Hasan Anas";
        return username.Trim();
    }

    private static IEnumerable<VenueBookingParticipantRequest> DedupParticipants(
        IEnumerable<VenueBookingParticipantRequest> participants)
        => participants.GroupBy(p => p.PlayerId).Select(g => g.Last());

    private async Task<string?> ValidateAsync(VenueBookingUpsertRequest request, CancellationToken ct)
    {
        if (request.VenueId == Guid.Empty)
            return "Venue is required.";
        var venueOk = await _db.Venues.AsNoTracking()
            .AnyAsync(v => v.Id == request.VenueId && !v.IsDeleted, ct)
            .ConfigureAwait(false);
        if (!venueOk)
            return "Selected venue was not found.";
        if (request.BookedByPlayerId == Guid.Empty)
            return "Booked By player is required.";
        if (request.BookingCost < 0)
            return "Booking cost cannot be negative.";

        var seen = new HashSet<Guid>();
        foreach (var p in request.Participants)
        {
            if (p.PlayerId == Guid.Empty)
                return "Participant player is required.";
            if (!seen.Add(p.PlayerId))
                return "Duplicate participant player.";
            if (!VenueBookingPaymentStatus.IsValid(p.Status))
                return "Participant status must be Pending or Paid.";
            if (p.Amount < 0)
                return "Participant amount cannot be negative.";
        }

        return null;
    }

    private static VenueBookingDto ToDto(
        VenueBooking b,
        (Dictionary<Guid, string> Players, Dictionary<Guid, string> Users, Dictionary<Guid, string> Venues) names)
        => new()
        {
            Id = b.Id,
            CreatedByUserId = b.CreatedByUserId,
            CreatedByUsername = names.Users.GetValueOrDefault(b.CreatedByUserId, FormatCreatorDisplay(null)),
            VenueId = b.VenueId,
            VenueName = names.Venues.GetValueOrDefault(b.VenueId, "?"),
            BookingDateUtc = b.BookingDateUtc,
            BookedByPlayerId = b.BookedByPlayerId,
            BookedByPlayerName = names.Players.GetValueOrDefault(b.BookedByPlayerId, "?"),
            BookingCost = b.BookingCost,
            Version = b.Version,
            CreatedAtUtc = b.CreatedAtUtc,
            UpdatedAtUtc = b.UpdatedAtUtc,
            IsDeleted = b.IsDeleted,
            Participants = b.Participants.Select(p => new VenueBookingParticipantDto
            {
                PlayerId = p.PlayerId,
                PlayerName = names.Players.GetValueOrDefault(p.PlayerId, "?"),
                Status = p.Status,
                Amount = p.Amount
            }).ToList()
        };
}
