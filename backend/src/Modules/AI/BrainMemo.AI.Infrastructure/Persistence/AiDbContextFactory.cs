using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BrainMemo.AI.Infrastructure.Persistence;

/// <summary>
/// Design-time factory enabling <c>dotnet ef migrations</c> for <see cref="AiDbContext"/> without host secrets.
/// </summary>
internal sealed class AiDbContextFactory : IDesignTimeDbContextFactory<AiDbContext>
{
    private const string DesignTimeConnectionString =
        "Server=localhost;Port=3307;Database=brainmemo_lms;User=brainmemo;Password=brainmemo_dev_pw;SslMode=None;AllowPublicKeyRetrieval=True;";

    public AiDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<AiDbContext> optionsBuilder = new();
        optionsBuilder.UseMySql(DesignTimeConnectionString, AiDbContext.DefaultMySqlServerVersion);
        return new AiDbContext(optionsBuilder.Options);
    }
}
