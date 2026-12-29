using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using JPL.Api.Data;
using JPL.Api.Models;
using JPL.Api.Services;

namespace JPL.Api.Controllers;

/// <summary>
/// A player's own corner of the public website: sign in with the password the League Admin gave,
/// then edit the public profile, photo, gallery and links. Everyone may read the gallery.
/// Every change needs the player's own pass (header X-Player-Pass); it opens that one player only.
/// </summary>
[ApiController]
[Route("api/public/leagues/{leagueId:guid}/players/{playerId:guid}")]
public sealed class PlayerPortalController(
    IApiDbFactory dbs, PlayerImageStore images, PlayerGalleryStore gallery, PlayerPasses passes,
    LoginThrottle throttle, LeagueSubscriptionService subscriptions) : ControllerBase
{
    public const string PassHeader = "X-Player-Pass";
    public const int MaxPhotos = 30;
    public const int MaxLinks = 20;

    // ── everyone ──

    [HttpGet("media")]
    public async Task<IActionResult> Media(Guid leagueId, Guid playerId, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        await using var db = await OpenAsync(leagueId, ct);
        if (db is null || !await db.Players.AnyAsync(p => p.Id == playerId && !p.IsDeleted, ct))
            return NotFound();
        var photos = await db.PlayerPhotos.AsNoTracking().Where(p => p.PlayerId == playerId)
            .OrderByDescending(p => p.CreatedAtUnixMs).Select(p => new { p.Id, p.Caption }).ToListAsync(ct);
        var links = await db.PlayerLinks.AsNoTracking().Where(l => l.PlayerId == playerId)
            .OrderByDescending(l => l.CreatedAtUnixMs).Select(l => new { l.Id, l.Title, l.Url }).ToListAsync(ct);
        return Ok(new { photos, links, maxPhotos = MaxPhotos, maxLinks = MaxLinks });
    }

    [HttpGet("photos/{photoId:guid}")]
    public async Task<IActionResult> Photo(Guid leagueId, Guid playerId, Guid photoId, CancellationToken ct)
    {
        await using var db = await OpenAsync(leagueId, ct);
        if (db is null)
            return NotFound();
        var name = await db.PlayerPhotos.AsNoTracking()
            .Where(p => p.Id == photoId && p.PlayerId == playerId && db.Players.Any(x => x.Id == playerId && !x.IsDeleted))
            .Select(p => p.FileName).FirstOrDefaultAsync(ct);
        if (name is null)
            return NotFound();
        var path = gallery.PathOf(leagueId, playerId, name);
        if (!System.IO.File.Exists(path))
            return NotFound();
        // A picture never changes under the same id.
        Response.Headers.CacheControl = "public, max-age=86400";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return PhysicalFile(path, PlayerGalleryStore.ContentTypeOf(name));
    }

    // ── sign in ──

    [HttpPost("login")]
    public async Task<IActionResult> Login(Guid leagueId, Guid playerId, [FromBody] PlayerLoginRequest request, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrEmpty(request.Password))
            return Fail(400, "Enter your password.");
        await using var db = await OpenAsync(leagueId, ct);
        if (db is null)
            return Fail(404, "Player not found.");
        if (IsThrottled(leagueId, playerId, out var blocked))
            return blocked;

        var hash = await HashOfAsync(db, playerId, ct);
        if (hash is null)
            return Fail(409, "No password has been set for this player yet. Ask your league admin to set one in the Cric360 app.");
        if (!CheckPassword(leagueId, playerId, hash, request.Password))
            return Fail(401, "Wrong password. Please try again.");
        return Ok(new { pass = passes.Issue(leagueId, playerId, hash) });
    }

    [HttpPut("me/password")]
    public Task<IActionResult> ChangePassword(Guid leagueId, Guid playerId, [FromBody] PlayerPasswordRequest request, CancellationToken ct)
        => AsPlayerAsync(leagueId, playerId, async (db, player) =>
        {
            if (PlayerPasswords.Problem(request.NewPassword) is { } problem)
                return Fail(400, problem);
            if (IsThrottled(leagueId, playerId, out var blocked))
                return blocked;
            var login = await db.PlayerLogins.FirstAsync(l => l.PlayerId == playerId, ct);
            // 400, not 401: the pass is fine, only the typed password is wrong.
            if (!CheckPassword(leagueId, playerId, login.PasswordHash, request.CurrentPassword ?? string.Empty))
                return Fail(400, "Your current password is not correct.");
            login.PasswordHash = PlayerPasswords.Hash(request.NewPassword!);
            login.UpdatedAtUnixMs = NowMs();
            await db.SaveChangesAsync(ct);
            return Ok(new { pass = passes.Issue(leagueId, playerId, login.PasswordHash) });
        }, ct);

    // ── profile ──

    /// <summary>The signed-in player's own details; also tells the page whether its pass still works.</summary>
    [HttpGet("me")]
    public Task<IActionResult> Me(Guid leagueId, Guid playerId, CancellationToken ct)
        => AsPlayerAsync(leagueId, playerId, (_, p) => Task.FromResult<IActionResult>(Ok(new
        {
            p.FullName, p.NickName, p.PlayingRole, p.BattingStyle, p.BowlingStyle, p.Bio,
            HasPhoto = images.VersionOf(leagueId, p.ImagePath) is not null
        })), ct);

    [HttpPut("me")]
    public Task<IActionResult> SaveProfile(Guid leagueId, Guid playerId, [FromBody] PlayerProfileRequest request, CancellationToken ct)
        => AsPlayerAsync(leagueId, playerId, async (db, player) =>
        {
            if (!PlayersController.TryValidatePlayerName(request.FullName, out var name, out var error))
                return Fail(400, error);
            if (await PlayersController.PlayerNameTakenAsync(db, name, playerId, ct))
                return Fail(400, $"Player name \"{name}\" already exists in this league.");
            player.FullName = name;
            player.NickName = PlayersController.TrimTo(request.NickName, 40);
            player.PlayingRole = PlayersController.TrimTo(request.PlayingRole, 40);
            player.BattingStyle = PlayersController.TrimTo(request.BattingStyle, 40);
            player.BowlingStyle = PlayersController.TrimTo(request.BowlingStyle, 60);
            player.Bio = PlayersController.TrimTo(request.Bio, 500);
            await TouchAsync(db, player, ct);
            return NoContent();
        }, ct);

    [HttpPost("me/image")]
    [RequestSizeLimit(PlayerImageStore.MaxBytes + 24_576)]
    public Task<IActionResult> SaveImage(Guid leagueId, Guid playerId, IFormFile? file, CancellationToken ct)
        => AsPlayerAsync(leagueId, playerId, async (db, player) =>
        {
            if (file is null || file.Length == 0)
                return Fail(400, "Choose a photo.");
            string saved;
            try
            {
                saved = await images.SaveAsync(leagueId, playerId, file, ct);
            }
            catch (InvalidOperationException ex)
            {
                return Fail(400, ex.Message);
            }
            if (!string.Equals(player.ImagePath, saved, StringComparison.OrdinalIgnoreCase))
                images.Delete(leagueId, player.ImagePath);
            player.ImagePath = saved;
            await TouchAsync(db, player, ct);
            return NoContent();
        }, ct);

    [HttpDelete("me/image")]
    public Task<IActionResult> RemoveImage(Guid leagueId, Guid playerId, CancellationToken ct)
        => AsPlayerAsync(leagueId, playerId, async (db, player) =>
        {
            images.Delete(leagueId, player.ImagePath);
            player.ImagePath = null;
            await TouchAsync(db, player, ct);
            return NoContent();
        }, ct);

    // ── gallery ──

    [HttpPost("me/photos")]
    [RequestSizeLimit(PlayerGalleryStore.MaxBytes + 24_576)]
    public Task<IActionResult> AddPhoto(Guid leagueId, Guid playerId, IFormFile? file, [FromForm] string? caption, CancellationToken ct)
        => AsPlayerAsync(leagueId, playerId, async (db, _) =>
        {
            if (file is null || file.Length == 0)
                return Fail(400, "Choose a photo.");
            if (file.Length > PlayerGalleryStore.MaxBytes)
                return Fail(400, "Photo must be 2 MB or smaller.");
            if (await db.PlayerPhotos.CountAsync(p => p.PlayerId == playerId, ct) >= MaxPhotos)
                return Fail(400, $"Your gallery is full ({MaxPhotos} photos). Delete one to add another.");
            var id = Guid.NewGuid();
            var name = await gallery.SaveAsync(leagueId, playerId, id, file, ct);
            if (name is null)
                return Fail(400, "Only JPG, PNG or WebP photos are allowed.");
            db.PlayerPhotos.Add(new PlayerPhoto
            {
                Id = id, PlayerId = playerId, FileName = name,
                Caption = PlayersController.TrimTo(caption, 120), CreatedAtUnixMs = NowMs()
            });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch
            {
                gallery.Delete(leagueId, playerId, name);
                throw;
            }
            return Ok(new { id });
        }, ct);

    [HttpPut("me/photos/{photoId:guid}")]
    public Task<IActionResult> SaveCaption(Guid leagueId, Guid playerId, Guid photoId, [FromBody] PlayerCaptionRequest request, CancellationToken ct)
        => AsPlayerAsync(leagueId, playerId, async (db, _) =>
        {
            var photo = await db.PlayerPhotos.FirstOrDefaultAsync(p => p.Id == photoId && p.PlayerId == playerId, ct);
            if (photo is null)
                return Fail(404, "This photo was already deleted.");
            photo.Caption = PlayersController.TrimTo(request.Caption, 120);
            await db.SaveChangesAsync(ct);
            return NoContent();
        }, ct);

    [HttpDelete("me/photos/{photoId:guid}")]
    public Task<IActionResult> DeletePhoto(Guid leagueId, Guid playerId, Guid photoId, CancellationToken ct)
        => AsPlayerAsync(leagueId, playerId, async (db, _) =>
        {
            var photo = await db.PlayerPhotos.FirstOrDefaultAsync(p => p.Id == photoId && p.PlayerId == playerId, ct);
            if (photo is null)
                return NoContent();
            db.PlayerPhotos.Remove(photo);
            await db.SaveChangesAsync(ct);
            gallery.Delete(leagueId, playerId, photo.FileName);
            return NoContent();
        }, ct);

    // ── links ──

    [HttpPost("me/links")]
    public Task<IActionResult> AddLink(Guid leagueId, Guid playerId, [FromBody] PlayerLinkRequest request, CancellationToken ct)
        => AsPlayerAsync(leagueId, playerId, async (db, _) =>
        {
            if (!TryReadLink(request, out var title, out var url, out var error))
                return Fail(400, error);
            if (await db.PlayerLinks.CountAsync(l => l.PlayerId == playerId, ct) >= MaxLinks)
                return Fail(400, $"You can keep up to {MaxLinks} links. Delete one to add another.");
            var link = new PlayerLink { Id = Guid.NewGuid(), PlayerId = playerId, Title = title, Url = url, CreatedAtUnixMs = NowMs() };
            db.PlayerLinks.Add(link);
            await db.SaveChangesAsync(ct);
            return Ok(new { link.Id });
        }, ct);

    [HttpPut("me/links/{linkId:guid}")]
    public Task<IActionResult> SaveLink(Guid leagueId, Guid playerId, Guid linkId, [FromBody] PlayerLinkRequest request, CancellationToken ct)
        => AsPlayerAsync(leagueId, playerId, async (db, _) =>
        {
            if (!TryReadLink(request, out var title, out var url, out var error))
                return Fail(400, error);
            var link = await db.PlayerLinks.FirstOrDefaultAsync(l => l.Id == linkId && l.PlayerId == playerId, ct);
            if (link is null)
                return Fail(404, "This link was already deleted.");
            (link.Title, link.Url) = (title, url);
            await db.SaveChangesAsync(ct);
            return NoContent();
        }, ct);

    [HttpDelete("me/links/{linkId:guid}")]
    public Task<IActionResult> DeleteLink(Guid leagueId, Guid playerId, Guid linkId, CancellationToken ct)
        => AsPlayerAsync(leagueId, playerId, async (db, _) =>
        {
            await db.PlayerLinks.Where(l => l.Id == linkId && l.PlayerId == playerId).ExecuteDeleteAsync(ct);
            return NoContent();
        }, ct);

    // ── shared ──

    private async Task<IActionResult> AsPlayerAsync(
        Guid leagueId, Guid playerId, Func<ApiDbContext, Player, Task<IActionResult>> work, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        await using var db = await OpenAsync(leagueId, ct);
        if (db is null)
            return Fail(404, "Player not found.");
        var hash = await HashOfAsync(db, playerId, ct);
        if (hash is null || !passes.IsValid(Request.Headers[PassHeader], leagueId, playerId, hash))
            return Fail(401, "Please enter your password again.");
        if (!HttpMethods.IsGet(Request.Method))
        {
            // /api/public skips LeagueWriteGuardMiddleware, so an expired league is stopped here.
            var subscription = await subscriptions.GetAsync(dbs, leagueId, ct);
            if (subscription?.IsReadOnly == true)
                return Fail(403, subscription.Message);
        }
        return await work(db, await db.Players.FirstAsync(p => p.Id == playerId, ct));
    }

    /// <summary>Null when the league does not exist or is not active.</summary>
    private async Task<ApiDbContext?> OpenAsync(Guid leagueId, CancellationToken ct)
    {
        await using (var master = dbs.CreateMaster())
        {
            if (!await master.Leagues.AsNoTracking().AnyAsync(l => l.Id == leagueId && l.IsActive, ct))
                return null;
        }
        return dbs.CreateForLeague(leagueId);
    }

    private static Task<string?> HashOfAsync(ApiDbContext db, Guid playerId, CancellationToken ct)
        => db.PlayerLogins.AsNoTracking()
            .Where(l => l.PlayerId == playerId && db.Players.Any(p => p.Id == playerId && !p.IsDeleted))
            .Select(l => l.PasswordHash).FirstOrDefaultAsync(ct);

    // ":" cannot be part of a username, so this never mixes with app sign-ins.
    private static string ThrottleKey(Guid leagueId, Guid playerId) => $"player:{leagueId:N}:{playerId:N}";
    private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

    private bool IsThrottled(Guid leagueId, Guid playerId, out IActionResult answer)
    {
        answer = null!;
        if (!throttle.IsBlocked(ThrottleKey(leagueId, playerId), Ip, out var wait))
            return false;
        var minutes = Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes));
        answer = Fail(429, $"Too many wrong attempts. Try again in {minutes} minute{(minutes == 1 ? "" : "s")}.");
        return true;
    }

    private bool CheckPassword(Guid leagueId, Guid playerId, string hash, string password)
    {
        // The length check keeps a huge body from being hashed.
        if (password.Length <= 128 && PlayerPasswords.Verify(hash, password))
        {
            throttle.RecordSuccess(ThrottleKey(leagueId, playerId));
            return true;
        }
        throttle.RecordFailure(ThrottleKey(leagueId, playerId), Ip);
        return false;
    }

    /// <summary>A new version makes the League Admin's app pick the change up on its next sync.</summary>
    private static Task TouchAsync(ApiDbContext db, Player player, CancellationToken ct)
    {
        player.UpdatedAtUtc = DateTime.Now;
        player.Version++;
        return db.SaveChangesAsync(ct);
    }

    private static bool TryReadLink(PlayerLinkRequest request, out string title, out string url, out string error)
    {
        (title, url, error) = (string.Empty, string.Empty, string.Empty);
        var raw = request.Url?.Trim() ?? string.Empty;
        if (raw.Length > 0 && !raw.Contains("://", StringComparison.Ordinal))
            raw = "https://" + raw;
        // Web addresses only: these are shown to every visitor, so no javascript:, data: or file:.
        if (raw.Length > 500 || !Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || !uri.Host.Contains('.') || uri.UserInfo.Length > 0)
        {
            error = "Enter a valid web link, for example https://youtube.com/…";
            return false;
        }
        url = uri.AbsoluteUri;
        if (url.Length > 1000)
        {
            error = "This link is too long.";
            return false;
        }
        title = PlayersController.TrimTo(request.Title, 80) ?? PlayersController.TrimTo(uri.Host, 80)!;
        return true;
    }

    private ObjectResult Fail(int status, string message) => StatusCode(status, new { message });

    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public sealed record PlayerLoginRequest(string? Password);
public sealed record PlayerPasswordRequest(string? CurrentPassword, string? NewPassword);
public sealed record PlayerProfileRequest(
    string? FullName, string? NickName, string? PlayingRole, string? BattingStyle, string? BowlingStyle, string? Bio);
public sealed record PlayerCaptionRequest(string? Caption);
public sealed record PlayerLinkRequest(string? Title, string? Url);
