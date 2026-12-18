using JPL.Data;
using JPL.Domain;
using Microsoft.EntityFrameworkCore;

namespace JPL.Services;

public sealed record VenueBookingParticipantDraft(Guid PlayerId, string Status, decimal Amount);
public sealed record VenueBookingDraft(Guid VenueId, DateTime BookingDateUtc, Guid BookedByPlayerId,
    decimal BookingCost, IReadOnlyList<VenueBookingParticipantDraft> Participants);

public sealed class VenueBookingListItem
{
    public Guid Id { get; init; }
    public Guid CreatedByUserId { get; init; }
    public string CreatedByUsername { get; init; } = string.Empty;
    public Guid VenueId { get; init; }
    public string VenueName { get; init; } = string.Empty;
    public DateTime BookingDateUtc { get; init; }
    public Guid BookedByPlayerId { get; init; }
    public string BookedByPlayerName { get; init; } = string.Empty;
    public decimal BookingCost { get; init; }
    public decimal PaidAmount { get; init; }
    public decimal OutstandingAmount { get; init; }
    public int ParticipantCount { get; init; }
    public int PaidCount { get; init; }
    public int PendingCount { get; init; }
    public bool CanEdit { get; init; }
    public string DateText => BookingDateUtc.ToString("dd MMM yyyy");
    public string CostText => BookingCost.ToString("N0");
    public string PaidAmountText => PaidAmount.ToString("N0");
    public string OutstandingAmountText => OutstandingAmount.ToString("N0");
    public string ParticipantsLine => $"Players {ParticipantCount} · Paid {PaidCount} · Pending {PendingCount}";
    public string OwnerLine => $"Created by {CreatedByUsername}";
    public string BookedByLine => $"Booked by {BookedByPlayerName}";
}

public sealed class VenueBookingDetail
{
    public Guid Id { get; init; }
    public Guid CreatedByUserId { get; init; }
    public string CreatedByUsername { get; init; } = string.Empty;
    public Guid VenueId { get; init; }
    public string VenueName { get; init; } = string.Empty;
    public DateTime BookingDateUtc { get; init; }
    public Guid BookedByPlayerId { get; init; }
    public string BookedByPlayerName { get; init; } = string.Empty;
    public decimal BookingCost { get; init; }
    public bool CanEdit { get; init; }
    public IReadOnlyList<VenueBookingParticipantItem> Participants { get; init; } = Array.Empty<VenueBookingParticipantItem>();
}

public sealed class VenueBookingParticipantItem
{
    public Guid PlayerId { get; init; }
    public string PlayerName { get; init; } = string.Empty;
    public string Status { get; init; } = VenueBookingPaymentStatus.Pending;
    public decimal Amount { get; init; }
}

