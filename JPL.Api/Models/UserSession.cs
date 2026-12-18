namespace JPL.Api.Models;

/// <summary>
/// One signed-in device. The bearer token itself is never stored — only its SHA-256 hash,
/// so a leaked database cannot be replayed as live sessions.
/// Times are Unix milliseconds (UTC) so SQLite and SQL Server compare them the same way.
/// </summary>
public sealed class UserSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    /// <summary>Uppercase hex SHA-256 of the full bearer token.</summary>
    public string TokenHash { get; set; } = string.Empty;
    public long CreatedAtUnixMs { get; set; }
    public long LastSeenAtUnixMs { get; set; }
    public long ExpiresAtUnixMs { get; set; }
    public long? RevokedAtUnixMs { get; set; }
    public string? Device { get; set; }
}
