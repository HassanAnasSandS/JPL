using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting.WindowsServices;
using JPL.Api.Data;
using JPL.Api.Models;
using JPL.Api.Services;

namespace JPL.Api;

public class Program
{
    public static async Task Main(string[] args)
    {
        // A Windows service starts in System32: read settings and wwwroot from the exe folder.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : null
        });
        // No effect when run from a console.
        builder.Services.AddWindowsService(o => o.ServiceName = "JPLApi");
        // Hosted services start in order, before Kestrel: the port opens only once the databases are ready.
        builder.Services.AddHostedService<DatabaseStartup>();

        // Local + publish default: http://localhost:5025 (override with ASPNETCORE_URLS on host)
        builder.WebHost.UseUrls(builder.Configuration["Urls"] ?? "http://localhost:5025");

        builder.Services.AddControllers();
        builder.Services.AddOpenApi();
        builder.Services.AddSignalR();
        // Signed-in APIs: only origins listed in Cors:AllowedOrigins (the apps are native and
        // need none). Public read-only pages/APIs keep any-origin GET via the "public" policy.
        var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
                             ?? Array.Empty<string>();
        builder.Services.AddCors(o =>
        {
            o.AddDefaultPolicy(p =>
            {
                if (allowedOrigins.Length > 0)
                    p.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod();
            });
            o.AddPolicy(PublicCorsPolicy, p => p.AllowAnyOrigin().AllowAnyHeader().WithMethods("GET"));
        });

        // The API sits behind a reverse proxy on the same machine; trust its X-Forwarded-For
        // (loopback only, the default) so login throttling sees the real client IP.
        builder.Services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        });

        builder.Services.AddMemoryCache(o => o.SizeLimit = 32 * 1024 * 1024);
        builder.Services.AddSingleton<NeuralCommentaryTts>();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<IApiLeagueScope, ApiLeagueScope>();
        builder.Services.AddSingleton<PlayerImageStore>();
        builder.Services.AddSingleton<TeamImageStore>();
        builder.Services.AddSingleton<PlayerGalleryStore>();
        builder.Services.AddSingleton<PlayerPasses>();
        builder.Services.AddSingleton<LeagueDatabaseManager>();
        builder.Services.AddScoped<IApiDbFactory, ApiDbFactory>();
        builder.Services.AddScoped(sp => sp.GetRequiredService<IApiDbFactory>().CreateForRequest());
        builder.Services.AddScoped<ILiveFeed, LiveFeed>();
        builder.Services.AddSingleton<SessionTokenService>();
        builder.Services.AddSingleton<LoginThrottle>();
        builder.Services.AddSingleton<JPL.Api.Controllers.LeagueRegistrationThrottle>();
        builder.Services.AddSingleton<LeagueSubscriptionService>();

        var app = builder.Build();

        if (app.Environment.IsDevelopment())
            app.MapOpenApi();

        app.UseForwardedHeaders();
        // Public website (no login) reads as the Guest account; the path is rewritten before
        // routing so the real endpoint is chosen.
        app.UseMiddleware<JPL.Api.Middleware.GuestWebGateway>();
        app.UseRouting();
        app.UseCors();
        app.Use(async (ctx, next) =>
        {
            ctx.Response.OnStarting(() =>
            {
                if (!ctx.Response.Headers.ContainsKey("Referrer-Policy"))
                    ctx.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                return Task.CompletedTask;
            });
            await next();
        });
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                if (ctx.File.Name.Equals("favicon.ico", StringComparison.OrdinalIgnoreCase)
                    || ctx.File.Name.Equals("favicon.png", StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Context.Response.Headers.CacheControl = "public, max-age=0, must-revalidate";
                }
                else if (ctx.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                {
                    // Pages name the script versions (?v=): a kept copy would hide every update.
                    ctx.Context.Response.Headers.CacheControl = "no-cache";
                }
            }
        });
        // Local is HTTP :5025; production HTTPS terminates at reverse proxy (cric360.shoptick.shop).
        // Do not force HTTPS redirect on the Kestrel app itself.
        app.UseMiddleware<JPL.Api.Middleware.SessionAuthMiddleware>();
        app.UseMiddleware<JPL.Api.Middleware.LeagueWriteGuardMiddleware>();
        app.Use(async (ctx, next) =>
        {
            try
            {
                await next();
            }
            catch (LeagueScopeException ex) when (!ctx.Response.HasStarted)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { code = "league_required", message = ex.Message });
            }
        });
        app.MapControllers();
        app.MapHub<JPL.Api.Hubs.LiveHub>("/hubs/live");

        await app.RunAsync().ConfigureAwait(false);
    }

    public const string PublicCorsPolicy = "public";

    /// <summary>
    /// Runs the database checks inside host startup. They can take minutes, and Windows stops a
    /// service that has not reported in within 30 seconds, so they must not run before the host starts.
    /// </summary>
    private sealed class DatabaseStartup(
        IServiceProvider services, IConfiguration config, ILogger<Program> logger) : IHostedService
    {
        public Task StartAsync(CancellationToken ct)
            => InitializeDatabaseAsync(services, config, logger).WaitAsync(ct);

        public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
    }

    private static async Task InitializeDatabaseAsync(IServiceProvider services, IConfiguration config, ILogger logger)
    {
        using var scope = services.CreateScope();
        var dbManager = scope.ServiceProvider.GetRequiredService<LeagueDatabaseManager>();
        await dbManager.EnsureMasterCatalogAsync().ConfigureAwait(false);

        await using var db = dbManager.CreateMaster();

        await db.Database.EnsureCreatedAsync().ConfigureAwait(false);
        await EnsureMasterSchemaAsync(db).ConfigureAwait(false);
        await DropLegacyTournamentSchedulerTablesAsync(db).ConfigureAwait(false);
        await SessionTokenService.PurgeOldAsync(db).ConfigureAwait(false);
        await StartTrialsForExistingLeaguesAsync(db).ConfigureAwait(false);
        await EnsureDefaultUsersAsync(db, config, logger).ConfigureAwait(false);
        await LeagueNameDeduper.CollapsePersistedAsync(db).ConfigureAwait(false);
        await dbManager.DropMasterSportsTablesAsync().ConfigureAwait(false);
        await dbManager.EnsureAllLeagueDatabasesAsync(db).ConfigureAwait(false);
        await RemapSuperAdminOwnershipAsync(db, dbManager).ConfigureAwait(false);
        await DeleteLegacyPublicUsersAsync(db).ConfigureAwait(false);
    }

    /// <summary>
    /// Leagues that existed before subscriptions get their 6 free months from the day this
    /// version first starts (never retroactively). Only touches leagues with no trial date yet.
    /// </summary>
    private static async Task StartTrialsForExistingLeaguesAsync(MasterDbContext db)
    {
        var missing = await db.Leagues.IgnoreQueryFilters()
            .Where(l => l.TrialEndsOn == null)
            .ToListAsync()
            .ConfigureAwait(false);
        if (missing.Count == 0)
            return;
        var trialEnd = SubscriptionRules.NewTrialEnd(SubscriptionRules.Today());
        foreach (var league in missing)
            league.TrialEndsOn = trialEnd;
        await db.SaveChangesAsync().ConfigureAwait(false);
    }

    private static async Task DropLegacyTournamentSchedulerTablesAsync(MasterDbContext db)
    {
        var sqlServer = (db.Database.ProviderName ?? "")
            .Contains("SqlServer", StringComparison.OrdinalIgnoreCase);
        foreach (var table in new[]
        {
            "SchedulerMatches", "SchedulerTeams", "SchedulerSyncReceipts", "SchedulerTournaments"
        })
        {
            var sql = sqlServer
                ? $"IF OBJECT_ID(N'dbo.[{table}]', 'U') IS NOT NULL DROP TABLE dbo.[{table}];"
                : $"DROP TABLE IF EXISTS \"{table}\";";
            await db.Database.ExecuteSqlRawAsync(sql).ConfigureAwait(false);
        }
    }

    private static async Task EnsureMasterSchemaAsync(MasterDbContext db)
    {
        var provider = db.Database.ProviderName ?? "";
        var sqlServer = provider.Contains("SqlServer", StringComparison.OrdinalIgnoreCase);
        if (sqlServer)
        {
            await db.Database.ExecuteSqlRawAsync("""
                IF COL_LENGTH('Leagues', 'DatabaseName') IS NULL
                    ALTER TABLE Leagues ADD DatabaseName nvarchar(128) NULL;
                """).ConfigureAwait(false);
            // League management (SuperAdmin): soft delete + last-edit stamp. Idempotent.
            await db.Database.ExecuteSqlRawAsync("""
                IF COL_LENGTH('Leagues', 'IsDeleted') IS NULL
                    ALTER TABLE Leagues ADD IsDeleted bit NOT NULL CONSTRAINT DF_Leagues_IsDeleted DEFAULT 0;
                IF COL_LENGTH('Leagues', 'DeletedAtUtc') IS NULL
                    ALTER TABLE Leagues ADD DeletedAtUtc datetimeoffset NULL;
                IF COL_LENGTH('Leagues', 'UpdatedAtUtc') IS NULL
                    ALTER TABLE Leagues ADD UpdatedAtUtc datetimeoffset NULL;
                """).ConfigureAwait(false);
            await db.Database.ExecuteSqlRawAsync("""
                IF COL_LENGTH('Users', 'LeagueId') IS NULL
                    ALTER TABLE Users ADD LeagueId uniqueidentifier NULL;
                """).ConfigureAwait(false);
            await db.Database.ExecuteSqlRawAsync("""
                IF COL_LENGTH('Users', 'WhatsAppNumber') IS NULL
                    ALTER TABLE Users ADD WhatsAppNumber nvarchar(30) NULL;
                """).ConfigureAwait(false);
            // League subscriptions: trial end per league + manually recorded annual payments.
            await db.Database.ExecuteSqlRawAsync("""
                IF COL_LENGTH('Leagues', 'TrialEndsOn') IS NULL
                    ALTER TABLE Leagues ADD TrialEndsOn date NULL;
                IF OBJECT_ID(N'dbo.LeagueSubscriptionPayments', 'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.LeagueSubscriptionPayments (
                        Id uniqueidentifier NOT NULL CONSTRAINT PK_LeagueSubscriptionPayments PRIMARY KEY,
                        LeagueId uniqueidentifier NOT NULL,
                        Amount decimal(18,2) NOT NULL,
                        Currency nvarchar(8) NOT NULL,
                        PaidOn date NOT NULL,
                        Method nvarchar(40) NOT NULL,
                        Reference nvarchar(100) NULL,
                        Notes nvarchar(500) NULL,
                        Years int NOT NULL,
                        PeriodStart date NOT NULL,
                        PeriodEnd date NOT NULL,
                        RecordedByUserId uniqueidentifier NULL,
                        RecordedAtUnixMs bigint NOT NULL,
                        IsVoided bit NOT NULL,
                        VoidReason nvarchar(300) NULL,
                        VoidedAtUnixMs bigint NULL
                    );
                    CREATE INDEX IX_LeagueSubscriptionPayments_LeagueId ON dbo.LeagueSubscriptionPayments (LeagueId);
                END
                """).ConfigureAwait(false);
            await db.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.UserSessions', 'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.UserSessions (
                        Id uniqueidentifier NOT NULL CONSTRAINT PK_UserSessions PRIMARY KEY,
                        UserId uniqueidentifier NOT NULL,
                        TokenHash nvarchar(64) NOT NULL,
                        CreatedAtUnixMs bigint NOT NULL,
                        LastSeenAtUnixMs bigint NOT NULL,
                        ExpiresAtUnixMs bigint NOT NULL,
                        RevokedAtUnixMs bigint NULL,
                        Device nvarchar(120) NULL
                    );
                    CREATE UNIQUE INDEX IX_UserSessions_TokenHash ON dbo.UserSessions (TokenHash);
                    CREATE INDEX IX_UserSessions_UserId ON dbo.UserSessions (UserId);
                END
                """).ConfigureAwait(false);
            await db.Database.ExecuteSqlRawAsync("""
                IF OBJECT_ID(N'dbo.LeagueLiveIndexes', 'U') IS NULL
                BEGIN
                    CREATE TABLE dbo.LeagueLiveIndexes (
                        LeagueId uniqueidentifier NOT NULL CONSTRAINT PK_LeagueLiveIndexes PRIMARY KEY,
                        LiveMatchCount int NOT NULL,
                        LiveNetsCount int NOT NULL,
                        UpdatedAtUtc datetimeoffset NOT NULL
                    );
                END
                """).ConfigureAwait(false);
        }
        else
        {
            try
            {
                await db.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "Leagues" ADD COLUMN "DatabaseName" TEXT NULL;""")
                    .ConfigureAwait(false);
            }
            catch { /* already exists */ }
            try
            {
                await db.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "Leagues" ADD COLUMN "IsDeleted" INTEGER NOT NULL DEFAULT 0;""")
                    .ConfigureAwait(false);
            }
            catch { /* already exists */ }
            try
            {
                await db.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "Leagues" ADD COLUMN "DeletedAtUtc" TEXT NULL;""")
                    .ConfigureAwait(false);
            }
            catch { /* already exists */ }
            try
            {
                await db.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "Leagues" ADD COLUMN "UpdatedAtUtc" TEXT NULL;""")
                    .ConfigureAwait(false);
            }
            catch { /* already exists */ }
            try
            {
                await db.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "Users" ADD COLUMN "LeagueId" TEXT NULL;""")
                    .ConfigureAwait(false);
            }
            catch { /* already exists */ }
            try
            {
                await db.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "Users" ADD COLUMN "WhatsAppNumber" TEXT NULL;""")
                    .ConfigureAwait(false);
            }
            catch { /* already exists */ }
            try
            {
                await db.Database.ExecuteSqlRawAsync(
                    """ALTER TABLE "Leagues" ADD COLUMN "TrialEndsOn" TEXT NULL;""")
                    .ConfigureAwait(false);
            }
            catch { /* already exists */ }
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "LeagueSubscriptionPayments" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_LeagueSubscriptionPayments" PRIMARY KEY,
                    "LeagueId" TEXT NOT NULL,
                    "Amount" TEXT NOT NULL,
                    "Currency" TEXT NOT NULL,
                    "PaidOn" TEXT NOT NULL,
                    "Method" TEXT NOT NULL,
                    "Reference" TEXT NULL,
                    "Notes" TEXT NULL,
                    "Years" INTEGER NOT NULL,
                    "PeriodStart" TEXT NOT NULL,
                    "PeriodEnd" TEXT NOT NULL,
                    "RecordedByUserId" TEXT NULL,
                    "RecordedAtUnixMs" INTEGER NOT NULL,
                    "IsVoided" INTEGER NOT NULL,
                    "VoidReason" TEXT NULL,
                    "VoidedAtUnixMs" INTEGER NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_LeagueSubscriptionPayments_LeagueId" ON "LeagueSubscriptionPayments" ("LeagueId");
                """).ConfigureAwait(false);
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "UserSessions" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_UserSessions" PRIMARY KEY,
                    "UserId" TEXT NOT NULL,
                    "TokenHash" TEXT NOT NULL,
                    "CreatedAtUnixMs" INTEGER NOT NULL,
                    "LastSeenAtUnixMs" INTEGER NOT NULL,
                    "ExpiresAtUnixMs" INTEGER NOT NULL,
                    "RevokedAtUnixMs" INTEGER NULL,
                    "Device" TEXT NULL
                );
                CREATE UNIQUE INDEX IF NOT EXISTS "IX_UserSessions_TokenHash" ON "UserSessions" ("TokenHash");
                CREATE INDEX IF NOT EXISTS "IX_UserSessions_UserId" ON "UserSessions" ("UserId");
                """).ConfigureAwait(false);
            try
            {
                await db.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE IF NOT EXISTS "LeagueLiveIndexes" (
                        "LeagueId" TEXT NOT NULL CONSTRAINT "PK_LeagueLiveIndexes" PRIMARY KEY,
                        "LiveMatchCount" INTEGER NOT NULL,
                        "LiveNetsCount" INTEGER NOT NULL,
                        "UpdatedAtUtc" TEXT NOT NULL
                    );
                    """).ConfigureAwait(false);
            }
            catch { /* already exists */ }
        }
    }

    private static async Task EnsureDefaultUsersAsync(MasterDbContext db, IConfiguration config, ILogger logger)
    {
        var hasher = new PasswordHasher<AppUser>();

        async Task EnsureUser(string username, string password, AppRole role, Guid? leagueId)
        {
            if (await db.Users.AnyAsync(u => u.Username == username).ConfigureAwait(false))
                return;
            var user = new AppUser
            {
                Username = username,
                Role = role,
                LeagueId = leagueId,
                IsActive = true,
                CreatedAtUtc = DateTime.Now
            };
            user.PasswordHash = hasher.HashPassword(user, password);
            db.Users.Add(user);
            await db.SaveChangesAsync().ConfigureAwait(false);
        }

        await EnsureUser("user", "user123", AppRole.Guest, null).ConfigureAwait(false);
        // Role value 3 was GroundOwner; remove those legacy accounts on upgrade.
        await db.Users.Where(u => (byte)u.Role == 3)
            .ExecuteDeleteAsync().ConfigureAwait(false);
        await EnsureSoleSuperAdminAsync(db, hasher, config, logger).ConfigureAwait(false);

        var guest = await db.Users.FirstOrDefaultAsync(u => u.Username == "user").ConfigureAwait(false);
        if (guest is not null)
        {
            guest.Role = AppRole.Guest;
            guest.LeagueId = null;
            guest.IsActive = true;
            await db.SaveChangesAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Keeps HassanAnas as the only SuperAdmin. The password is never hard-coded:
    /// set "Bootstrap:SuperAdminPassword" (env var Bootstrap__SuperAdminPassword) to set or
    /// reset it, then remove the setting. Without it, an existing password is left alone and a
    /// brand-new install gets a random one written to the log once.
    /// </summary>
    private static async Task EnsureSoleSuperAdminAsync(
        MasterDbContext db, PasswordHasher<AppUser> hasher, IConfiguration config, ILogger logger)
    {
        const string username = PlatformAdmin.Username;
        var configured = config["Bootstrap:SuperAdminPassword"];

        var existing = await db.Users.FirstOrDefaultAsync(u => u.Username == username).ConfigureAwait(false);
        var revokeSessionsFor = (Guid?)null;
        if (existing is null)
        {
            var password = configured;
            if (string.IsNullOrWhiteSpace(password))
            {
                password = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(12));
                logger.LogWarning(
                    "Created SuperAdmin '{User}' with a one-time random password: {Password} — sign in and store it safely.",
                    username, password);
            }

            var user = new AppUser
            {
                Username = username,
                Role = AppRole.SuperAdmin,
                LeagueId = null,
                IsActive = true,
                CreatedAtUtc = DateTime.Now
            };
            user.PasswordHash = hasher.HashPassword(user, password);
            db.Users.Add(user);
        }
        else
        {
            existing.Role = AppRole.SuperAdmin;
            existing.LeagueId = null;
            existing.IsActive = true;
            if (!string.IsNullOrWhiteSpace(configured)
                && hasher.VerifyHashedPassword(existing, existing.PasswordHash, configured) == PasswordVerificationResult.Failed)
            {
                existing.PasswordHash = hasher.HashPassword(existing, configured);
                revokeSessionsFor = existing.Id;
                logger.LogWarning("SuperAdmin password was reset from Bootstrap:SuperAdminPassword. Remove that setting now.");
            }
        }

        var others = await db.Users
            .Where(u => u.Role == AppRole.SuperAdmin)
            .ToListAsync()
            .ConfigureAwait(false);
        foreach (var other in others)
        {
            if (string.Equals(other.Username, username, StringComparison.OrdinalIgnoreCase))
                continue;
            other.Role = AppRole.User;
            other.IsActive = false;
        }

        await db.SaveChangesAsync().ConfigureAwait(false);

        if (revokeSessionsFor is Guid id)
            await db.UserSessions.Where(sess => sess.UserId == id).ExecuteDeleteAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// SuperAdmin no longer owns league sports data. Remap CreatedBy / StartedBy to Hassan (JPAdmin).
    /// </summary>
    private static async Task RemapSuperAdminOwnershipAsync(MasterDbContext master, LeagueDatabaseManager dbManager)
    {
        var jpAdminId = Guid.Parse("CBCE4628-3F25-41D3-86DA-96E3419B3585");
        var superIds = await master.Users.AsNoTracking()
            .Where(u => u.Role == AppRole.SuperAdmin)
            .Select(u => u.Id)
            .ToListAsync()
            .ConfigureAwait(false);
        if (superIds.Count == 0)
            return;

        // Ensure JPAdmin account exists / keeps this id when present.
        var jpAdmin = await master.Users.FirstOrDefaultAsync(u => u.Id == jpAdminId).ConfigureAwait(false);
        if (jpAdmin is null)
        {
            jpAdmin = await master.Users
                .FirstOrDefaultAsync(u => u.Username == "JPAdmin" || u.Username == "Hassan")
                .ConfigureAwait(false);
        }

        if (jpAdmin is null)
            return; // nothing safe to remap onto

        if (jpAdmin.Id != jpAdminId)
            jpAdminId = jpAdmin.Id;

        var leagues = await master.Leagues.AsNoTracking()
            .Where(l => l.IsActive)
            .Select(l => l.Id)
            .ToListAsync()
            .ConfigureAwait(false);

        foreach (var leagueId in leagues)
        {
            try
            {
                await using var leagueDb = dbManager.CreateForLeague(leagueId);
                await leagueDb.VenueBookings.IgnoreQueryFilters()
                    .Where(b => superIds.Contains(b.CreatedByUserId))
                    .ExecuteUpdateAsync(s => s.SetProperty(b => b.CreatedByUserId, jpAdminId))
                    .ConfigureAwait(false);
                await leagueDb.Expenses.IgnoreQueryFilters()
                    .Where(e => superIds.Contains(e.CreatedByUserId))
                    .ExecuteUpdateAsync(s => s.SetProperty(e => e.CreatedByUserId, jpAdminId))
                    .ConfigureAwait(false);
                await leagueDb.Matches
                    .Where(m => m.StartedByUserId != null && superIds.Contains(m.StartedByUserId!.Value))
                    .ExecuteUpdateAsync(s => s.SetProperty(m => m.StartedByUserId, (Guid?)jpAdminId))
                    .ConfigureAwait(false);
            }
            catch
            {
                /* league catalog missing / offline — skip */
            }
        }
    }

    private static async Task DeleteLegacyPublicUsersAsync(MasterDbContext db)
    {
        // Role byte 4 = removed PublicUser. Hard-delete so they cannot sign in.
        var publicUsers = await db.Users
            .Where(u => (byte)u.Role == 4)
            .ToListAsync()
            .ConfigureAwait(false);
        if (publicUsers.Count == 0)
            return;
        db.Users.RemoveRange(publicUsers);
        await db.SaveChangesAsync().ConfigureAwait(false);
    }
}