public interface IVenueBookingService
{
    Task<IReadOnlyList<VenueBookingListItem>> GetAllAsync(CancellationToken ct = default);
    Task<ApiPagedResult<VenueBookingListItem>> GetPageAsync(int skip, string? q, CancellationToken ct = default);
    Task<VenueBookingDetail?> GetAsync(Guid id, CancellationToken ct = default);
    Task<VenueBookingDetail> CreateAsync(VenueBookingDraft draft, CancellationToken ct = default);
    Task<VenueBookingDetail> UpdateAsync(Guid id, VenueBookingDraft draft, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

/// <summary>
/// Venue bookings live on the server for every role, the League Admin included: each read and
/// write is a direct API call (no local SQLite rows, no outbox, no Sync).
/// </summary>
public sealed class VenueBookingService : IVenueBookingService
{
    private readonly IApiClient _api;
    private readonly IAuthService _auth;
    private readonly IDbContextFactory<JplDbContext> _dbFactory;

    public VenueBookingService(IApiClient api, IAuthService auth, IDbContextFactory<JplDbContext> dbFactory)
    {
        _api = api; _auth = auth; _dbFactory = dbFactory;
    }

    public async Task<IReadOnlyList<VenueBookingListItem>> GetAllAsync(CancellationToken ct = default)
    {
        var live = await LiveApi.RunAsync(() => _api.GetVenueBookingsAsync(ct)).ConfigureAwait(false);
        return live.Where(row => !row.IsDeleted)
            .OrderByDescending(row => row.BookingDateUtc)
            .Select(row => ToListItem(row, CanEdit(row.CreatedByUserId)))
            .ToList();
    }

    public async Task<ApiPagedResult<VenueBookingListItem>> GetPageAsync(int skip, string? q, CancellationToken ct = default)
    {
        var live = await LiveApi.RunAsync(() => _api.GetVenueBookingsPageAsync(skip, q, ct)).ConfigureAwait(false);
        return live.WithItems((live.Items ?? [])
            .Select(row => ToListItem(row, CanEdit(row.CreatedByUserId))).ToList());
    }

    public async Task<VenueBookingDetail?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var live = await LiveApi.RunAsync(() => _api.GetVenueBookingAsync(id, ct)).ConfigureAwait(false);
        return live is null || live.IsDeleted ? null : ToDetail(live, CanEdit(live.CreatedByUserId));
    }

    public async Task<VenueBookingDetail> CreateAsync(VenueBookingDraft draft, CancellationToken ct = default)
    {
        _auth.EnsureCanWrite();
        Validate(draft);
        await EnsurePlayersAsync(draft, ct).ConfigureAwait(false);
        // Id from the app makes a retried create safe (the API returns the saved row).
        var saved = await LiveApi.RunAsync(() => _api.CreateVenueBookingAsync(Body(Guid.NewGuid(), draft), ct))
            .ConfigureAwait(false);
        return ToDetail(saved, CanEdit(saved.CreatedByUserId));
    }

    public async Task<VenueBookingDetail> UpdateAsync(Guid id, VenueBookingDraft draft, CancellationToken ct = default)
    {
        _auth.EnsureCanWrite();
        Validate(draft);
        await EnsurePlayersAsync(draft, ct).ConfigureAwait(false);
        var saved = await LiveApi.RunAsync(() => _api.UpdateVenueBookingAsync(id, Body(id, draft), ct))
            .ConfigureAwait(false);
        return ToDetail(saved, CanEdit(saved.CreatedByUserId));
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        _auth.EnsureCanWrite();
        await LiveApi.DeleteAsync(() => _api.DeleteVenueBookingAsync(id, ct)).ConfigureAwait(false);
    }

    private async Task EnsurePlayersAsync(VenueBookingDraft draft, CancellationToken ct)
    {
        await LiveApi.EnsureVenueOnServerAsync(_dbFactory, _auth, draft.VenueId, ct).ConfigureAwait(false);
        await LiveApi.EnsurePlayersOnServerAsync(_dbFactory, _auth,
            draft.Participants.Select(p => p.PlayerId).Append(draft.BookedByPlayerId), ct).ConfigureAwait(false);
    }

    private static object Body(Guid id, VenueBookingDraft draft) => new
    {
        id,
        venueId = draft.VenueId,
        bookingDateUtc = draft.BookingDateUtc,
        bookedByPlayerId = draft.BookedByPlayerId,
        bookingCost = draft.BookingCost,
        participants = draft.Participants.Select(p => new
        {
            playerId = p.PlayerId,
            status = VenueBookingPaymentStatus.Normalize(p.Status),
            amount = p.Amount
        }).ToList()
    };

    private VenueBookingListItem ToListItem(ApiVenueBookingDto dto, bool canEdit)
    {
        var paid = dto.Participants.Where(row => string.Equals(row.Status, VenueBookingPaymentStatus.Paid, StringComparison.OrdinalIgnoreCase)).ToList();
        var paidAmount = paid.Sum(row => row.Amount);
        var outstanding = dto.Participants.Where(row => !string.Equals(row.Status, VenueBookingPaymentStatus.Paid, StringComparison.OrdinalIgnoreCase))
            .Sum(row => row.Amount);
        return new VenueBookingListItem { Id = dto.Id, CreatedByUserId = dto.CreatedByUserId, CreatedByUsername = dto.CreatedByUsername,
            VenueId = dto.VenueId, VenueName = dto.VenueName, BookingDateUtc = dto.BookingDateUtc,
            BookedByPlayerId = dto.BookedByPlayerId, BookedByPlayerName = dto.BookedByPlayerName, BookingCost = dto.BookingCost,
            PaidAmount = paidAmount, OutstandingAmount = outstanding,
            ParticipantCount = dto.Participants.Count, PaidCount = paid.Count, PendingCount = dto.Participants.Count - paid.Count, CanEdit = canEdit };
    }

    private VenueBookingDetail ToDetail(ApiVenueBookingDto dto, bool canEdit) => new()
    {
        Id = dto.Id, CreatedByUserId = dto.CreatedByUserId, CreatedByUsername = dto.CreatedByUsername,
        VenueId = dto.VenueId, VenueName = dto.VenueName, BookingDateUtc = dto.BookingDateUtc,
        BookedByPlayerId = dto.BookedByPlayerId, BookedByPlayerName = dto.BookedByPlayerName,
        BookingCost = dto.BookingCost, CanEdit = canEdit,
        Participants = dto.Participants.Select(row => new VenueBookingParticipantItem { PlayerId = row.PlayerId,
            PlayerName = row.PlayerName, Status = VenueBookingPaymentStatus.Normalize(row.Status), Amount = row.Amount }).ToList()
    };

    private bool CanEdit(Guid ownerId) => _auth.CanWrite && _auth.Current?.UserId == ownerId;

    private static void Validate(VenueBookingDraft draft)
    {
        if (draft.VenueId == Guid.Empty) throw new ArgumentException("Venue is required.");
        if (draft.BookedByPlayerId == Guid.Empty) throw new ArgumentException("Booked By player is required.");
        if (draft.BookingCost < 0) throw new ArgumentException("Booking cost cannot be negative.");
        var seen = new HashSet<Guid>();
        foreach (var row in draft.Participants)
        {
            if (row.PlayerId == Guid.Empty) throw new ArgumentException("Participant player is required.");
            if (!seen.Add(row.PlayerId)) throw new ArgumentException("Duplicate participant player.");
            if (!VenueBookingPaymentStatus.IsValid(row.Status)) throw new ArgumentException("Participant status must be Pending or Paid.");
            if (row.Amount < 0) throw new ArgumentException("Participant amount cannot be negative.");
        }
    }
}
