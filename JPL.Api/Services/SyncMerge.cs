using System.Text.Json;

namespace JPL.Api.Services;

/// <summary>
/// Field-level merge for League Admin sync pushes. A device sends the row as it is now
/// (payload) and as it was when the admin started editing (base). Only fields where the
/// two differ are treated as the admin's change; every other field keeps the server value,
/// so edits made by other admins / devices to other fields are never overwritten and never
/// reported as conflicts. When both sides changed the same field, the change being synced
/// now wins (last sync wins). Without a base (older app versions) the whole payload wins.
/// </summary>
internal static class SyncMerge
{
    public static JsonDocument? ParseBase(string? baseJson)
    {
        if (string.IsNullOrWhiteSpace(baseJson))
            return null;
        try
        {
            var document = JsonDocument.Parse(baseJson);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
                return document;
            document.Dispose();
        }
        catch (JsonException)
        {
            // Unreadable base: treat the whole payload as changed.
        }
        return null;
    }

    /// <summary>True when the payload carries <paramref name="name"/> and the device changed it.</summary>
    public static bool DeviceChanged(JsonElement payload, JsonElement? baseRoot, string name, out JsonElement value)
    {
        if (!TryGet(payload, name, out value))
            return false;
        if (baseRoot is not JsonElement root || !TryGet(root, name, out var before))
            return true;
        return !Equivalent(before, value);
    }

    /// <summary>
    /// Every accepted change moves the version past the server copy, and never below what
    /// the device already has, so every device can tell the merged row is newer.
    /// </summary>
    public static long NextVersion(long current, long incoming, bool applied)
        => Math.Max(applied ? current + 1 : current, incoming);

    public static bool IsMetadataTimestamp(string propertyName)
        => propertyName is "UpdatedAtUtc" or "CreatedAtUtc";

    private static bool TryGet(JsonElement element, string name, out JsonElement value)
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

    private static bool Equivalent(JsonElement a, JsonElement b)
    {
        if (a.ValueKind != b.ValueKind)
        {
            // true/false vs. "True"/"False" never happens; null vs. empty string is a real change.
            return false;
        }

        switch (a.ValueKind)
        {
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
            case JsonValueKind.True:
            case JsonValueKind.False:
                return true;
            case JsonValueKind.Number:
                return a.TryGetDecimal(out var da) && b.TryGetDecimal(out var db)
                    ? da == db
                    : a.GetRawText() == b.GetRawText();
            case JsonValueKind.String:
            {
                var sa = a.GetString();
                var sb = b.GetString();
                if (string.Equals(sa, sb, StringComparison.Ordinal))
                    return true;
                if (Guid.TryParse(sa, out var ga) && Guid.TryParse(sb, out var gb))
                    return ga == gb;
                if (a.TryGetDateTime(out var ta) && b.TryGetDateTime(out var tb))
                    return ta.Ticks == tb.Ticks;
                return false;
            }
            case JsonValueKind.Array:
            {
                // Rosters and id lists: order does not matter.
                var left = a.EnumerateArray().Select(Normalize).OrderBy(x => x, StringComparer.Ordinal).ToList();
                var right = b.EnumerateArray().Select(Normalize).OrderBy(x => x, StringComparer.Ordinal).ToList();
                return left.SequenceEqual(right, StringComparer.Ordinal);
            }
            default:
                return a.GetRawText() == b.GetRawText();
        }
    }

    private static string Normalize(JsonElement element)
        => element.ValueKind == JsonValueKind.String && Guid.TryParse(element.GetString(), out var id)
            ? id.ToString("D")
            : element.GetRawText();
}
