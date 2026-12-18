using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using JPL.Data;
using JPL.Domain;

namespace JPL.Services;

/// <summary>Selects an isolated SQLite file for each signed-in account.</summary>
public interface IAccountDatabaseScope
{
    Guid? UserId { get; }
    AppRole? Role { get; }
    string GetConnectionString();
    void Set(Guid userId, AppRole role);
    void Clear();
}

public sealed class AccountDatabaseScope : IAccountDatabaseScope, IDisposable
{
    private readonly object _gate = new();
    private Guid? _userId;
    private AppRole? _role;
    private SqliteConnection? _sessionAnchor;
    private string? _sessionConnectionString;
    public Guid? UserId { get { lock (_gate) return _userId; } }
    public AppRole? Role { get { lock (_gate) return _role; } }

    public string GetConnectionString()
    {
        lock (_gate)
        {
            if (_role is AppRole role && role != AppRole.Admin)
                return _sessionConnectionString!;
            var path = DbBootstrap.GetDatabasePath(_role == AppRole.Admin ? _userId : null);
            // Private cache + WAL: background Sync can write while pages read. Shared cache
            // serialises on table locks ("database table is locked") that busy_timeout cannot retry.
            return new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Private
            }.ToString();
        }
    }

    public void Set(Guid userId, AppRole role)
    {
        if (userId == Guid.Empty)
            throw new ArgumentException("A signed-in account must have a valid user id.", nameof(userId));
        lock (_gate)
        {
            if (_userId == userId && _role == role)
                return;
            ClearSessionStore();
            _userId = userId;
            _role = role;
            if (role != AppRole.Admin)
            {
                var name = $"jpl-session-{Guid.NewGuid():N}";
                _sessionConnectionString = new SqliteConnectionStringBuilder
                {
                    DataSource = name,
                    Mode = SqliteOpenMode.Memory,
                    Cache = SqliteCacheMode.Shared
                }.ToString();
                _sessionAnchor = new SqliteConnection(_sessionConnectionString);
                _sessionAnchor.Open();
            }
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            ClearSessionStore();
            _userId = null;
            _role = null;
        }
    }

    public void Dispose() => Clear();

    private void ClearSessionStore()
    {
        try { _sessionAnchor?.Dispose(); }
        catch { /* session teardown must always complete */ }
        _sessionAnchor = null;
        _sessionConnectionString = null;
    }
}

public sealed class AccountScopedDbContextFactory(
    IAccountDatabaseScope scope,
    ILeagueContext league) : IDbContextFactory<JplDbContext>
{
    public JplDbContext CreateDbContext()
        => new(SqliteContextOptions.For(scope.GetConnectionString()), league);

    public Task<JplDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(CreateDbContext());
    }
}

/// <summary>The shared pre-login database that stores the offline credential cache.</summary>
public interface IMasterJplDbContextFactory : IDbContextFactory<JplDbContext> { }

public sealed class MasterJplDbContextFactory(ILeagueContext league) : IMasterJplDbContextFactory
{
    public JplDbContext CreateDbContext()
    {
        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = DbBootstrap.GetDatabasePath(),
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private
        };
        return new JplDbContext(SqliteContextOptions.For(csb.ToString()), league);
    }

    public Task<JplDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(CreateDbContext());
    }
}

/// <summary>
/// Builds EF options once per connection string (they are immutable) and applies the
/// per-connection PRAGMAs SQLite does not persist in the file.
/// </summary>
internal static class SqliteContextOptions
{
    private static readonly ConcurrentDictionary<string, DbContextOptions<JplDbContext>> Cache = new(StringComparer.Ordinal);

    public static DbContextOptions<JplDbContext> For(string connectionString)
        => Cache.GetOrAdd(connectionString, cs => new DbContextOptionsBuilder<JplDbContext>()
            .UseSqlite(cs)
            .AddInterceptors(SqlitePragmaInterceptor.Instance)
            .Options);
}

/// <summary>
/// journal_mode=WAL is stored in the database file, but synchronous and busy_timeout reset on
/// every new connection. Without this, every save (each ball while scoring) ran with
/// synchronous=FULL — an extra disk flush per commit.
/// </summary>
internal sealed class SqlitePragmaInterceptor : DbConnectionInterceptor
{
    public static readonly SqlitePragmaInterceptor Instance = new();
    private const string Pragmas = "PRAGMA synchronous=NORMAL; PRAGMA busy_timeout=8000;";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = Pragmas;
        cmd.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = Pragmas;
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
