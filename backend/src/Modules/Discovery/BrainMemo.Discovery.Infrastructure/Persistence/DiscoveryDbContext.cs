using BrainMemo.Discovery.Domain.Entities;
using BrainMemo.Discovery.Infrastructure.Persistence.Converters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BrainMemo.Discovery.Infrastructure.Persistence;

/// <summary>
/// Discovery module DbContext owning exclusively <c>dsc_*</c> tables (no Outbox per ADR-02).
/// </summary>
public sealed class DiscoveryDbContext : DbContext
{
    public static readonly MySqlServerVersion DefaultMySqlServerVersion = new(new Version(8, 0, 36));

    public DiscoveryDbContext(DbContextOptions<DiscoveryDbContext> options)
        : base(options)
    {
    }

    public DbSet<CourseEntry> CourseEntries => Set<CourseEntry>();
    public DbSet<CourseActivityFact> CourseActivityFacts => Set<CourseActivityFact>();
    public DbSet<SearchHistoryEntry> SearchHistories => Set<SearchHistoryEntry>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        base.ConfigureConventions(configurationBuilder);

        configurationBuilder.Properties<Guid>()
            .HaveColumnType("binary(16)")
            .HaveConversion<BigEndianGuidBytesConverter>();

        configurationBuilder.Properties<Guid?>()
            .HaveColumnType("binary(16)")
            .HaveConversion<NullableBigEndianGuidBytesConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DiscoveryDbContext).Assembly);
    }
}

public sealed class DiscoveryDbContextFactory : IDesignTimeDbContextFactory<DiscoveryDbContext>
{
    private const string DefaultDesignTimeConnectionString =
        "Server=localhost;Port=3307;Database=brainmemo_lms;User=brainmemo;Password=brainmemo_dev_pw;SslMode=None;AllowPublicKeyRetrieval=True;";

    public DiscoveryDbContext CreateDbContext(string[] args)
    {
        string? envConnection = Environment.GetEnvironmentVariable("ConnectionStrings__Default");
        string connectionString = string.IsNullOrWhiteSpace(envConnection)
            ? DefaultDesignTimeConnectionString
            : envConnection;

        DbContextOptionsBuilder<DiscoveryDbContext> optionsBuilder = new();
        optionsBuilder.UseMySql(connectionString, DiscoveryDbContext.DefaultMySqlServerVersion);
        return new DiscoveryDbContext(optionsBuilder.Options);
    }
}
