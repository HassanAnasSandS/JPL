namespace JPL.Api.Models;

/// <summary>
/// A player's own sign-in for the website. Kept out of <see cref="Player"/> on purpose: player rows
/// travel to devices through sync and to visitors through the public pages, a password hash must not.
/// </summary>
public sealed class PlayerLogin
{
    public Guid PlayerId { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public long UpdatedAtUnixMs { get; set; }
}

/// <summary>One gallery picture. The file is on disk (PlayerGalleryStore), named by this id.</summary>
public sealed class PlayerPhoto
{
    public Guid Id { get; set; }
    public Guid PlayerId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string? Caption { get; set; }
    public long CreatedAtUnixMs { get; set; }
}

public sealed class PlayerLink
{
    public Guid Id { get; set; }
    public Guid PlayerId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public long CreatedAtUnixMs { get; set; }
}
