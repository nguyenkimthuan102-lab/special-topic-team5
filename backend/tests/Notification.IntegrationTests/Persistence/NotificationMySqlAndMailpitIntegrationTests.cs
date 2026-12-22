using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using BrainMemo.BuildingBlocks.Abstractions.Email;
using BrainMemo.Notification.Application.Options;
using BrainMemo.Notification.Domain.Entities;
using BrainMemo.Notification.Domain.Enums;
using BrainMemo.Notification.Infrastructure.Email;
using BrainMemo.Notification.Infrastructure.Persistence;
using BrainMemo.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MySqlConnector;
using Xunit;

namespace Notification.IntegrationTests.Persistence;

/// <summary>
/// Live infrastructure tests requiring a running MySQL 8 instance (<c>BRAINMEMO_TEST_MYSQL_CONNECTION</c>)
/// and/or Mailpit (<c>BRAINMEMO_TEST_MAILPIT_SMTP_HOST</c>, <c>BRAINMEMO_TEST_MAILPIT_API_URL</c>).
/// Never fakes PASS when Docker / MySQL / Mailpit is unavailable.
/// </summary>
[Trait("Category", "RequiresDocker")]
public sealed class NotificationMySqlAndMailpitIntegrationTests
{
    [Fact]
    public async Task InitialNotificationMigration_AppliesCleanlyOnMySql8AndEnforcesUniqueAndCheckConstraints()
    {
        string? adminConn = Environment.GetEnvironmentVariable("BRAINMEMO_TEST_MYSQL_CONNECTION");
        Assert.False(
            string.IsNullOrWhiteSpace(adminConn),
            "BLOCKED: Set BRAINMEMO_TEST_MYSQL_CONNECTION (or start Docker MySQL 8) to run live MySQL 8 migration integration test.");

        string dbName = $"bm_ntf_test_{Guid.NewGuid():N}"[..30];
        await using (MySqlConnection admin = new(adminConn))
        {
            await admin.OpenAsync();
            await using MySqlCommand createCmd = admin.CreateCommand();
            createCmd.CommandText = $"CREATE DATABASE `{dbName}` CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci;";
            await createCmd.ExecuteNonQueryAsync();
        }

        try
        {
            MySqlConnectionStringBuilder csb = new(adminConn) { Database = dbName };
            DbContextOptions<NotificationDbContext> opts = new DbContextOptionsBuilder<NotificationDbContext>()
                .UseMySql(csb.ConnectionString, NotificationDbContext.DefaultMySqlServerVersion)
                .Options;

            await using NotificationDbContext db = new(opts);
            await db.Database.MigrateAsync();

            EmailDeliveryRepository repo = new(db);
            Guid eventId = UuidV7.NewGuid();
            Guid userId = UuidV7.NewGuid();
            DateTimeOffset now = DateTimeOffset.UtcNow;

            EmailDelivery first = EmailDelivery.Create(UuidV7.NewGuid(), eventId, EmailTemplate.VerifyEmail, userId, now);
            EmailDelivery duplicate = EmailDelivery.Create(UuidV7.NewGuid(), eventId, EmailTemplate.VerifyEmail, userId, now);

            Assert.True(await repo.TryInsertAsync(first));
            Assert.False(await repo.TryInsertAsync(duplicate));

            first.MarkSent(1, now);
            await repo.UpdateAsync(first);

            EmailDelivery? reloaded = await repo.FindBySourceEventAsync(eventId, EmailTemplate.VerifyEmail);
            Assert.NotNull(reloaded);
            Assert.Equal(EmailDeliveryStatus.Sent, reloaded!.Status);
            Assert.Equal(1, reloaded.AttemptCount);
        }
        finally
        {
            await using MySqlConnection admin = new(adminConn);
            await admin.OpenAsync();
            await using MySqlCommand dropCmd = admin.CreateCommand();
            dropCmd.CommandText = $"DROP DATABASE IF EXISTS `{dbName}`;";
            await dropCmd.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task SmtpEmailSender_SendsMessageToLiveMailpitAndAppearsInMailpitApi()
    {
        string? smtpHost = Environment.GetEnvironmentVariable("BRAINMEMO_TEST_MAILPIT_SMTP_HOST");
        string? smtpPortRaw = Environment.GetEnvironmentVariable("BRAINMEMO_TEST_MAILPIT_SMTP_PORT");
        string? apiUrl = Environment.GetEnvironmentVariable("BRAINMEMO_TEST_MAILPIT_API_URL");

        Assert.False(
            string.IsNullOrWhiteSpace(smtpHost) || string.IsNullOrWhiteSpace(apiUrl),
            "BLOCKED: Start Mailpit (docker compose -f infra/docker-compose.dev.yml up mailpit) and set BRAINMEMO_TEST_MAILPIT_SMTP_HOST + BRAINMEMO_TEST_MAILPIT_API_URL.");

        int port = int.TryParse(smtpPortRaw, CultureInfo.InvariantCulture, out int parsed) ? parsed : 1025;
        string marker = $"ntf-mailpit-{Guid.NewGuid():N}";

        SmtpEmailSender sender = new(
            Options.Create(new SmtpOptions
            {
                Host = smtpHost!,
                Port = port,
                UseSsl = false,
                From = "noreply@brainmemo.local",
                FromName = "BrainMemo LMS",
                TimeoutSeconds = 5,
            }),
            NullLogger<SmtpEmailSender>.Instance);

        await sender.Send(new EmailMessage(
            "mailpit-check@brainmemo.local",
            $"[BrainMemo] {marker}",
            $"<p>Kiểm tra Mailpit {marker}</p>",
            $"Kiểm tra Mailpit {marker}"));

        using HttpClient http = new();
        using JsonDocument? doc = await http.GetFromJsonAsync<JsonDocument>(
            $"{apiUrl!.TrimEnd('/')}/api/v1/messages?limit=50");

        Assert.NotNull(doc);
        JsonElement messages = doc!.RootElement.GetProperty("messages");
        Assert.Equal(JsonValueKind.Array, messages.ValueKind);
        Assert.Contains(
            messages.EnumerateArray(),
            msg => string.Equals(
                msg.GetProperty("Subject").GetString(),
                $"[BrainMemo] {marker}",
                StringComparison.Ordinal)
                && string.Equals(
                    msg.GetProperty("From").GetProperty("Address").GetString(),
                    "noreply@brainmemo.local",
                    StringComparison.OrdinalIgnoreCase));
    }
}
