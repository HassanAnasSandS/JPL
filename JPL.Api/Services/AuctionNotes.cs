namespace JPL.Api.Services;

/// <summary>
/// Auction setup is packed into <c>Auction.Notes</c> by the app ("JPL1|…", "JPL2|…", "JPL3|…").
/// The server only needs the creator id from it, to keep delete creator-only.
/// </summary>
public static class AuctionNotes
{
    public static Guid? CreatorId(string? notes)
    {
        if (string.IsNullOrEmpty(notes))
            return null;
        var p = notes.Split('|');
        var index = notes.StartsWith("JPL3|", StringComparison.Ordinal) || notes.StartsWith("JPL2|", StringComparison.Ordinal)
            ? 2
            : notes.StartsWith("JPL1|", StringComparison.Ordinal) ? 3 : -1;
        if (index < 0 || p.Length <= index)
            return null;
        return Guid.TryParse(p[index], out var id) && id != Guid.Empty ? id : null;
    }

    /// <summary>The app appends "|DONE" when the creator marks the Auction/Drafting complete.</summary>
    public static bool IsMarkedComplete(string? notes)
    {
        if (string.IsNullOrEmpty(notes))
            return false;
        // Same positions the app reads (AuctionService.UnpackNotes).
        var fields = notes.Split('|');
        return (notes.StartsWith("JPL3|", StringComparison.Ordinal) && fields.Length >= 14 && fields[13] == "DONE")
               || (notes.StartsWith("JPL2|", StringComparison.Ordinal) && fields.Length >= 17 && fields[16] == "DONE");
    }
}
