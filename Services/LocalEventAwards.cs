using Microsoft.EntityFrameworkCore;
using JPL.Data;
using JPL.Domain;
using Srv = JPL.Api.Services;

namespace JPL.Services;

/// <summary>
/// Tournament / series awards computed from the balls on this device, with the server's own
/// calculator (linked into the app). Used while the event is complete locally but the server
/// has not filled its award columns yet, so awards show before Sync. Nothing is saved or queued:
/// the server's values arrive with the next Sync.
/// </summary>
internal static class LocalEventAwards
{
    internal sealed record Result(
        Guid? PlayerOfEventId, string? PlayerOfEventName,
        Guid? BestBatsmanId, string? BestBatsmanName,
        Guid? BestBowlerId, string? BestBowlerName,
        Guid? BestFielderId, string? BestFielderName);

    /// <param name="completedMatchIds">The event's completed matches, in fixture order.</param>
    /// <returns>Null when this device has no balls for those matches.</returns>
    internal static async Task<Result?> ComputeAsync(
        JplDbContext db, IReadOnlyList<Guid> completedMatchIds, CancellationToken ct)
    {
        if (completedMatchIds.Count == 0)
            return null;

        var rows = await db.Deliveries.AsNoTracking()
            .Where(d => completedMatchIds.Contains(d.MatchId))
            .ToListAsync(ct)
            .ConfigureAwait(false);
        if (rows.Count == 0)
            return null;

        var order = completedMatchIds.Distinct().Select((id, index) => (id, index))
            .ToDictionary(x => x.id, x => x.index);
        var deliveries = rows.OrderBy(d => order[d.MatchId]).ThenBy(d => d.Sequence).ToList();
        var awards = Srv.EventAwardsCalculator.Compute(deliveries);

        var ids = new[] { awards.PlayerOfEventId, awards.BestBatsmanId, awards.BestBowlerId, awards.BestFielderId }
            .OfType<Guid>().Distinct().ToArray();
        var names = await db.Players.AsNoTracking().Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.FullName, ct)
            .ConfigureAwait(false);
        string? NameOf(Guid? id) => id is Guid playerId ? names.GetValueOrDefault(playerId) : null;

        return new Result(
            awards.PlayerOfEventId, NameOf(awards.PlayerOfEventId),
            awards.BestBatsmanId, NameOf(awards.BestBatsmanId),
            awards.BestBowlerId, NameOf(awards.BestBowlerId),
            awards.BestFielderId, NameOf(awards.BestFielderId));
    }
}
