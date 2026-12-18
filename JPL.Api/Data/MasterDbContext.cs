using Microsoft.EntityFrameworkCore;
using JPL.Api.Models;
using JPL.Api.Services;

namespace JPL.Api.Data;

/// <summary>Cric360 platform database: users and league directory only.</summary>
public sealed class MasterDbContext : DbContext
{
    public MasterDbContext(DbContextOptions<MasterDbContext> options) : base(options)
    {
    }

    public DbSet<League> Leagues => Set<League>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<LeagueLiveIndex> LeagueLiveIndexes => Set<LeagueLiveIndex>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<LeagueSubscriptionPayment> LeagueSubscriptionPayments => Set<LeagueSubscriptionPayment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<League>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.DatabaseName).HasMaxLength(LeagueDatabaseManager.NameMaxLength);
            // Soft-deleted leagues are invisible to every query; use IgnoreQueryFilters() to see them.
            e.HasQueryFilter(x => !x.IsDeleted);
        });

        modelBuilder.Entity<AppUser>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Username).HasMaxLength(64).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(500).IsRequired();
            e.Property(x => x.WhatsAppNumber).HasMaxLength(30);
            e.HasIndex(x => x.Username).IsUnique();
            e.HasIndex(x => x.LeagueId);
        });

        modelBuilder.Entity<LeagueLiveIndex>(e =>
        {
            e.HasKey(x => x.LeagueId);
        });

        modelBuilder.Entity<LeagueSubscriptionPayment>(e =>
        {
            e.ToTable("LeagueSubscriptionPayments");
            e.HasKey(x => x.Id);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(8).IsRequired();
            e.Property(x => x.Method).HasMaxLength(40).IsRequired();
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.VoidReason).HasMaxLength(300);
            e.HasIndex(x => x.LeagueId);
        });

        modelBuilder.Entity<UserSession>(e =>
        {
            e.ToTable("UserSessions");
            e.HasKey(x => x.Id);
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.Device).HasMaxLength(120);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
        });

        SqlServerLocalDateTimes.Map(modelBuilder, (Database.ProviderName ?? "").Contains("SqlServer", StringComparison.OrdinalIgnoreCase));
    }
}
