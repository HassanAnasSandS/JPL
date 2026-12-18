using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JPL.Domain;

namespace JPL.Services;

public interface IOutboxWriter
{
    /// <param name="basePayload">
    /// The row as it was before this edit (same shape as <paramref name="payload"/>). The server
    /// uses it to merge only the fields this device changed. When omitted, it is taken from the
    /// tracked entity's original values.
    /// </param>
    void Enqueue(JPL.Data.JplDbContext db, string entityType, Guid entityId, string operation, object payload,
        object? basePayload = null);
    void EnqueueEntity(JPL.Data.JplDbContext db, object entity, string operation);
}

public sealed class OutboxWriter : IOutboxWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>Master data the server merges field by field (see SyncMerge on the API).</summary>
    private static readonly HashSet<string> MergedEntityTypes = new(StringComparer.Ordinal)
    {
        nameof(Player), nameof(Team)
    };

    public void Enqueue(JPL.Data.JplDbContext db, string entityType, Guid entityId, string operation, object payload,
        object? basePayload = null)
    {
        // Fire-and-forget seed: EnsureLeagueWriteReady is async; use sync check via ChangeTracker/local rows.
        EnsureCursorSeed(db);
        // Tell the automatic Sync that local work is waiting (it debounces; never syncs inline).
        SyncSignals.RaiseLocalChangeQueued();

        var payloadJson = JsonSerializer.Serialize(payload, JsonOptions);
        var baseJson = basePayload is not null
            ? JsonSerializer.Serialize(basePayload, JsonOptions)
            : MergedEntityTypes.Contains(entityType)
                ? BaseFromTrackedEntity(db, entityType, entityId, payloadJson)
                : null; // Scoring rows: the scoring device always wins, no merge base needed.

        db.SyncOutbox.Add(new SyncOutboxItem
        {
            IdempotencyKey = Guid.NewGuid(),
            EntityType = entityType,
            EntityId = entityId,
            EntityKeyJson = JsonSerializer.Serialize(new { id = entityId }, JsonOptions),
            BasePayloadJson = baseJson,
            Operation = operation,
            PayloadJson = payloadJson,
            Status = SyncOutboxStatus.Pending
        });
    }

    /// <summary>
    /// Original (pre-edit) values of the payload's fields, read from the tracked entity.
    /// Null for new rows or when the entity is not tracked — the server then takes the
    /// whole payload as this device's change.
    /// </summary>
    private static string? BaseFromTrackedEntity(JPL.Data.JplDbContext db, string entityType, Guid entityId, string payloadJson)
    {
        try
        {
            db.ChangeTracker.DetectChanges();
            var entry = db.ChangeTracker.Entries().FirstOrDefault(candidate =>
                candidate.Metadata.ClrType.Name == entityType
                && candidate.Metadata.FindPrimaryKey()?.Properties is { Count: 1 } keys
                && candidate.Property(keys[0].Name).CurrentValue is Guid id
                && id == entityId);
            if (entry is null
                || entry.State is not (Microsoft.EntityFrameworkCore.EntityState.Modified
                    or Microsoft.EntityFrameworkCore.EntityState.Deleted))
                return null;

            using var document = JsonDocument.Parse(payloadJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            var values = new Dictionary<string, object?>();
            foreach (var field in document.RootElement.EnumerateObject())
            {
                var property = entry.Metadata.GetProperties().FirstOrDefault(p =>
                    !p.IsShadowProperty() && string.Equals(p.Name, field.Name, StringComparison.OrdinalIgnoreCase));
                if (property is not null)
                    values[field.Name] = entry.Property(property.Name).OriginalValue;
            }
            return values.Count == 0 ? null : JsonSerializer.Serialize(values, JsonOptions);
        }
        catch (Exception)
        {
            // A missing base only means "send the whole row" — never block the local save.
            return null;
        }
    }

    public void EnqueueEntity(JPL.Data.JplDbContext db, object entity, string operation)
    {
        // Snapshot based EF tracking only reports direct CLR property edits after
        // DetectChanges. Capture the original scalar values before SaveChanges so
        // offline edits can be compared safely with the server copy.
        db.ChangeTracker.DetectChanges();
        var metadata = db.Model.FindEntityType(entity.GetType())
                       ?? throw new InvalidOperationException($"Entity is not mapped for sync: {entity.GetType().Name}.");
        var entry = db.Entry(entity);
        var keyProperties = metadata.FindPrimaryKey()?.Properties
                           ?? throw new InvalidOperationException($"Entity has no primary key: {entity.GetType().Name}.");
        var key = keyProperties.ToDictionary(
            property => JsonNamingPolicy.CamelCase.ConvertName(property.Name),
            property => entry.Property(property.Name).CurrentValue);
        var entityId = keyProperties.Select(property => entry.Property(property.Name).CurrentValue)
            .OfType<Guid>().FirstOrDefault();
        if (entityId == Guid.Empty)
            throw new InvalidOperationException($"Sync entity key has no Guid value: {entity.GetType().Name}.");

        var payload = entry.Properties
            .Where(property => !property.Metadata.IsShadowProperty()
                               && !string.Equals(property.Metadata.Name, "ImagePath", StringComparison.Ordinal))
            .ToDictionary(
                property => JsonNamingPolicy.CamelCase.ConvertName(property.Metadata.Name),
                property => property.CurrentValue);
        var basePayload = entry.State is Microsoft.EntityFrameworkCore.EntityState.Modified
                or Microsoft.EntityFrameworkCore.EntityState.Deleted
            ? JsonSerializer.Serialize(metadata.GetProperties()
                .Where(property => !property.IsShadowProperty()
                    && !string.Equals(property.Name, "ImagePath", StringComparison.Ordinal))
                .ToDictionary(
                    property => JsonNamingPolicy.CamelCase.ConvertName(property.Name),
                    property => entry.Property(property.Name).OriginalValue), JsonOptions)
            : null;

        EnsureCursorSeed(db);
        SyncSignals.RaiseLocalChangeQueued();

        db.SyncOutbox.Add(new SyncOutboxItem
        {
            IdempotencyKey = Guid.NewGuid(),
            EntityType = metadata.ClrType.Name,
            EntityId = entityId,
            EntityKeyJson = JsonSerializer.Serialize(key, JsonOptions),
            BasePayloadJson = basePayload,
            Operation = operation,
            PayloadJson = JsonSerializer.Serialize(payload, JsonOptions),
            Status = SyncOutboxStatus.Pending
        });
    }

    private static void EnsureCursorSeed(JPL.Data.JplDbContext db)
    {
        if (db.CurrentLeagueId == Guid.Empty)
            return;

        // Prefer Local entries already tracked in this context (same TX as the write).
        if (db.SyncCursors.Local.Any(cursor => cursor.LeagueId == db.CurrentLeagueId))
            return;

        // Avoid a sync DB round-trip on every enqueue: probe once via Find if not tracked.
        var existing = db.SyncCursors.Find(db.CurrentLeagueId);
        if (existing is not null)
            return;

        db.SyncCursors.Add(new SyncCursor
        {
            LeagueId = db.CurrentLeagueId,
            LastSequence = 0,
            IsBootstrapped = false,
            LastSuccessfulSyncUtc = null
        });
    }
}
