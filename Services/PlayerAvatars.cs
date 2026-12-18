namespace JPL.Services;

/// <summary>One cricket avatar that ships with the app.</summary>
public sealed record PlayerAvatar(string Key, string Label, ImageSource Image, byte[] Jpeg);

/// <summary>
/// Cricket avatars from Resources/Raw/avatars. A chosen avatar is saved as the player's photo,
/// so it shows everywhere a photo does. Players without a photo get one that suits their role.
/// </summary>
public static class PlayerAvatars
{
    private static readonly (string Key, string Label)[] Catalog =
    [
        ("batter", "Batter"),
        ("opener", "Opening batter"),
        ("power", "Power hitter"),
        ("keeper", "Wicket-keeper"),
        ("pacer", "Fast bowler"),
        ("spinner", "Spinner"),
        ("allrounder", "All-rounder"),
        ("captain", "Captain"),
        ("classic", "Test player"),
        ("women-batter", "Batter (women)"),
        ("women-bowler", "Bowler (women)"),
        ("women-hijab", "All-rounder (women)"),
    ];

    private static Task<IReadOnlyList<PlayerAvatar>>? _all;

    public static Task<IReadOnlyList<PlayerAvatar>> AllAsync() => _all ??= LoadAsync();

    /// <summary>The avatar for a player with no photo, or null when the files cannot be read.</summary>
    public static async Task<ImageSource?> DefaultAsync(string? role, string? bowlingStyle, Guid playerId)
    {
        var key = KeyFor(role, bowlingStyle, playerId);
        return (await AllAsync().ConfigureAwait(false)).FirstOrDefault(a => a.Key == key)?.Image;
    }

    private static string KeyFor(string? role, string? bowlingStyle, Guid playerId)
    {
        var r = role ?? string.Empty;
        if (Has(r, "keep", "wk"))
            return "keeper";
        if (Has(r, "all"))
            return "allrounder";
        if (Has(r, "bowl", "spin", "pace"))
            return Has(r + " " + bowlingStyle, "spin", "leg", "off", "slow", "orthodox") ? "spinner" : "pacer";
        if (Has(r, "open"))
            return "opener";
        // Same player, same avatar, every time.
        string[] any = Has(r, "bat") ? ["batter", "power"] : ["batter", "opener", "power", "classic"];
        return any[playerId.ToByteArray()[0] % any.Length];
    }

    private static bool Has(string text, params string[] words)
        => words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static async Task<IReadOnlyList<PlayerAvatar>> LoadAsync()
    {
        var list = new List<PlayerAvatar>();
        foreach (var (key, label) in Catalog)
        {
            try
            {
                await using var file = await FileSystem.OpenAppPackageFileAsync($"avatars/{key}.jpg").ConfigureAwait(false);
                using var copy = new MemoryStream();
                await file.CopyToAsync(copy).ConfigureAwait(false);
                var bytes = copy.ToArray();
                if (PlayerPhotos.ToImageSource(bytes) is { } image)
                    list.Add(new PlayerAvatar(key, label, image, bytes));
            }
            catch (IOException)
            {
                // A missing avatar must not stop the page.
            }
        }
        return list;
    }
}
