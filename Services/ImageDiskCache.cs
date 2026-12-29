namespace JPL.Services;

/// <summary>
/// Durable photo cache under AppData so Team/Player images survive offline and app restarts.
/// Binaries stay out of SyncOutbox (offline-sync rule).
/// </summary>
public static class ImageDiskCache
{
    private static string RootDir(string kind)
    {
        var dir = Path.Combine(FileSystem.AppDataDirectory, "image-cache", kind);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string PathFor(string kind, Guid id)
        => Path.Combine(RootDir(kind), id.ToString("D") + ".jpg");

    public static async Task SaveAsync(string kind, Guid id, byte[] bytes, CancellationToken ct = default)
    {
        if (bytes.Length == 0 || id == Guid.Empty)
            return;
        var path = PathFor(kind, id);
        await File.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false);
    }

    public static async Task<byte[]?> TryReadAsync(string kind, Guid id, CancellationToken ct = default)
    {
        var path = PathFor(kind, id);
        if (!File.Exists(path))
            return null;
        try
        {
            return await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    public static void Delete(string kind, Guid id)
    {
        TryDelete(PathFor(kind, id));
        TryDelete(StatePathFor(kind, id));
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            /* ignore */
        }
    }

    // ---- Sync state: a small text file next to the picture ----
    // "pending:<token>"  chosen on this device, not sent yet
    // "deleted:<token>"  removed on this device, server not told yet
    // "synced:<version>" same as the server's version
    // (no file)          picture saved by an app version that never sent photos

    public const string PendingPrefix = "pending:";
    public const string DeletedPrefix = "deleted:";
    public const string SyncedPrefix = "synced:";

    private static int _revision;

    /// <summary>Goes up when Sync changes a picture on disk, so in-memory copies are dropped.</summary>
    public static int Revision => Volatile.Read(ref _revision);

    public static void BumpRevision() => Interlocked.Increment(ref _revision);

    private static string StatePathFor(string kind, Guid id)
        => Path.Combine(RootDir(kind), id.ToString("D") + ".state");

    public static string? ReadState(string kind, Guid id)
    {
        var path = StatePathFor(kind, id);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public static void WriteState(string kind, Guid id, string state)
        => File.WriteAllText(StatePathFor(kind, id), state);

    /// <summary>Saves a picture the user chose and queues it for the next Sync.</summary>
    public static async Task SaveForUploadAsync(string kind, Guid id, byte[] bytes, CancellationToken ct = default)
    {
        await SaveAsync(kind, id, bytes, ct).ConfigureAwait(false);
        WriteState(kind, id, PendingPrefix + Guid.NewGuid().ToString("N"));
        SyncSignals.RaiseLocalChangeQueued();
    }

    /// <summary>Removes the picture here and queues the removal for the next Sync.</summary>
    public static void DeleteForUpload(string kind, Guid id)
    {
        TryDelete(PathFor(kind, id));
        WriteState(kind, id, DeletedPrefix + Guid.NewGuid().ToString("N"));
        SyncSignals.RaiseLocalChangeQueued();
    }

    public static bool Exists(string kind, Guid id) => File.Exists(PathFor(kind, id));

    /// <summary>When the picture was saved here, on the same scale as the server's version.</summary>
    public static long SavedAt(string kind, Guid id)
        => new DateTimeOffset(File.GetLastWriteTimeUtc(PathFor(kind, id))).ToUnixTimeMilliseconds();
}
