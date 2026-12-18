using System.Net;
using System.Text.Json;
using JPL.Data;
using JPL.Domain;
using Microsoft.EntityFrameworkCore;

namespace JPL.Services;

/// <summary>
/// Auction/Drafting, Venue Bookings and Expenses are handled live on the server for
/// every role, the League Admin included: no local SQLite rows, no outbox, no Sync pull.
/// Venues are NOT live for the League Admin: they are local-first and travel through Sync.
/// </summary>
public static class LiveModules
{
    /// <summary>Sync entity types that live only on the server now (never pulled, never queued).</summary>
    public static readonly IReadOnlySet<string> ServerOnlyEntityTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(Auction), nameof(AuctionCaptain), nameof(AuctionLot),
        nameof(VenueBooking), nameof(VenueBookingParticipant),
        nameof(Expense), nameof(ExpenseContribution)
    };

    public static bool IsServerOnly(string? entityType)
        => entityType is not null && ServerOnlyEntityTypes.Contains(entityType);

    /// <summary>API paths of these modules (allowed for the League Admin outside Sync).</summary>
    public static bool IsLiveModulePath(string path)
        => path.Contains("/api/auctions", StringComparison.OrdinalIgnoreCase)
           || path.Contains("/api/venuebookings", StringComparison.OrdinalIgnoreCase)
           || path.Contains("/api/expenses", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Another device saved first; reload and apply the change again.</summary>
public sealed class LiveVersionConflictException(string message) : InvalidOperationException(message);

/// <summary>Turns API failures of the live modules into short messages the pages can show.</summary>
public static class LiveApi
{
    public static async Task<T> RunAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is not null)
        {
            throw Translate(ex);
        }
    }

    public static async Task RunAsync(Func<Task> call)
    {
        try
        {
            await call().ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is not null)
        {
            throw Translate(ex);
        }
    }

    /// <summary>Delete that tolerates "already gone".</summary>
    public static async Task DeleteAsync(Func<Task> call)
    {
        try
        {
            await call().ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Already deleted on the server.
        }
        catch (HttpRequestException ex) when (ex.StatusCode is not null)
        {
            throw Translate(ex);
        }
    }

    public static Exception Translate(HttpRequestException ex)
    {
        var message = CleanMessage(ex.Message);
        return ex.StatusCode switch
        {
            HttpStatusCode.Conflict when ex.Message.Contains("version_conflict", StringComparison.Ordinal)
                => new LiveVersionConflictException(message),
            HttpStatusCode.NotFound => new InvalidOperationException(
                string.IsNullOrWhiteSpace(message) || message.StartsWith("Not Found", StringComparison.OrdinalIgnoreCase)
                    ? "This record was not found on the server. It may have been deleted."
                    : message),
            _ => new InvalidOperationException(string.IsNullOrWhiteSpace(message) ? ex.Message : message, ex)
        };
    }

    /// <summary>"API 400: {"message":"…"}" → "…"; "API 400: plain text" → "plain text".</summary>
    internal static string CleanMessage(string raw)
    {
        var text = raw;
        if (text.StartsWith("API ", StringComparison.Ordinal))
        {
            var colon = text.IndexOf(':');
            if (colon > 0)
                text = text[(colon + 1)..].Trim();
        }

        if (text.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                foreach (var name in new[] { "message", "Message", "detail", "title" })
                {
                    if (doc.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(value.GetString()))
                        return value.GetString()!;
                }
            }
            catch (JsonException)
            {
                // not JSON — show as is
            }
        }

        return text.Trim().Trim('"');
    }

    /// <summary>
    /// The server checks that the venue exists. A League Admin's new or renamed venue reaches the
    /// server only on Sync, so stop early with a clear message instead of a server error.
    /// </summary>
    public static async Task EnsureVenueOnServerAsync(
        IDbContextFactory<JplDbContext> dbFactory, IAuthService auth, Guid venueId, CancellationToken ct)
    {
        if (!LeagueSyncPolicy.UsesLocalStorage(auth.Current) || venueId == Guid.Empty)
            return;

        await using var db = await dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        var pending = await db.SyncOutbox.AsNoTracking()
            .AnyAsync(row => row.EntityType == nameof(Venue)
                             && row.EntityId == venueId
                             && row.Status != SyncOutboxStatus.Completed, ct)
            .ConfigureAwait(false);
        if (!pending)
            return;

        var name = await db.Venues.AsNoTracking().IgnoreQueryFilters()
            .Where(v => v.Id == venueId).Select(v => v.Name).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        throw new InvalidOperationException(
            $"Venue \"{name ?? "selected"}\" is not on the server yet. Run Sync first, then save again.");
    }

    /// <summary>
    /// The server checks that players exist. A League Admin's new players reach the server
    /// only on Sync, so stop early with a clear message instead of a server error.
    /// </summary>
    public static async Task EnsurePlayersOnServerAsync(
        IDbContextFactory<JplDbContext> dbFactory, IAuthService auth, IEnumerable<Guid> playerIds, CancellationToken ct)
    {
        if (!LeagueSyncPolicy.UsesLocalStorage(auth.Current))
            return;
        var ids = playerIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0)
            return;

        await using var db = await dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        var pending = await db.SyncOutbox.AsNoTracking()
            .Where(row => row.EntityType == nameof(Player)
                          && row.Status != SyncOutboxStatus.Completed
                          && ids.Contains(row.EntityId))
            .Select(row => row.EntityId)
            .Distinct()
            .ToListAsync(ct)
            .ConfigureAwait(false);
        if (pending.Count == 0)
            return;

        var names = await db.Players.AsNoTracking().IgnoreQueryFilters()
            .Where(p => pending.Contains(p.Id))
            .Select(p => p.FullName)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var who = names.Count == 0 ? "A selected player" : string.Join(", ", names.Take(3)) + (names.Count > 3 ? "…" : string.Empty);
        throw new InvalidOperationException(
            $"{who} is not on the server yet. Run Sync first, then save again.");
    }
}
