using BrainMemo.Notification.Domain.Entities;
using BrainMemo.Notification.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Notification.IntegrationTests.Persistence;

/// <summary>
/// Verifies <see cref="NotificationDbContext"/> table/column/constraint mapping and the <c>InitialNotification</c>
/// EF Core migration script against <c>db/schema.sql</c> without requiring Docker.
/// </summary>
public sealed class NotificationSchemaAndMigrationTests
{
    private const string DesignTimeConnectionString =
        "Server=localhost;Port=3307;Database=brainmemo_lms;User=brainmemo;Password=brainmemo_dev_pw;SslMode=None;AllowPublicKeyRetrieval=True;";

    private static NotificationDbContext CreateMySqlModelContext()
    {
        DbContextOptions<NotificationDbContext> options = new DbContextOptionsBuilder<NotificationDbContext>()
            .UseMySql(DesignTimeConnectionString, NotificationDbContext.DefaultMySqlServerVersion)
            .Options;
        return new NotificationDbContext(options);
    }

    [Fact]
    public void NotificationDbContext_MapsOnlyThreeNtfTablesWithExactIndexesAndConstraints()
    {
        using NotificationDbContext db = CreateMySqlModelContext();
        IModel designModel = db.GetService<IDesignTimeModel>().Model;

        IEntityType[] entityTypes = designModel.GetEntityTypes().ToArray();
        Assert.Equal(3, entityTypes.Length);

        string[] tables = entityTypes
            .Select(e => e.GetTableName()!)
            .OrderBy(static n => n, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["ntf_announcement", "ntf_email_delivery", "ntf_notification"], tables);

        IEntityType emailDelivery = designModel.FindEntityType(typeof(EmailDelivery))!;
        Assert.Contains(emailDelivery.GetIndexes(), i => i.IsUnique && i.GetDatabaseName() == "uk_ntf_email_event_template");
        Assert.Contains(emailDelivery.GetIndexes(), i => !i.IsUnique && i.GetDatabaseName() == "ix_ntf_email_retry");
        Assert.Contains(emailDelivery.GetCheckConstraints(), c => c.Name == "ck_ntf_email_token_templates");
        Assert.Contains(emailDelivery.GetCheckConstraints(), c => c.Name == "ck_ntf_email_sent");

        IEntityType notification = designModel.FindEntityType(typeof(NotificationItem))!;
        Assert.Contains(notification.GetIndexes(), i => i.IsUnique && i.GetDatabaseName() == "uk_ntf_notification_event_recipient");
        Assert.Contains(notification.GetIndexes(), i => i.GetDatabaseName() == "ix_ntf_notification_inbox");
        Assert.Contains(notification.GetIndexes(), i => i.GetDatabaseName() == "ix_ntf_notification_unread");
        Assert.Contains(notification.GetCheckConstraints(), c => c.Name == "ck_ntf_notification_announcement");
        Assert.Contains(notification.GetForeignKeys(), fk => fk.GetConstraintName() == "fk_ntf_notification_announcement");

        IEntityType announcement = designModel.FindEntityType(typeof(Announcement))!;
        Assert.Contains(announcement.GetIndexes(), i => i.GetDatabaseName() == "ix_ntf_announcement_dispatch");
    }

    [Fact]
    public void InitialNotificationMigration_ExistsHasNoPendingModelChangesAndGeneratesValidMySqlDdl()
    {
        using NotificationDbContext db = CreateMySqlModelContext();

        IEnumerable<string> migrations = db.Database.GetMigrations();
        Assert.Contains(migrations, m => m.EndsWith("_InitialNotification", StringComparison.Ordinal));
        Assert.False(db.Database.HasPendingModelChanges(), "NotificationDbContext has unmigrated model changes.");

        IMigrator migrator = db.GetService<IMigrator>();
        string sql = migrator.GenerateScript();

        Assert.Contains("CREATE TABLE `ntf_announcement`", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE `ntf_notification`", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE `ntf_email_delivery`", sql, StringComparison.Ordinal);
        Assert.Contains("uk_ntf_email_event_template", sql, StringComparison.Ordinal);
        Assert.Contains("ck_ntf_email_token_templates", sql, StringComparison.Ordinal);
        Assert.Contains("ck_ntf_email_sent", sql, StringComparison.Ordinal);
        Assert.Contains("fk_ntf_notification_announcement", sql, StringComparison.Ordinal);
    }
}
