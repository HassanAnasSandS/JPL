using JPL.Data;
using JPL.Domain;
using Microsoft.EntityFrameworkCore;

namespace JPL.Services;

public sealed class VenueListItem
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
}

public interface IVenueService
{
    Task<IReadOnlyList<VenueListItem>> GetAllAsync(CancellationToken ct = default);
    Task<ApiPagedResult<VenueListItem>> GetPageAsync(int skip, string? q, CancellationToken ct = default);
    Task<VenueListItem?> GetAsync(Guid id, CancellationToken ct = default);
    Task<VenueListItem> CreateAsync(string name, CancellationToken ct = default);
    Task<VenueListItem> UpdateAsync(Guid id, string name, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

/// <summary>
/// League Admin: venues live in the selected league's local database. Every change is written
/// locally with an outbox row and reaches the server only through Sync (pull keeps the local
/// copy current). Other roles read and write venues live on the server.
/// Venue Bookings stay live on the server for every role (see <see cref="VenueBookingService"/>).
/// </summary>
public sealed class VenueService : IVenueService
{
    private readonly IApiClient _api;
    private readonly IAuthService _auth;
    private readonly IDbContextFactory<JplDbContext> _dbFactory;
    private readonly IOutboxWriter _outbox;
    private readonly ISyncTrigger _sync;

    public VenueService(IApiClient api, IAuthService auth, IDbContextFactory<JplDbContext> dbFactory,
        IOutboxWriter outbox, ISyncTrigger sync)
    {
        _api = api; _auth = auth; _dbFactory = dbFactory; _outbox = outbox; _sync = sync;
    }

    private bool UsesLocal => LeagueSyncPolicy.UsesLocalStorage(_auth.Current);

    public async Task<IReadOnlyList<VenueListItem>> GetAllAsync(CancellationToken ct = default)
    {
        if (!UsesLocal)
        {
            var remote = await LiveApi.RunAsync(() => _api.GetVenuesAsync(ct)).ConfigureAwait(false);
            return remote.Where(row => !row.IsDeleted).OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
                .Select(ToItem).ToList();
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        var local = await db.Venues.AsNoTracking().Where(row => !row.IsDeleted)
            .ToListAsync(ct).ConfigureAwait(false);
        return local.OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).Select(ToItem).ToList();
    }

    public async Task<ApiPagedResult<VenueListItem>> GetPageAsync(int skip, string? q, CancellationToken ct = default)
    {
        var all = await GetAllAsync(ct).ConfigureAwait(false);
        var filtered = string.IsNullOrWhiteSpace(q) ? all
            : all.Where(row => row.Name.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        return new ApiPagedResult<VenueListItem>(filtered.Skip(Math.Max(0, skip)).Take(ListPaging.PageSize).ToList(),
            filtered.Count, Math.Max(0, skip), ListPaging.PageSize);
    }

    public async Task<VenueListItem?> GetAsync(Guid id, CancellationToken ct = default)
    {
        if (!UsesLocal)
        {
            var live = await LiveApi.RunAsync(() => _api.GetVenueAsync(id, ct)).ConfigureAwait(false);
            return live is null || live.IsDeleted ? null : ToItem(live);
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        var local = await db.Venues.AsNoTracking().FirstOrDefaultAsync(row => row.Id == id, ct).ConfigureAwait(false);
        return local is null || local.IsDeleted ? null : ToItem(local);
    }

    public async Task<VenueListItem> CreateAsync(string name, CancellationToken ct = default)
    {
        _auth.EnsureCanWrite();
        var cleanName = RequireName(name);
        if (!UsesLocal)
        {
            // Id from the app makes a retried create safe (the API returns the saved row).
            var saved = await LiveApi.RunAsync(() => _api.CreateVenueAsync(new { id = Guid.NewGuid(), name = cleanName }, ct))
                .ConfigureAwait(false);
            return ToItem(saved);
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        await EnsureNameAvailableAsync(db, cleanName, null, ct).ConfigureAwait(false);
        await LocalCacheGate.EnsureLeagueWriteReadyAsync(db, ct).ConfigureAwait(false);
        var now = DateTime.UtcNow;
        var entity = new Venue { Id = Guid.NewGuid(), Name = cleanName, Version = 1, CreatedAtUtc = now, UpdatedAtUtc = now };
        db.Venues.Add(entity);
        _outbox.EnqueueEntity(db, entity, "Upsert");
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        _sync.RequestSyncNow();
        return ToItem(entity);
    }

    public async Task<VenueListItem> UpdateAsync(Guid id, string name, CancellationToken ct = default)
    {
        _auth.EnsureCanWrite();
        var cleanName = RequireName(name);
        if (!UsesLocal)
        {
            var saved = await LiveApi.RunAsync(() => _api.UpdateVenueAsync(id, new { id, name = cleanName }, ct))
                .ConfigureAwait(false);
            return ToItem(saved);
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        await EnsureNameAvailableAsync(db, cleanName, id, ct).ConfigureAwait(false);
        var entity = await db.Venues.FirstOrDefaultAsync(row => row.Id == id && !row.IsDeleted, ct).ConfigureAwait(false)
                     ?? throw new InvalidOperationException("Venue not found.");
        await LocalCacheGate.EnsureLeagueWriteReadyAsync(db, ct).ConfigureAwait(false);
        entity.Name = cleanName;
        entity.Version++;
        entity.UpdatedAtUtc = DateTime.UtcNow;
        _outbox.EnqueueEntity(db, entity, "Upsert");
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        _sync.RequestSyncNow();
        return ToItem(entity);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        _auth.EnsureCanWrite();
        if (!UsesLocal)
        {
            await LiveApi.DeleteAsync(() => _api.DeleteVenueAsync(id, ct)).ConfigureAwait(false);
            return;
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        if (await db.Series.AnyAsync(row => row.VenueId == id, ct).ConfigureAwait(false))
            throw new InvalidOperationException("This venue is used by a series and cannot be deleted.");
        if (await db.Tournaments.AnyAsync(row => row.VenueId == id, ct).ConfigureAwait(false))
            throw new InvalidOperationException("This venue is used by a tournament and cannot be deleted.");
        await EnsureNoServerBookingsAsync(id, ct).ConfigureAwait(false);

        var entity = await db.Venues.FirstOrDefaultAsync(row => row.Id == id, ct).ConfigureAwait(false);
        if (entity is null || entity.IsDeleted)
            return;
        await LocalCacheGate.EnsureLeagueWriteReadyAsync(db, ct).ConfigureAwait(false);
        entity.IsDeleted = true;
        entity.Version++;
        entity.UpdatedAtUtc = DateTime.UtcNow;
        _outbox.EnqueueEntity(db, entity, "Delete");
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        _sync.RequestSyncNow();
    }

    /// <summary>
    /// Venue Bookings stay live on the server, so the local database cannot tell whether a venue
    /// still has bookings. Ask the bookings API (a live module) before queueing the delete.
    /// </summary>
    private async Task EnsureNoServerBookingsAsync(Guid venueId, CancellationToken ct)
    {
        IReadOnlyList<ApiVenueBookingDto> bookings;
        try
        {
            bookings = await LiveApi.RunAsync(() => _api.GetVenueBookingsAsync(ct)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OfflineException or TimeoutException || NetworkUi.IsNetworkFailure(ex))
        {
            throw new InvalidOperationException(
                "Venue bookings could not be checked (no connection). Connect to the internet and delete again.");
        }

        if (bookings.Any(row => !row.IsDeleted && row.VenueId == venueId))
            throw new InvalidOperationException("Cannot delete this venue because it has bookings.");
    }

    private static async Task EnsureNameAvailableAsync(JplDbContext db, string name, Guid? excludeId, CancellationToken ct)
    {
        var lower = name.ToLower();
        if (await db.Venues.AnyAsync(row => row.Id != excludeId && !row.IsDeleted && row.Name.ToLower() == lower, ct)
                .ConfigureAwait(false))
            throw new InvalidOperationException($"Venue \"{name}\" already exists.");
    }

    private static VenueListItem ToItem(Venue entity) => new() { Id = entity.Id, Name = entity.Name };
    private static VenueListItem ToItem(ApiVenueDto dto) => new() { Id = dto.Id, Name = dto.Name };

    private static string RequireName(string? name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0) throw new ArgumentException("Venue name is required.");
        if (trimmed.Length > 160) throw new ArgumentException("Venue name must be 160 characters or fewer.");
        return trimmed;
    }
}
