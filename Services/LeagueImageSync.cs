using JPL.Data;
using Microsoft.EntityFrameworkCore;

namespace JPL.Services;

/// <summary>A photo stored on the server. Version changes when it is replaced; 0 = the server lost the file.</summary>
public sealed record ApiPhotoVersion(Guid Id, long Version);

public sealed record ImageSyncResult(int Sent, int Received, IReadOnlyList<string> Problems);

/// <summary>
/// Player photos and team logos of the League Admin. The picture files never travel in the
/// Sync outbox, so this step sends the ones chosen on this device and fetches the ones
/// changed elsewhere. A picture that fails stays queued for the next Sync.
/// </summary>
public sealed class LeagueImageSync(IDbContextFactory<JplDbContext> dbFactory, IApiClient api)
{
    private const int MaxParallel = 4;
    private static readonly TimeSpan PerImageTimeout = TimeSpan.FromSeconds(30);

    public async Task<ImageSyncResult> RunAsync(Guid leagueId, bool canSend, CancellationToken ct)
    {
        // Lets these requests through the League Admin's local-first gate.
        using var syncScope = AdminSyncRequestScope.Enter();
        List<Guid> players, teams;
        await using (var db = await dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false))
        {
            players = await db.Players.AsNoTracking().Where(p => p.LeagueId == leagueId)
                .Select(p => p.Id).ToListAsync(ct).ConfigureAwait(false);
            teams = await db.Teams.AsNoTracking().Where(t => t.LeagueId == leagueId)
                .Select(t => t.Id).ToListAsync(ct).ConfigureAwait(false);
        }

        var a = await RunKindAsync("players", players, api.GetPlayerPhotoVersionsAsync, api.GetPlayerImageAsync,
            api.UploadPlayerImageAsync, api.DeletePlayerImageAsync, canSend, ct).ConfigureAwait(false);
        var b = await RunKindAsync("teams", teams, api.GetTeamPhotoVersionsAsync, api.GetTeamImageAsync,
            api.UploadTeamImageAsync, api.DeleteTeamImageAsync, canSend, ct).ConfigureAwait(false);
        return new ImageSyncResult(a.Sent + b.Sent, a.Received + b.Received, [.. a.Problems, .. b.Problems]);
    }

    private static async Task<ImageSyncResult> RunKindAsync(
        string kind,
        List<Guid> ids,
        Func<CancellationToken, Task<IReadOnlyList<ApiPhotoVersion>>> getVersions,
        Func<Guid, CancellationToken, Task<byte[]?>> download,
        Func<Guid, byte[], string, CancellationToken, Task> upload,
        Func<Guid, CancellationToken, Task> remove,
        bool canSend,
        CancellationToken ct)
    {
        var server = (await getVersions(ct).ConfigureAwait(false)).ToDictionary(v => v.Id, v => v.Version);
        var sent = 0;
        var received = 0;
        var problems = new List<string>();
        // Uploaded picture -> the state it had when it was read, to mark it synced afterwards.
        var uploaded = new Dictionary<Guid, string?>();

        await Parallel.ForEachAsync(ids,
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallel, CancellationToken = ct },
            async (id, token) =>
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(PerImageTimeout);
                try
                {
                    var state = ImageDiskCache.ReadState(kind, id);
                    var onServer = server.TryGetValue(id, out var version);
                    var hasFile = ImageDiskCache.Exists(kind, id);

                    if (Is(state, ImageDiskCache.DeletedPrefix))
                    {
                        if (!canSend)
                            return;
                        if (onServer)
                        {
                            await remove(id, timeout.Token).ConfigureAwait(false);
                            Interlocked.Increment(ref sent);
                        }
                        if (ImageDiskCache.ReadState(kind, id) == state)
                            ImageDiskCache.Delete(kind, id);
                        return;
                    }

                    var lostOnServer = onServer && version == 0;
                    var send = hasFile && (lostOnServer || Is(state, ImageDiskCache.PendingPrefix)
                        // Saved by an app version that never sent photos: keep the newer picture.
                        || (state is null && (!onServer || ImageDiskCache.SavedAt(kind, id) > version)));
                    if (send)
                    {
                        if (!canSend)
                            return;
                        var bytes = await ImageDiskCache.TryReadAsync(kind, id, timeout.Token).ConfigureAwait(false);
                        if (bytes is not { Length: > 0 })
                            return;
                        await upload(id, bytes, "photo.jpg", timeout.Token).ConfigureAwait(false);
                        Interlocked.Increment(ref sent);
                        lock (uploaded)
                            uploaded[id] = state;
                        return;
                    }

                    if (lostOnServer)
                        return;
                    if (!onServer)
                    {
                        // It was in sync before, so it was removed on the server.
                        if (Is(state, ImageDiskCache.SyncedPrefix))
                        {
                            ImageDiskCache.Delete(kind, id);
                            Interlocked.Increment(ref received);
                        }
                        return;
                    }

                    if (hasFile && state == ImageDiskCache.SyncedPrefix + version)
                        return;
                    var fresh = await download(id, timeout.Token).ConfigureAwait(false);
                    // Skip when the user picked another picture in the meantime.
                    if (fresh is not { Length: > 0 } || ImageDiskCache.ReadState(kind, id) != state)
                        return;
                    await ImageDiskCache.SaveAsync(kind, id, fresh, token).ConfigureAwait(false);
                    ImageDiskCache.WriteState(kind, id, ImageDiskCache.SyncedPrefix + version);
                    Interlocked.Increment(ref received);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lock (problems)
                        problems.Add($"{kind} {id:D}: {NetworkUi.UserMessage(ex)}");
                }
            }).ConfigureAwait(false);

        if (uploaded.Count > 0)
        {
            var after = (await getVersions(ct).ConfigureAwait(false)).ToDictionary(v => v.Id, v => v.Version);
            foreach (var (id, state) in uploaded)
            {
                if (after.TryGetValue(id, out var version) && ImageDiskCache.ReadState(kind, id) == state)
                    ImageDiskCache.WriteState(kind, id, ImageDiskCache.SyncedPrefix + version);
            }
        }

        if (received > 0)
            ImageDiskCache.BumpRevision();
        return new ImageSyncResult(sent, received, problems);
    }

    private static bool Is(string? state, string prefix)
        => state?.StartsWith(prefix, StringComparison.Ordinal) == true;
}
