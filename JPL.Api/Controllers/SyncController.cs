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
[Route("api/sync")]
public sealed class SyncController : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };
    private static readonly JsonSerializerOptions SyncJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly ApiDbContext _db;
    private readonly ILiveFeed _live;

    public SyncController(ApiDbContext db, ILiveFeed live)
    {
        _db = db;
        _live = live;
    }

    /// <summary>Caller is not allowed to change this row (creator / scorer only). Returned as 403.</summary>
    private sealed class SyncForbiddenException(string message) : InvalidOperationException(message);

    private sealed class SyncConflictException(string message, string? serverPayloadJson = null) : Exception(message)
    {
        public string? ServerPayloadJson { get; } = serverPayloadJson;
    }

    private string SerializeTrackedSyncPayload(object entity)
    {
        var entry = _db.Entry(entity);
        var properties = entry.Properties
            .Where(property => !property.Metadata.IsShadowProperty()
                               && !string.Equals(property.Metadata.Name, "ImagePath", StringComparison.Ordinal)
                               && !string.Equals(property.Metadata.Name, "ImageBytes", StringComparison.Ordinal))
            .ToDictionary(
                property => JsonNamingPolicy.CamelCase.ConvertName(property.Metadata.Name),
                property => property.CurrentValue);
        return JsonSerializer.Serialize(properties, SyncJsonOptions);
    }

    private string SerializeTeamConflictPayload(Team team)
    {
        var payload = new Dictionary<string, object?>
        {
            ["id"] = team.Id,
            ["name"] = team.Name,
            ["captainPlayerId"] = team.CaptainPlayerId,
            ["isActive"] = team.IsActive,
            ["isDeleted"] = team.IsDeleted,
            ["version"] = team.Version,
            ["createdAtUtc"] = team.CreatedAtUtc,
            ["updatedAtUtc"] = team.UpdatedAtUtc,
            ["playerIds"] = team.TeamPlayers.Select(tp => tp.PlayerId).ToList(),
            ["playingPlayerIds"] = team.TeamPlayers.Where(tp => tp.IsPlaying).Select(tp => tp.PlayerId).ToList()
        };
        return JsonSerializer.Serialize(payload, SyncJsonOptions);
    }

    [HttpGet("entity-types")]
    public ActionResult<IReadOnlyList<string>> EntityTypes()
        => Ok(ApiDbContext.SyncEntityTypeNames);

    [HttpPost]
    public async Task<ActionResult<SyncPushResponse>> Push([FromBody] SyncPushRequest request, CancellationToken ct)
    {
        if (request.IdempotencyKey == Guid.Empty || string.IsNullOrWhiteSpace(request.EntityType))
            return BadRequest(new SyncPushResponse(false, "Invalid sync payload."));

        var isLive = string.Equals(Request.Headers["X-Jpl-Live"].ToString(), "1", StringComparison.Ordinal);

        // Idempotent: same key = already applied.
        var exists = await _db.SyncReceipts.AnyAsync(x => x.IdempotencyKey == request.IdempotencyKey, ct)
            .ConfigureAwait(false);
        if (exists)
        {
            if (isLive)
                await _live.NotifyAfterApplyAsync(request, ct).ConfigureAwait(false);
            return Ok(new SyncPushResponse(true, "Duplicate ignored."));
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);

        try
        {
            switch (request.EntityType)
            {
                case "Player":
                    await ApplyPlayerAsync(request, ct).ConfigureAwait(false);
                    break;
                case PlayerPasswords.SyncEntityType:
                    if (await ApplyPlayerPasswordAsync(request, ct).ConfigureAwait(false) is { } problem)
                        return BadRequest(new SyncPushResponse(false, problem));
                    break;
                case "Team":
                    await ApplyTeamAsync(request, ct).ConfigureAwait(false);
                    break;
                case "Match":
                    await ApplyMatchAsync(request, ct).ConfigureAwait(false);
                    break;
                case "Innings":
                    await ApplyInningsAsync(request, ct).ConfigureAwait(false);
                    break;
                case "Delivery":
                    await ApplyDeliveryAsync(request, ct).ConfigureAwait(false);
                    break;
                case "NetSession":
                    await ApplyNetSessionAsync(request, ct).ConfigureAwait(false);
                    break;
                case "NetDelivery":
                    await ApplyNetDeliveryAsync(request, ct).ConfigureAwait(false);
                    break;
                default:
                    if (!ApiDbContext.SyncEntityTypes.Contains(request.EntityType))
                        return BadRequest(new SyncPushResponse(false, $"Unknown entity type: {request.EntityType}"));
                    await ApplyGenericSyncEntityAsync(request, ct).ConfigureAwait(false);
                    break;
            }
        }
        catch (SyncConflictException ex)
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            return Conflict(new SyncPushResponse(false, ex.Message, ex.ServerPayloadJson));
        }
        catch (SyncForbiddenException ex)
        {
            await tx.RollbackAsync(ct).ConfigureAwait(false);
            return StatusCode(StatusCodes.Status403Forbidden, new SyncPushResponse(false, ex.Message));
        }

        _db.SyncReceipts.Add(new SyncReceipt
        {
            IdempotencyKey = request.IdempotencyKey,
            EntityType = request.EntityType,
            EntityId = request.EntityId
        });

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);

        if (isLive)
            await _live.NotifyAfterApplyAsync(request, ct).ConfigureAwait(false);

        return Ok(new SyncPushResponse(true, "Applied."));
    }

    /// <summary>
    /// Pulls a stable, resumable page from this league database. The first request
    /// fixes ThroughSequence; subsequent requests must pass that same watermark.
    /// </summary>
    [HttpGet("changes")]
    public async Task<ActionResult<SyncChangesPageDto>> Changes(
        [FromQuery] long afterSequence = 0,
        [FromQuery] long? throughSequence = null,
        [FromQuery] int take = 200,
        CancellationToken ct = default)
    {
        if (afterSequence < 0 || throughSequence is < 0 || (throughSequence is long through && through < afterSequence))
            return BadRequest("Invalid sync cursor.");

        take = Math.Clamp(take, 1, 500);
        try
        {
            // Materialize SyncChange rows first — EF cannot reliably project into SyncChangeDto
            // records on SQL Server (was returning empty HTTP 500 and breaking client Sync).
            var watermark = throughSequence
                            ?? await _db.SyncChanges.AsNoTracking()
                                .Select(x => (long?)x.Sequence)
                                .MaxAsync(ct)
                                .ConfigureAwait(false)
                            ?? 0;

            var entities = await _db.SyncChanges.AsNoTracking()
                .Where(x => x.Sequence > afterSequence && x.Sequence <= watermark)
                .OrderBy(x => x.Sequence)
                .Take(take)
                .ToListAsync(ct)
                .ConfigureAwait(false);

            var rows = entities.Select(x => new SyncChangeDto(
                x.Sequence,
                x.EntityType,
                x.EntityKey,
                x.Operation,
                x.EntityVersion,
                x.ChangedAtUtc,
                x.PayloadJson)).ToList();

            var next = rows.Count == 0 ? afterSequence : rows[^1].Sequence;
            var hasMore = rows.Count > 0 && await _db.SyncChanges.AsNoTracking()
                .AnyAsync(x => x.Sequence > next && x.Sequence <= watermark, ct)
                .ConfigureAwait(false);

            return Ok(new SyncChangesPageDto(afterSequence, watermark, next, hasMore, rows));
        }
        catch (Exception ex)
        {
            return StatusCode(StatusCodes.Status500InternalServerError,
                $"Sync changes failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Paged initial snapshot. The client captures a change-feed watermark first;
    /// after the snapshot it pulls every change above that watermark, so writes
    /// racing the snapshot converge without gaps.
    /// </summary>
    [HttpGet("snapshot")]
    public async Task<ActionResult<SyncSnapshotPageDto>> Snapshot(
        [FromQuery] string entityType,
        [FromQuery] string? cursor = null,
        [FromQuery] int take = 200,
        CancellationToken ct = default)
    {
        if (!ApiDbContext.SyncEntityTypes.Contains(entityType))
            return BadRequest("Invalid snapshot request.");

        take = Math.Clamp(take, 1, 500);
        var entityMetadata = _db.Model.GetEntityTypes()
            .FirstOrDefault(x => string.Equals(x.ClrType.Name, entityType, StringComparison.Ordinal));
        if (entityMetadata is null)
            return BadRequest($"Entity type is unavailable: {entityType}.");

        var setMethod = typeof(DbContext).GetMethods()
            .Single(x => x.Name == nameof(DbContext.Set)
                         && x.IsGenericMethodDefinition
                         && x.GetParameters().Length == 0);
        var source = (IQueryable)setMethod.MakeGenericMethod(entityMetadata.ClrType)
            .Invoke(_db, null)!;
        if (entityMetadata.FindProperty("IsDeleted") is not null)
        {
            var ignoreFilters = typeof(EntityFrameworkQueryableExtensions).GetMethods()
                .Single(x => x.Name == nameof(EntityFrameworkQueryableExtensions.IgnoreQueryFilters)
                             && x.IsGenericMethodDefinition
                             && x.GetParameters().Length == 1);
            source = (IQueryable)ignoreFilters.MakeGenericMethod(entityMetadata.ClrType)
                .Invoke(null, new object[] { source })!;
        }

        Expression orderedExpression = source.Expression;
        var keyProperties = entityMetadata.FindPrimaryKey()?.Properties;
        if (keyProperties is null || keyProperties.Count == 0)
            return BadRequest($"Entity has no key: {entityType}.");

        var parameter = Expression.Parameter(entityMetadata.ClrType, "entity");
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            Dictionary<string, JsonElement>? cursorValues;
            try
            {
                var cursorJson = Encoding.UTF8.GetString(FromBase64Url(cursor));
                cursorValues = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(cursorJson, SyncJsonOptions);
            }
            catch (Exception ex) when (ex is FormatException or JsonException)
            {
                return BadRequest("Invalid snapshot cursor.");
            }

            if (cursorValues is null)
                return BadRequest("Invalid snapshot cursor.");

            Expression? after = null;
            Expression? equalPrefix = null;
            foreach (var key in keyProperties)
            {
                var jsonName = JsonNamingPolicy.CamelCase.ConvertName(key.Name);
                if (!cursorValues.TryGetValue(jsonName, out var jsonValue))
                    return BadRequest($"Snapshot cursor is missing '{jsonName}'.");
                var value = JsonSerializer.Deserialize(jsonValue.GetRawText(), key.ClrType, SyncJsonOptions);
                if (value is null)
                    return BadRequest("Snapshot cursor has a null key.");

                var property = Expression.Property(parameter, key.Name);
                var constant = Expression.Constant(value, key.ClrType);
                var greater = BuildKeyGreaterThan(property, constant, key.ClrType);
                var branch = equalPrefix is null ? greater : Expression.AndAlso(equalPrefix, greater);
                after = after is null ? branch : Expression.OrElse(after, branch);
                var equal = Expression.Equal(property, constant);
                equalPrefix = equalPrefix is null ? equal : Expression.AndAlso(equalPrefix, equal);
            }

            if (after is not null)
            {
                var predicate = Expression.Lambda(after, parameter);
                var filtered = Expression.Call(
                    typeof(Queryable), nameof(Queryable.Where), new[] { entityMetadata.ClrType },
                    orderedExpression, Expression.Quote(predicate));
                orderedExpression = filtered;
            }
        }

        for (var i = 0; i < keyProperties.Count; i++)
        {
            var key = keyProperties[i];
            var property = Expression.Property(parameter, key.Name);
            var selector = Expression.Lambda(property, parameter);
            orderedExpression = Expression.Call(
                typeof(Queryable),
                i == 0 ? nameof(Queryable.OrderBy) : nameof(Queryable.ThenBy),
                new[] { entityMetadata.ClrType, key.ClrType },
                orderedExpression,
                Expression.Quote(selector));
        }

        orderedExpression = Expression.Call(
            typeof(Queryable), nameof(Queryable.Take), new[] { entityMetadata.ClrType },
            orderedExpression, Expression.Constant(take + 1));

        var pageQuery = source.Provider.CreateQuery(orderedExpression);
        var entities = await ToObjectListAsync(pageQuery, entityMetadata.ClrType, ct).ConfigureAwait(false);
        var hasMore = entities.Count > take;
        if (hasMore)
            entities.RemoveAt(entities.Count - 1);

        var rows = entities.Select(entity =>
        {
            var entry = _db.Entry(entity);
            var properties = entry.Properties
                .Where(property => !property.Metadata.IsShadowProperty())
                .ToDictionary(
                    property => JsonNamingPolicy.CamelCase.ConvertName(property.Metadata.Name),
                    property => property.CurrentValue);
            var keys = keyProperties.ToDictionary(
                property => JsonNamingPolicy.CamelCase.ConvertName(property.Name),
                property => entry.Property(property.Name).CurrentValue);
            var deleted = entityMetadata.FindProperty("IsDeleted") is not null
                          && entry.Property("IsDeleted").CurrentValue is true;
            properties.Remove("imagePath");

            return new SyncSnapshotRowDto(
                entityType,
                JsonSerializer.Serialize(keys, SyncJsonOptions),
                deleted ? "Delete" : "Upsert",
                JsonSerializer.Serialize(properties, SyncJsonOptions));
        }).ToList();

        var nextCursor = hasMore && entities.Count > 0
            ? EncodeSnapshotCursor(keyProperties.ToDictionary(
                property => JsonNamingPolicy.CamelCase.ConvertName(property.Name),
                property => _db.Entry(entities[^1]).Property(property.Name).CurrentValue))
            : null;

        return Ok(new SyncSnapshotPageDto(entityType, cursor, nextCursor, hasMore, rows));
    }

    private static Expression BuildKeyGreaterThan(Expression left, Expression right, Type keyType)
    {
        if (keyType == typeof(Guid))
        {
            var compare = typeof(Guid).GetMethod(nameof(Guid.CompareTo), new[] { typeof(Guid) })!;
            return Expression.GreaterThan(Expression.Call(left, compare, right), Expression.Constant(0));
        }

        if (keyType == typeof(string))
        {
            var compare = typeof(string).GetMethod(nameof(string.Compare), new[] { typeof(string), typeof(string) })!;
            return Expression.GreaterThan(Expression.Call(compare, left, right), Expression.Constant(0));
        }

        if (keyType.IsEnum)
        {
            var underlying = Enum.GetUnderlyingType(keyType);
            return Expression.GreaterThan(Expression.Convert(left, underlying), Expression.Convert(right, underlying));
        }

        try
        {
            return Expression.GreaterThan(left, right);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"Unsupported snapshot key type '{keyType.Name}'.", ex);
        }
    }

    private static string EncodeSnapshotCursor(object keyValues)
        => ToBase64Url(JsonSerializer.SerializeToUtf8Bytes(keyValues, SyncJsonOptions));

    private static string ToBase64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string value)
    {
        var base64 = value.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + ((4 - base64.Length % 4) % 4), '=');
        return Convert.FromBase64String(base64);
    }

    private static async Task<List<object>> ToObjectListAsync(
        IQueryable query,
        Type entityType,
        CancellationToken ct)
    {
        var toList = typeof(EntityFrameworkQueryableExtensions).GetMethods()
            .Single(method => method.Name == nameof(EntityFrameworkQueryableExtensions.ToListAsync)
                              && method.IsGenericMethodDefinition
                              && method.GetParameters().Length == 2);
        var task = (Task)toList.MakeGenericMethod(entityType)
            .Invoke(null, new object[] { query, ct })!;
        await task.ConfigureAwait(false);
        var result = (IEnumerable)task.GetType().GetProperty("Result")!.GetValue(task)!;
        return result.Cast<object>().ToList();
    }

    private static readonly MethodInfo FindApiEntityAsyncMethod = typeof(SyncController)
        .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
        .Single(method => method.Name == nameof(FindApiEntityAsync)
            && method.IsGenericMethodDefinition && method.GetParameters().Length == 3);

    private async Task ApplyGenericSyncEntityAsync(SyncPushRequest request, CancellationToken ct)
    {
        var clrType = typeof(Player).Assembly.GetType($"JPL.Api.Models.{request.EntityType}", throwOnError: false)
                      ?? throw new InvalidOperationException($"Unknown sync entity type '{request.EntityType}'.");
        var metadata = _db.Model.FindEntityType(clrType)
                       ?? throw new InvalidOperationException($"Entity is not mapped: {request.EntityType}.");
        var keys = metadata.FindPrimaryKey()?.Properties
                   ?? throw new InvalidOperationException($"Entity has no primary key: {request.EntityType}.");
        using var payloadDocument = JsonDocument.Parse(request.PayloadJson);
        var keyValues = new object?[keys.Count];
        for (var i = 0; i < keys.Count; i++)
        {
            if (!TryGetJsonProperty(payloadDocument.RootElement,
                    JsonNamingPolicy.CamelCase.ConvertName(keys[i].Name), out var keyValue))
                throw new InvalidOperationException($"Sync payload is missing key '{keys[i].Name}'.");
            keyValues[i] = ConvertSyncJsonValue(keyValue, keys[i].ClrType);
        }

        var entity = JsonSerializer.Deserialize(request.PayloadJson, clrType, SyncJsonOptions)
                     ?? throw new InvalidOperationException($"Invalid {request.EntityType} sync payload.");
        var existing = await FindApiEntityAsync(_db, clrType, keyValues, ct).ConfigureAwait(false);
        var isDelete = string.Equals(request.Operation, "Delete", StringComparison.OrdinalIgnoreCase);
        if (existing is null)
        {
            if (isDelete)
                return;
            // New participant / contribution rows still belong to the parent's creator.
            await EnsureCreatorOnlyAsync(request.EntityType, null, entity, false, ct).ConfigureAwait(false);
            // Ownership comes from the signed-in caller, never from the payload.
            if (metadata.FindProperty(OwnerProperty)?.ClrType == typeof(Guid)
                && HttpContext.Items["JplUserId"] is Guid callerId)
                _db.Entry(entity).Property(OwnerProperty).CurrentValue = callerId;
            _db.Add(entity);
            return;
        }

        var softDelete = metadata.FindProperty("IsDeleted")?.ClrType == typeof(bool);
        var alreadyDeleted = softDelete && _db.Entry(existing).Property("IsDeleted").CurrentValue is true;
        // Deleted on the server (or by another admin): the delete wins over any later edit.
        if (alreadyDeleted)
            return;
        if (!isDelete && SyncPayloadMatches(_db, metadata, existing, request.PayloadJson))
            return; // Safe replay after the server accepted a write but the client missed its response.

        await EnsureCreatorOnlyAsync(request.EntityType, existing, entity, isDelete, ct).ConfigureAwait(false);

        var versionProperty = metadata.FindProperty("Version");
        long? incomingVersion = versionProperty is null
            ? null
            : Convert.ToInt64(_db.Entry(entity).Property("Version").CurrentValue ?? 0);

        if (isDelete)
        {
            if (softDelete)
                _db.Entry(existing).Property("IsDeleted").CurrentValue = true;
            else
                _db.Remove(existing);
            if (softDelete && versionProperty is not null)
                _db.Entry(existing).Property("Version").CurrentValue =
                    SyncMerge.NextVersion(Convert.ToInt64(_db.Entry(existing).Property("Version").CurrentValue ?? 0),
                        incomingVersion ?? 0, applied: true);
            return;
        }

        // Field-level merge: only the fields this device actually changed (payload vs. the
        // copy it edited) are written. Changes other admins made to other fields stay; when
        // both changed the same field, the change being synced now wins. No conflict cards.
        using var payloadProperties = JsonDocument.Parse(request.PayloadJson);
        using var baseDocument = SyncMerge.ParseBase(request.BasePayloadJson);
        var baseRoot = baseDocument?.RootElement;
        var applied = false;
        var timestamps = new List<(string Name, object? Value)>();
        foreach (var property in metadata.GetProperties())
        {
            if (property.IsShadowProperty() || property.Name == "LeagueId" || property.Name == "ImagePath"
                || property.Name == OwnerProperty || property.IsPrimaryKey() || property.Name == "Version")
                continue;
            var jsonName = JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            if (!SyncMerge.DeviceChanged(payloadProperties.RootElement, baseRoot, jsonName, out var value))
                continue;
            var next = ConvertSyncJsonValue(value, property.ClrType);
            if (SyncMerge.IsMetadataTimestamp(property.Name))
            {
                timestamps.Add((property.Name, next));
                continue;
            }
            var entry = _db.Entry(existing).Property(property.Name);
            if (!Equals(entry.CurrentValue, next))
            {
                entry.CurrentValue = next;
                applied = true;
            }
        }

        var versionMoved = false;
        if (versionProperty is not null)
        {
            var current = Convert.ToInt64(_db.Entry(existing).Property("Version").CurrentValue ?? 0);
            var nextVersion = SyncMerge.NextVersion(current, incomingVersion ?? 0, applied);
            versionMoved = nextVersion != current;
            _db.Entry(existing).Property("Version").CurrentValue = nextVersion;
        }

        // Timestamps alone are not a change worth publishing.
        if (applied || versionMoved)
            foreach (var (name, value) in timestamps)
                _db.Entry(existing).Property(name).CurrentValue = value;
    }

    /// <summary>Who created a row (bookings, expenses). Set by the server, not by sync payloads.</summary>
    private const string OwnerProperty = "CreatedByUserId";

    /// <summary>
    /// Venue bookings and expenses (with their participants / contributions) may only be
    /// changed or deleted by the admin who created them. Auctions: only the creator may
    /// delete, and nobody may rewrite the creator; other updates stay open so drafting
    /// operators can make picks.
    /// </summary>
    private async Task EnsureCreatorOnlyAsync(
        string entityType, object? existing, object incoming, bool isDelete, CancellationToken ct)
    {
        if (!TryGetSyncCaller(out var callerId))
            return;

        Guid? ownerId = null;
        string what;
        switch (entityType)
        {
            case nameof(VenueBooking):
                if (existing is not VenueBooking booking) return;
                ownerId = booking.CreatedByUserId;
                what = "venue booking";
                break;
            case nameof(Expense):
                if (existing is not Expense expense) return;
                ownerId = expense.CreatedByUserId;
                what = "expense";
                break;
            case nameof(VenueBookingParticipant):
            {
                var bookingId = ((existing ?? incoming) as VenueBookingParticipant)?.VenueBookingId;
                if (bookingId is null) return;
                ownerId = await _db.VenueBookings.AsNoTracking().Where(b => b.Id == bookingId)
                    .Select(b => (Guid?)b.CreatedByUserId).FirstOrDefaultAsync(ct).ConfigureAwait(false);
                what = "venue booking";
                break;
            }
            case nameof(ExpenseContribution):
            {
                var expenseId = ((existing ?? incoming) as ExpenseContribution)?.ExpenseId;
                if (expenseId is null) return;
                ownerId = await _db.Expenses.AsNoTracking().Where(e => e.Id == expenseId)
                    .Select(e => (Guid?)e.CreatedByUserId).FirstOrDefaultAsync(ct).ConfigureAwait(false);
                what = "expense";
                break;
            }
            case nameof(Auction):
            {
                if (existing is not Auction auction) return;
                var creator = AuctionNotes.CreatorId(auction.Notes);
                if (creator is null) return;
                if (isDelete && creator != callerId)
                    throw new SyncForbiddenException("Only the admin who created this Auction/Drafting can delete it.");
                if (!isDelete && incoming is Auction next
                    && AuctionNotes.CreatorId(next.Notes) is Guid nextCreator && nextCreator != creator)
                    throw new SyncForbiddenException("The creator of an Auction/Drafting cannot be changed.");
                return;
            }
            default:
                return;
        }

        if (ownerId is Guid owner && owner != Guid.Empty && owner != callerId)
            throw new SyncForbiddenException(
                $"Only the admin who created this {what} can {(isDelete ? "delete" : "edit")} it.");
    }

    private static async Task<object?> FindApiEntityAsync(
        ApiDbContext db, Type clrType, object?[] keyValues, CancellationToken ct)
    {
        var method = FindApiEntityAsyncMethod.MakeGenericMethod(clrType);
        var task = (Task<object?>)method.Invoke(null, new object[] { db, keyValues, ct })!;
        return await task.ConfigureAwait(false);
    }

    private static async Task<object?> FindApiEntityAsync<TEntity>(
        ApiDbContext db, object?[] keyValues, CancellationToken ct)
        where TEntity : class
        => await db.Set<TEntity>().FindAsync(keyValues, ct).ConfigureAwait(false);

    private static bool SyncPayloadMatches(
        ApiDbContext db, Microsoft.EntityFrameworkCore.Metadata.IEntityType metadata,
        object entity, string json)
    {
        using var document = JsonDocument.Parse(json);
        var entry = db.Entry(entity);
        foreach (var property in metadata.GetProperties())
        {
            if (property.IsShadowProperty() || property.Name == "LeagueId" || property.Name == "ImagePath")
                continue;
            if (!TryGetJsonProperty(document.RootElement,
                    JsonNamingPolicy.CamelCase.ConvertName(property.Name), out var value))
                continue;
            var incoming = ConvertSyncJsonValue(value, property.ClrType);
            if (!Equals(entry.Property(property.Name).CurrentValue, incoming))
                return false;
        }
        return true;
    }

    private static object? ConvertSyncJsonValue(JsonElement value, Type targetType)
    {
        var actualType = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (value.ValueKind == JsonValueKind.Null)
            return null;
        if (actualType.IsEnum)
            return Enum.ToObject(actualType, value.GetInt32());
        return JsonSerializer.Deserialize(value.GetRawText(), actualType, SyncJsonOptions);
    }

    private static bool TryGetJsonProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    /// <summary>
    /// The League Admin sets a player's website password. The device sends only its hash, and nothing
    /// is written to the change feed, so it never reaches another device.
    /// </summary>
    private async Task<string?> ApplyPlayerPasswordAsync(SyncPushRequest request, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(request.PayloadJson);
        var hash = payload.RootElement.TryGetProperty("passwordHash", out var value) ? value.GetString() : null;
        if (!PlayerPasswords.IsWellFormedHash(hash))
            return "Invalid player password.";
        var player = await _db.Players.AsNoTracking().Where(p => p.Id == request.EntityId)
            .Select(p => new { p.IsDeleted }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (player is null)
            return "The player is not on the server yet.";
        if (player.IsDeleted)
            return null;
        var login = await _db.PlayerLogins.FirstOrDefaultAsync(l => l.PlayerId == request.EntityId, ct).ConfigureAwait(false);
        if (login is null)
            _db.PlayerLogins.Add(login = new PlayerLogin { PlayerId = request.EntityId });
        login.PasswordHash = hash!;
        login.UpdatedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return null;
    }

    private async Task ApplyPlayerAsync(SyncPushRequest request, CancellationToken ct)
    {
        var dto = JsonSerializer.Deserialize<PlayerDto>(request.PayloadJson, JsonOptions)
                  ?? throw new InvalidOperationException("Invalid player payload.");
        if (string.Equals(request.Operation, "Delete", StringComparison.OrdinalIgnoreCase))
        {
            var player = await _db.Players.FirstOrDefaultAsync(p => p.Id == request.EntityId, ct).ConfigureAwait(false);
            if (player is null || player.IsDeleted)
                return;
            // A delete always wins: other admins' edits of a player being deleted are dropped.
            player.IsDeleted = true;
            player.UpdatedAtUtc = dto.UpdatedAtUtc;
            player.Version = SyncMerge.NextVersion(player.Version, dto.Version, applied: true);
            await DetachDeletedPlayerAsync(player.Id, ct).ConfigureAwait(false);
            return;
        }

        var existing = await _db.Players.FirstOrDefaultAsync(p => p.Id == dto.Id, ct).ConfigureAwait(false);
        if (existing is null)
        {
            _db.Players.Add(new Player
            {
                Id = dto.Id,
                FullName = dto.FullName,
                IsActive = dto.IsActive,
                NickName = dto.NickName,
                PlayingRole = dto.PlayingRole,
                BattingStyle = dto.BattingStyle,
                BowlingStyle = dto.BowlingStyle,
                Bio = dto.Bio,
                Version = dto.Version,
                UpdatedAtUtc = dto.UpdatedAtUtc,
                IsDeleted = dto.IsDeleted,
                CreatedAtUtc = DateTime.Now
            });
            return;
        }

        // Deleted elsewhere: the delete wins; this device learns it on the pull.
        if (existing.IsDeleted)
            return;

        // Field-level merge (see ApplyGenericSyncEntityAsync): only fields this device changed.
        using var payload = JsonDocument.Parse(request.PayloadJson);
        using var baseDocument = SyncMerge.ParseBase(request.BasePayloadJson);
        var root = payload.RootElement;
        var baseRoot = baseDocument?.RootElement;
        var applied = false;
        void Merge<T>(string jsonName, T incoming, Func<T> get, Action<T> set)
        {
            if (!SyncMerge.DeviceChanged(root, baseRoot, jsonName, out _))
                return;
            if (EqualityComparer<T>.Default.Equals(get(), incoming))
                return;
            set(incoming);
            applied = true;
        }

        Merge("fullName", dto.FullName, () => existing.FullName, v => existing.FullName = v);
        Merge("isActive", dto.IsActive, () => existing.IsActive, v => existing.IsActive = v);
        Merge("nickName", dto.NickName, () => existing.NickName, v => existing.NickName = v);
        Merge("playingRole", dto.PlayingRole, () => existing.PlayingRole, v => existing.PlayingRole = v);
        Merge("battingStyle", dto.BattingStyle, () => existing.BattingStyle, v => existing.BattingStyle = v);
        Merge("bowlingStyle", dto.BowlingStyle, () => existing.BowlingStyle, v => existing.BowlingStyle = v);
        Merge("bio", dto.Bio, () => existing.Bio, v => existing.Bio = v);

        var nextVersion = SyncMerge.NextVersion(existing.Version, dto.Version, applied);
        if (!applied && nextVersion == existing.Version)
            return; // Nothing new (replay, or the same values are already on the server).
        existing.Version = nextVersion;
        existing.UpdatedAtUtc = dto.UpdatedAtUtc;
        if (dto.IsDeleted)
        {
            existing.IsDeleted = true;
            await DetachDeletedPlayerAsync(existing.Id, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Same clean-up the device does when it deletes a player: drop squad links and captain
    /// pointers so other admins' devices receive them on their next pull.
    /// </summary>
    private async Task DetachDeletedPlayerAsync(Guid playerId, CancellationToken ct)
    {
        var links = await _db.TeamPlayers.Where(tp => tp.PlayerId == playerId).ToListAsync(ct).ConfigureAwait(false);
        if (links.Count > 0)
            _db.TeamPlayers.RemoveRange(links);
        var captained = await _db.Teams.Where(t => t.CaptainPlayerId == playerId).ToListAsync(ct).ConfigureAwait(false);
        foreach (var team in captained)
        {
            team.CaptainPlayerId = null;
            team.Version++;
            team.UpdatedAtUtc = DateTime.Now;
        }
    }

    private async Task ApplyTeamAsync(SyncPushRequest request, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(request.PayloadJson);
        var root = doc.RootElement;
        var id = root.TryGetProperty("id", out var idValue) && idValue.TryGetGuid(out var parsedId)
            ? parsedId
            : request.EntityId;
        var version = root.TryGetProperty("version", out var versionValue) && versionValue.TryGetInt64(out var parsedVersion)
            ? parsedVersion
            : 1L;
        var updated = root.TryGetProperty("updatedAtUtc", out var updatedValue) && updatedValue.TryGetDateTime(out var parsedUpdated)
            ? parsedUpdated
            : DateTime.UtcNow;
        if (string.Equals(request.Operation, "Delete", StringComparison.OrdinalIgnoreCase))
        {
            var team = await _db.Teams.Include(t => t.TeamPlayers)
                .FirstOrDefaultAsync(t => t.Id == id, ct)
                .ConfigureAwait(false);
            if (team is null || team.IsDeleted) return;
            // A delete always wins over other admins' edits of the same team.
            team.IsDeleted = true;
            team.CaptainPlayerId = null;
            team.UpdatedAtUtc = updated;
            team.Version = SyncMerge.NextVersion(team.Version, version, applied: true);
            return;
        }

        var name = root.GetProperty("name").GetString() ?? string.Empty;
        Guid? captainId = root.TryGetProperty("captainPlayerId", out var c) && c.ValueKind != JsonValueKind.Null ? c.GetGuid() : null;
        var isDeleted = root.TryGetProperty("isDeleted", out var d) && d.GetBoolean();
        var isActive = !root.TryGetProperty("isActive", out var ia) || ia.ValueKind == JsonValueKind.Null || ia.GetBoolean();
        var playerIds = new List<Guid>();
        if (root.TryGetProperty("playerIds", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
                playerIds.Add(item.GetGuid());
        }

        List<Guid>? playingIds = null;
        if (root.TryGetProperty("playingPlayerIds", out var playingArr) && playingArr.ValueKind == JsonValueKind.Array)
        {
            playingIds = new List<Guid>();
            foreach (var item in playingArr.EnumerateArray())
                playingIds.Add(item.GetGuid());
        }

        playerIds = TeamRoster.Distinct(playerIds);
        if (!TeamRoster.TryResolvePlaying(playerIds, playingIds, out var playingSet, out _))
            playingSet = playerIds.ToHashSet();

        var existing = await _db.Teams.Include(t => t.TeamPlayers)
            .FirstOrDefaultAsync(t => t.Id == id, ct)
            .ConfigureAwait(false);

        if (existing is null)
        {
            var team = new Team
            {
                Id = id,
                Name = name,
                CaptainPlayerId = captainId,
                IsActive = isActive,
                Version = version,
                UpdatedAtUtc = updated,
                IsDeleted = isDeleted,
                CreatedAtUtc = DateTime.Now
            };
            _db.Teams.Add(team);
            foreach (var pid in playerIds)
            {
                _db.TeamPlayers.Add(new TeamPlayer
                {
                    TeamId = id,
                    PlayerId = pid,
                    IsPlaying = playingSet.Contains(pid)
                });
            }
            return;
        }

        // Deleted elsewhere: the delete wins; this device learns it on the pull.
        if (existing.IsDeleted)
            return;

        // Field-level merge: only what this device changed. A payload without a roster
        // (e.g. "captain cleared because the player was deleted") leaves the roster alone.
        using var baseDocument = SyncMerge.ParseBase(request.BasePayloadJson);
        var baseRoot = baseDocument?.RootElement;
        var applied = false;
        if (SyncMerge.DeviceChanged(root, baseRoot, "name", out _) && existing.Name != name)
        {
            existing.Name = name;
            applied = true;
        }
        if (SyncMerge.DeviceChanged(root, baseRoot, "captainPlayerId", out _) && existing.CaptainPlayerId != captainId)
        {
            existing.CaptainPlayerId = captainId;
            applied = true;
        }
        if (SyncMerge.DeviceChanged(root, baseRoot, "isActive", out _) && existing.IsActive != isActive)
        {
            existing.IsActive = isActive;
            applied = true;
        }

        var rosterChanged = SyncMerge.DeviceChanged(root, baseRoot, "playerIds", out _);
        var playingChanged = SyncMerge.DeviceChanged(root, baseRoot, "playingPlayerIds", out _);
        if (rosterChanged || playingChanged)
        {
            var currentRoster = existing.TeamPlayers.Select(tp => tp.PlayerId).ToList();
            var currentPlaying = existing.TeamPlayers.Where(tp => tp.IsPlaying).Select(tp => tp.PlayerId).ToList();
            var desiredRoster = rosterChanged ? playerIds : currentRoster;
            var desiredPlayingIds = playingChanged ? playingIds : currentPlaying.Where(desiredRoster.Contains).ToList();
            if (!TeamRoster.TryResolvePlaying(desiredRoster, desiredPlayingIds, out var desiredPlaying, out _))
                desiredPlaying = desiredRoster.ToHashSet();

            var desired = desiredRoster.ToHashSet();
            var rosterDiffers = !currentRoster.ToHashSet().SetEquals(desired)
                || !currentPlaying.ToHashSet().SetEquals(desiredPlaying);
            if (rosterDiffers)
            {
                applied = true;
                foreach (var remove in existing.TeamPlayers.Where(tp => !desired.Contains(tp.PlayerId)).ToList())
                    _db.TeamPlayers.Remove(remove);

                foreach (var tp in existing.TeamPlayers.Where(tp => desired.Contains(tp.PlayerId)))
                    tp.IsPlaying = desiredPlaying.Contains(tp.PlayerId);

                var have = currentRoster.ToHashSet();
                foreach (var add in desired.Where(pid => !have.Contains(pid)))
                    _db.TeamPlayers.Add(new TeamPlayer
                    {
                        TeamId = id,
                        PlayerId = add,
                        IsPlaying = desiredPlaying.Contains(add)
                    });
            }
        }

        var nextVersion = SyncMerge.NextVersion(existing.Version, version, applied);
        if (!applied && nextVersion == existing.Version && !isDeleted)
            return; // Nothing new (replay, or the same values are already on the server).
        existing.Version = nextVersion;
        existing.UpdatedAtUtc = updated;
        if (isDeleted)
        {
            existing.IsDeleted = true;
            existing.CaptainPlayerId = null;
        }
    }

    private async Task ApplyMatchAsync(SyncPushRequest request, CancellationToken ct)
    {
        if (string.Equals(request.Operation, "Delete", StringComparison.OrdinalIgnoreCase))
        {
            var match = await _db.Matches.FirstOrDefaultAsync(m => m.Id == request.EntityId, ct).ConfigureAwait(false);
            if (match is not null)
            {
                if (match.StartedByUserId is Guid deleteOwner
                    && TryGetSyncCaller(out var deleteCaller)
                    && deleteOwner != deleteCaller)
                    throw new SyncForbiddenException("Only the admin who started this match can delete it.");
                match.IsDeleted = true;
                match.UpdatedAtUtc = DateTime.Now;
                match.Version++;
            }
            return;
        }

        var dto = JsonSerializer.Deserialize<Match>(request.PayloadJson, JsonOptions)
                  ?? throw new InvalidOperationException("Invalid match payload.");

        // Match Ids are client-generated Guids — phone A and phone B never collide.
        var existing = await _db.Matches.FirstOrDefaultAsync(m => m.Id == dto.Id, ct).ConfigureAwait(false);
        if (existing is null)
        {
            dto.Innings = new List<Innings>();
            if (TryGetSyncCaller(out var creatorId))
            {
                dto.StartedByUserId ??= creatorId;
                if (dto.StartedByUserId != creatorId)
                    throw new SyncForbiddenException("Only the signed-in admin can publish a new match.");
            }
            await EnsureMatchFormatAsync(dto, ct).ConfigureAwait(false);
            _db.Matches.Add(dto);
            if (dto.TournamentFixtureId is Guid newFixtureId)
            {
                var fixture = await _db.TournamentFixtures.FirstOrDefaultAsync(f => f.Id == newFixtureId, ct)
                    .ConfigureAwait(false);
                if (fixture is not null)
                    fixture.MatchId = dto.Id;
            }
            if (dto.SeriesFixtureId is Guid newSeriesFixtureId)
            {
                var seriesFixture = await _db.SeriesFixtures.FirstOrDefaultAsync(f => f.Id == newSeriesFixtureId, ct)
                    .ConfigureAwait(false);
                if (seriesFixture is not null)
                    seriesFixture.MatchId = dto.Id;
            }
            return;
        }

        if (dto.Version < existing.Version)
            return;

        if (existing.StartedByUserId is Guid ownerId
            && TryGetSyncCaller(out var callerId)
            && ownerId != callerId)
            throw new SyncForbiddenException("Only the admin who started this match can update it.");

        if (existing.StartedOnDeviceId is Guid deviceId
            && dto.StartedOnDeviceId is Guid incomingDevice
            && incomingDevice != deviceId)
        {
            // Reinstalling the app mints a new device id, so the original scorer would be
            // locked out of a match they are still scoring. The owning admin may take the
            // match over onto the calling device while it is unfinished.
            var callerOwnsMatch = existing.StartedByUserId is Guid reclaimOwner
                                  && TryGetSyncCaller(out var reclaimCaller)
                                  && reclaimOwner == reclaimCaller;
            var unfinished = existing.Status is MatchStatus.Setup or MatchStatus.InProgress;
            if (!callerOwnsMatch || !unfinished)
                throw new SyncForbiddenException("This match can only be updated from the device that started it.");
            existing.StartedOnDeviceId = incomingDevice;
        }

        existing.Title = dto.Title;
        existing.TeamAId = dto.TeamAId;
        existing.TeamBId = dto.TeamBId;
        existing.TeamACaptainId = dto.TeamACaptainId;
        existing.TeamBCaptainId = dto.TeamBCaptainId;
        existing.OversLimit = dto.OversLimit;
        existing.OversMode = dto.OversMode;
        existing.Format = dto.Format;
        existing.FormatId = dto.FormatId;
        await EnsureMatchFormatAsync(existing, ct).ConfigureAwait(false);
        existing.MatchDateUtc = dto.MatchDateUtc;
        existing.Venue = dto.Venue;
        existing.Status = dto.Status;
        existing.TossWinnerTeamId = dto.TossWinnerTeamId;
        existing.TossWinnerBatsFirst = dto.TossWinnerBatsFirst;
        existing.LastBatsmanCanBatAsSingleWicket = dto.LastBatsmanCanBatAsSingleWicket;
        existing.BowlerMaxOvers = dto.BowlerMaxOvers;
        existing.PlayerOfTheMatchPlayerId = dto.PlayerOfTheMatchPlayerId;
        existing.TournamentId = dto.TournamentId;
        existing.TournamentFixtureId = dto.TournamentFixtureId;
        existing.SeriesId = dto.SeriesId;
        existing.SeriesFixtureId = dto.SeriesFixtureId;
        existing.Version = dto.Version;
        existing.UpdatedAtUtc = dto.UpdatedAtUtc;
        existing.IsDeleted = dto.IsDeleted;
        if (!string.IsNullOrWhiteSpace(dto.SquadRosterJson))
            existing.SquadRosterJson = dto.SquadRosterJson;
        if (HasJsonProperty(request.PayloadJson, "liveStreamUrl"))
            existing.LiveStreamUrl = dto.LiveStreamUrl;
        if (HasJsonProperty(request.PayloadJson, "isLiveTelecast"))
            existing.IsLiveTelecast = dto.IsLiveTelecast;
        existing.StartedByUserId ??= dto.StartedByUserId;
        existing.StartedOnDeviceId ??= dto.StartedOnDeviceId;

        if (dto.TournamentFixtureId is Guid fixtureId && dto.Status == MatchStatus.Completed)
        {
            var fixture = await _db.TournamentFixtures.FirstOrDefaultAsync(f => f.Id == fixtureId, ct)
                .ConfigureAwait(false);
            if (fixture is not null && fixture.MatchId != dto.Id)
                fixture.MatchId = dto.Id;
        }

        if (dto.SeriesFixtureId is Guid seriesFixtureId && dto.Status == MatchStatus.Completed)
        {
            var seriesFixture = await _db.SeriesFixtures.FirstOrDefaultAsync(f => f.Id == seriesFixtureId, ct)
                .ConfigureAwait(false);
            if (seriesFixture is not null && seriesFixture.MatchId != dto.Id)
                seriesFixture.MatchId = dto.Id;
        }
    }

    private static bool HasJsonProperty(string json, string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch
        {
            /* ignore */
        }

        return false;
    }

    private async Task EnsureMatchFormatAsync(Match match, CancellationToken ct)
    {
        if (match.FormatId is Guid id && id != Guid.Empty
            && await _db.Formats.AnyAsync(f => f.Id == id, ct).ConfigureAwait(false))
            return;

        match.FormatId = await FormatCatalog.EnsureAsync(
            _db, match.Format, match.OversMode, match.OversLimit, ct).ConfigureAwait(false);
    }

    private bool TryGetSyncCaller(out Guid userId)
    {
        userId = Guid.Empty;
        if (HttpContext.Items.TryGetValue("JplUserId", out var idObj) && idObj is Guid g && g != Guid.Empty)
        {
            userId = g;
            return true;
        }

        var idText = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(idText, out userId) && userId != Guid.Empty;
    }

    private async Task EnsureMatchScoringCallerAsync(Guid matchId, CancellationToken ct)
    {
        if (!TryGetSyncCaller(out var callerId))
            return;
        var match = await _db.Matches.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == matchId && !m.IsDeleted, ct)
            .ConfigureAwait(false);
        if (match?.StartedByUserId is Guid ownerId && ownerId != callerId)
            throw new SyncForbiddenException("Only the admin who started this match can update it.");
    }

    private async Task ApplyInningsAsync(SyncPushRequest request, CancellationToken ct)
    {
        var dto = JsonSerializer.Deserialize<Innings>(request.PayloadJson, JsonOptions)
                  ?? throw new InvalidOperationException("Invalid innings payload.");

        await EnsureMatchScoringCallerAsync(dto.MatchId, ct).ConfigureAwait(false);
        await EnsureMatchPlaceholderAsync(dto.MatchId, ct).ConfigureAwait(false);

        var existing = await _db.Innings.FirstOrDefaultAsync(i => i.Id == dto.Id, ct).ConfigureAwait(false);
        if (existing is null)
        {
            dto.Match = null!;
            dto.Deliveries = new List<Delivery>();
            _db.Innings.Add(dto);
            return;
        }

        existing.MatchId = dto.MatchId;
        existing.InningsNumber = dto.InningsNumber;
        existing.BattingTeamId = dto.BattingTeamId;
        existing.BowlingTeamId = dto.BowlingTeamId;
        existing.IsCompleted = dto.IsCompleted;
        existing.IsFollowOn = dto.IsFollowOn;
        existing.StartedAtUtc = dto.StartedAtUtc;
    }

    private async Task ApplyDeliveryAsync(SyncPushRequest request, CancellationToken ct)
    {
        if (string.Equals(request.Operation, "Delete", StringComparison.OrdinalIgnoreCase))
        {
            var row = await _db.Deliveries.FirstOrDefaultAsync(d => d.Id == request.EntityId, ct).ConfigureAwait(false);
            if (row is not null)
            {
                await EnsureMatchScoringCallerAsync(row.MatchId, ct).ConfigureAwait(false);
                _db.Deliveries.Remove(row);
            }
            return;
        }

        var dto = JsonSerializer.Deserialize<Delivery>(request.PayloadJson, JsonOptions)
                  ?? throw new InvalidOperationException("Invalid delivery payload.");

        await EnsureMatchScoringCallerAsync(dto.MatchId, ct).ConfigureAwait(false);
        // Isolate by MatchId + Delivery.Id — concurrent matches on other phones are untouched.
        await EnsureMatchPlaceholderAsync(dto.MatchId, ct).ConfigureAwait(false);
        await EnsureInningsPlaceholderAsync(dto.MatchId, dto.InningsId, ct).ConfigureAwait(false);

        var existing = await _db.Deliveries.FirstOrDefaultAsync(d => d.Id == dto.Id, ct).ConfigureAwait(false);
        if (existing is null)
        {
            // Undo then a new ball reuses the same innings sequence with a new Id.
            // If the delete is still in flight, drop the old row so unique(sequence) cannot 500.
            var clash = await _db.Deliveries.FirstOrDefaultAsync(
                    d => d.InningsId == dto.InningsId && d.Sequence == dto.Sequence && d.Id != dto.Id,
                    ct)
                .ConfigureAwait(false);
            if (clash is not null)
                _db.Deliveries.Remove(clash);

            dto.Innings = null!;
            _db.Deliveries.Add(dto);
            return;
        }

        if (dto.Version < existing.Version)
            return;

        existing.MatchId = dto.MatchId;
        existing.InningsId = dto.InningsId;
        existing.Sequence = dto.Sequence;
        existing.OverNumber = dto.OverNumber;
        existing.BallInOver = dto.BallInOver;
        existing.BatterId = dto.BatterId;
        existing.NonStrikerId = dto.NonStrikerId;
        existing.BowlerId = dto.BowlerId;
        existing.RunsOffBat = dto.RunsOffBat;
        existing.ExtraRuns = dto.ExtraRuns;
        existing.ExtraType = dto.ExtraType;
        existing.IsWicket = dto.IsWicket;
        existing.WicketType = dto.WicketType;
        existing.DismissedPlayerId = dto.DismissedPlayerId;
        existing.FielderId = dto.FielderId;
        existing.IsDroppedCatch = dto.IsDroppedCatch;
        existing.IsLegalDelivery = dto.IsLegalDelivery;
        existing.ShotZone = dto.ShotZone;
        existing.Version = dto.Version;
    }

    private async Task ApplyNetSessionAsync(SyncPushRequest request, CancellationToken ct)
    {
        if (string.Equals(request.Operation, "Delete", StringComparison.OrdinalIgnoreCase))
        {
            var session = await _db.NetSessions.FirstOrDefaultAsync(s => s.Id == request.EntityId, ct)
                .ConfigureAwait(false);
            if (session is not null)
            {
                if (session.StartedByUserId is Guid deleteOwner
                    && TryGetSyncCaller(out var deleteCaller)
                    && deleteOwner != deleteCaller)
                    throw new SyncForbiddenException("Only the admin who started this nets session can delete it.");
                session.IsDeleted = true;
                session.UpdatedAtUtc = DateTime.Now;
                session.Version++;
            }
            return;
        }

        var dto = JsonSerializer.Deserialize<NetSession>(request.PayloadJson, JsonOptions)
                  ?? throw new InvalidOperationException("Invalid nets session payload.");

        var existing = await _db.NetSessions.FirstOrDefaultAsync(s => s.Id == dto.Id, ct).ConfigureAwait(false);
        if (existing is null)
        {
            dto.Deliveries = new List<NetDelivery>();
            if (TryGetSyncCaller(out var creatorId))
            {
                dto.StartedByUserId ??= creatorId;
                if (dto.StartedByUserId != creatorId)
                    throw new SyncForbiddenException("Only the signed-in admin can publish a new nets session.");
            }
            _db.NetSessions.Add(dto);
            return;
        }

        if (dto.Version < existing.Version)
            return;

        if (existing.StartedByUserId is Guid ownerId
            && TryGetSyncCaller(out var callerId)
            && ownerId != callerId)
            throw new SyncForbiddenException("Only the admin who started this nets session can update it.");

        if (existing.StartedOnDeviceId is Guid deviceId
            && dto.StartedOnDeviceId is Guid incomingDevice
            && incomingDevice != deviceId)
        {
            // Same reinstall escape hatch as matches: the owning admin may move an
            // unfinished session onto a new install of the app.
            var callerOwns = existing.StartedByUserId is Guid reclaimOwner
                             && TryGetSyncCaller(out var reclaimCaller)
                             && reclaimOwner == reclaimCaller;
            var unfinished = existing.Status is NetSessionStatus.Setup or NetSessionStatus.InProgress;
            if (!callerOwns || !unfinished)
                throw new SyncForbiddenException("This nets session can only be updated from the device that started it.");
            existing.StartedOnDeviceId = incomingDevice;
        }

        if (existing.StartedByUserId is null && TryGetSyncCaller(out var adoptCaller))
            existing.StartedByUserId = adoptCaller;
        existing.StartedOnDeviceId ??= dto.StartedOnDeviceId;

        existing.Name = dto.Name;
        existing.SessionDateUtc = dto.SessionDateUtc;
        existing.Status = dto.Status;
        existing.PlayerRosterJson = dto.PlayerRosterJson;
        existing.Version = dto.Version;
        existing.UpdatedAtUtc = dto.UpdatedAtUtc;
        existing.IsDeleted = dto.IsDeleted;
    }

    private async Task ApplyNetDeliveryAsync(SyncPushRequest request, CancellationToken ct)
    {
        if (string.Equals(request.Operation, "Delete", StringComparison.OrdinalIgnoreCase))
        {
            var row = await _db.NetDeliveries.FirstOrDefaultAsync(d => d.Id == request.EntityId, ct)
                .ConfigureAwait(false);
            if (row is not null)
            {
                await EnsureNetScoringCallerAsync(row.SessionId, ct).ConfigureAwait(false);
                _db.NetDeliveries.Remove(row);
            }
            return;
        }

        var dto = JsonSerializer.Deserialize<NetDelivery>(request.PayloadJson, JsonOptions)
                  ?? throw new InvalidOperationException("Invalid nets delivery payload.");

        await EnsureNetSessionPlaceholderAsync(dto.SessionId, ct).ConfigureAwait(false);
        await EnsureNetScoringCallerAsync(dto.SessionId, ct).ConfigureAwait(false);

        var existing = await _db.NetDeliveries.FirstOrDefaultAsync(d => d.Id == dto.Id, ct).ConfigureAwait(false);
        if (existing is null)
        {
            var clash = await _db.NetDeliveries.FirstOrDefaultAsync(
                    d => d.SessionId == dto.SessionId && d.Sequence == dto.Sequence && d.Id != dto.Id,
                    ct)
                .ConfigureAwait(false);
            if (clash is not null)
                _db.NetDeliveries.Remove(clash);

            dto.Session = null!;
            _db.NetDeliveries.Add(dto);
            return;
        }

        if (dto.Version < existing.Version)
            return;

        existing.SessionId = dto.SessionId;
        existing.Sequence = dto.Sequence;
        existing.OverNumber = dto.OverNumber;
        existing.BallInOver = dto.BallInOver;
        existing.BatterId = dto.BatterId;
        existing.NonStrikerId = dto.NonStrikerId;
        existing.BowlerId = dto.BowlerId;
        existing.RunsOffBat = dto.RunsOffBat;
        existing.ExtraRuns = dto.ExtraRuns;
        existing.ExtraType = dto.ExtraType;
        existing.IsWicket = dto.IsWicket;
        existing.WicketType = dto.WicketType;
        existing.DismissedPlayerId = dto.DismissedPlayerId;
        existing.FielderId = dto.FielderId;
        existing.IsDroppedCatch = dto.IsDroppedCatch;
        existing.IsLegalDelivery = dto.IsLegalDelivery;
        existing.Version = dto.Version;
    }

    private async Task EnsureNetSessionPlaceholderAsync(Guid sessionId, CancellationToken ct)
    {
        if (await _db.NetSessions.AnyAsync(s => s.Id == sessionId, ct).ConfigureAwait(false))
            return;

        _db.NetSessions.Add(new NetSession
        {
            Id = sessionId,
            Name = "Pending sync session",
            SessionDateUtc = DateTime.Now,
            Status = NetSessionStatus.InProgress,
            StartedByUserId = TryGetSyncCaller(out var placeholderOwner) ? placeholderOwner : null
        });
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private async Task EnsureNetScoringCallerAsync(Guid sessionId, CancellationToken ct)
    {
        if (!TryGetSyncCaller(out var callerId))
            return;
        var ownerId = await _db.NetSessions.AsNoTracking()
            .Where(s => s.Id == sessionId)
            .Select(s => s.StartedByUserId)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);
        if (ownerId is Guid owner && owner != callerId)
            throw new SyncForbiddenException("Only the admin who started this nets session can score it.");
    }

    private async Task EnsureMatchPlaceholderAsync(Guid matchId, CancellationToken ct)
    {
        if (await _db.Matches.AnyAsync(m => m.Id == matchId, ct).ConfigureAwait(false))
            return;

        _db.Matches.Add(new Match
        {
            Id = matchId,
            Title = "Pending sync match",
            TeamAId = matchId, // placeholder unique per match — never shared across phones
            TeamBId = Guid.NewGuid(),
            OversLimit = 20,
            Status = MatchStatus.InProgress
        });
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private async Task EnsureInningsPlaceholderAsync(Guid matchId, Guid inningsId, CancellationToken ct)
    {
        if (await _db.Innings.AnyAsync(i => i.Id == inningsId, ct).ConfigureAwait(false))
            return;

        _db.Innings.Add(new Innings
        {
            Id = inningsId,
            MatchId = matchId,
            InningsNumber = 1,
            BattingTeamId = matchId,
            BowlingTeamId = Guid.NewGuid()
        });
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}
