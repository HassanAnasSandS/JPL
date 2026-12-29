namespace JPL.Api.Contracts;

/// <summary>A stored player photo or team logo. Version changes when the picture is replaced.</summary>
public sealed record PhotoVersionDto(Guid Id, long Version)
{
    /// <summary>The database names a picture, but its file is not on the server.</summary>
    public const long FileMissing = 0;
}
