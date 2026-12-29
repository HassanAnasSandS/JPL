using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using JPL.Api.Models;

namespace JPL.Api.Services;

/// <summary>Password rules and hashing for a player's own sign-in on the website.</summary>
public static class PlayerPasswords
{
    /// <summary>Sync entity name used by the League Admin's app to set a player's password.</summary>
    public const string SyncEntityType = "PlayerPassword";

    private static readonly PasswordHasher<PlayerLogin> Hasher = new();
    private static readonly PlayerLogin NoLogin = new();

    public static string Hash(string password) => Hasher.HashPassword(NoLogin, password);

    public static bool Verify(string hash, string password)
        => Hasher.VerifyHashedPassword(NoLogin, hash, password) != PasswordVerificationResult.Failed;

    public static string? Problem(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 6)
            return "Password must be at least 6 characters.";
        if (password.Length > 128)
            return "Password must be 128 characters or fewer.";
        return password != password.Trim() ? "Password cannot start or end with a space." : null;
    }

    /// <summary>
    /// The app sends a hash it made with the same PasswordHasher (version 3). Anything else is refused,
    /// so a bad row can neither lock a player out nor make every sign-in slow.
    /// </summary>
    public static bool IsWellFormedHash(string? hash)
    {
        if (string.IsNullOrEmpty(hash) || hash.Length > 200)
            return false;
        var bytes = new byte[150];
        if (!Convert.TryFromBase64String(hash, bytes, out var length) || length != 61 || bytes[0] != 1)
            return false;
        var prf = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(1));
        var rounds = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(5));
        var salt = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(9));
        return prf == 2 && rounds is >= 100_000 and <= 1_000_000 && salt == 16;
    }
}

/// <summary>
/// Short-lived passes for signed-in players: "{expiry}.{signature}". The key is made from the stored
/// password hash, so a new password ends every earlier sign-in, and from a secret of this process,
/// so a copy of the database alone cannot be used to make a pass.
/// </summary>
public sealed class PlayerPasses
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);
    private readonly byte[] _secret = RandomNumberGenerator.GetBytes(32);

    public string Issue(Guid leagueId, Guid playerId, string passwordHash)
    {
        var expires = DateTimeOffset.UtcNow.Add(Lifetime).ToUnixTimeSeconds();
        return $"{expires}.{Sign(leagueId, playerId, passwordHash, expires)}";
    }

    public bool IsValid(string? pass, Guid leagueId, Guid playerId, string passwordHash)
    {
        var dot = pass?.IndexOf('.') ?? -1;
        if (dot <= 0 || !long.TryParse(pass.AsSpan(0, dot), out var expires)
            || expires <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(pass![(dot + 1)..]),
            Encoding.ASCII.GetBytes(Sign(leagueId, playerId, passwordHash, expires)));
    }

    private string Sign(Guid leagueId, Guid playerId, string passwordHash, long expires)
    {
        var key = HMACSHA256.HashData(_secret, Encoding.UTF8.GetBytes(passwordHash));
        return Convert.ToHexString(HMACSHA256.HashData(key,
            Encoding.ASCII.GetBytes($"{leagueId:N}|{playerId:N}|{expires}")));
    }
}

/// <summary>Gallery pictures on disk, beside the player photos: {root}/{league}/{player}/{photo}.jpg</summary>
public sealed class PlayerGalleryStore
{
    public const int MaxBytes = 2 * 1024 * 1024;
    private readonly string _root;

    public PlayerGalleryStore(IConfiguration config, IWebHostEnvironment env)
    {
        var configured = config["PlayerGallery:RootPath"]?.Trim();
        _root = string.IsNullOrWhiteSpace(configured)
            ? Path.GetFullPath(Path.Combine(env.ContentRootPath, "..", "jpl-data", "player-gallery"))
            : Path.GetFullPath(configured);
    }

    /// <summary>Returns the stored file name, or null when the file is not a JPG, PNG or WebP picture.</summary>
    public async Task<string?> SaveAsync(Guid leagueId, Guid playerId, Guid photoId, IFormFile file, CancellationToken ct)
    {
        await using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct).ConfigureAwait(false);
        var ext = ExtensionOf(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        if (ext is null)
            return null;
        var name = photoId.ToString("N") + ext;
        Directory.CreateDirectory(DirectoryFor(leagueId, playerId));
        await using var output = new FileStream(PathOf(leagueId, playerId, name), FileMode.Create, FileAccess.Write, FileShare.None);
        buffer.Position = 0;
        await buffer.CopyToAsync(output, ct).ConfigureAwait(false);
        return name;
    }

    public string PathOf(Guid leagueId, Guid playerId, string fileName)
        => Path.Combine(DirectoryFor(leagueId, playerId), Path.GetFileName(fileName));

    public void Delete(Guid leagueId, Guid playerId, string fileName)
    {
        var path = PathOf(leagueId, playerId, fileName);
        if (File.Exists(path))
            File.Delete(path);
    }

    public static string ContentTypeOf(string fileName) => Path.GetExtension(fileName) switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg"
    };

    private string DirectoryFor(Guid leagueId, Guid playerId)
        => Path.Combine(_root, leagueId.ToString("N"), playerId.ToString("N"));

    private static string? ExtensionOf(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }))
            return ".jpg";
        if (bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47 }))
            return ".png";
        return bytes.Length > 12 && bytes.StartsWith("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8) ? ".webp" : null;
    }
}
