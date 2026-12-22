using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BrainMemo.Notification.Infrastructure.Persistence;

/// <summary>
/// Design-time factory enabling <c>dotnet ef migrations</c> for <see cref="NotificationDbContext"/> without host secrets.
/// </summary>
internal sealed class NotificationDbContextFactory : IDesignTimeDbContextFactory<NotificationDbContext>
{
    private const string DesignTimeConnectionString =
        "Server=localhost;Port=3307;Database=brainmemo_lms;User=brainmemo;Password=brainmemo_dev_pw;SslMode=None;AllowPublicKeyRetrieval=True;";

    public NotificationDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<NotificationDbContext> optionsBuilder = new();
        optionsBuilder.UseMySql(DesignTimeConnectionString, NotificationDbContext.DefaultMySqlServerVersion);
        return new NotificationDbContext(optionsBuilder.Options);
    }
}
