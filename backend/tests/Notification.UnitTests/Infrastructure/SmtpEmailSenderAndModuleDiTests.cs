using System.Net.Mail;
using System.Net.Mime;
using BrainMemo.BuildingBlocks.Abstractions.Email;
using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.BuildingBlocks.Infrastructure;
using BrainMemo.Identity.Contracts.Events;
using BrainMemo.Notification.Application.Abstractions;
using BrainMemo.Notification.Application.Options;
using BrainMemo.Notification.Infrastructure;
using BrainMemo.Notification.Infrastructure.Background;
using BrainMemo.Notification.Infrastructure.Email;
using BrainMemo.Notification.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Notification.UnitTests.Infrastructure;

public sealed class SmtpEmailSenderAndModuleDiTests
{
    [Fact]
    public void SmtpEmailSender_BuildsMultipartHtmlAndTextMailMessage()
    {
        SmtpOptions options = new()
        {
            Host = "localhost",
            Port = 1025,
            UseSsl = false,
            From = "noreply@brainmemo.local",
            FromName = "BrainMemo LMS",
            Username = "smtp-user",
            Password = "super-secret-smtp-password",
        };
        SmtpEmailSender sender = new(Options.Create(options), NullLogger<SmtpEmailSender>.Instance);

        using MailMessage mail = sender.BuildMailMessage(new EmailMessage(
            "learner@brainmemo.local",
            "[BrainMemo] Test",
            "<p>Xin chào</p>",
            "Xin chào",
            "Học viên"));

        Assert.Equal("noreply@brainmemo.local", mail.From?.Address);
        Assert.Equal("BrainMemo LMS", mail.From?.DisplayName);
        Assert.Equal("learner@brainmemo.local", Assert.Single(mail.To).Address);
        Assert.Equal("[BrainMemo] Test", mail.Subject);
        Assert.Equal(2, mail.AlternateViews.Count);
        Assert.Contains(mail.AlternateViews, v => v.ContentType.MediaType == MediaTypeNames.Text.Plain);
        Assert.Contains(mail.AlternateViews, v => v.ContentType.MediaType == MediaTypeNames.Text.Html);
        Assert.DoesNotContain("super-secret-smtp-password", options.ToString(), StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", options.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SmtpEmailSender_RejectsInvalidConfigurationAndMissingFields()
    {
        SmtpEmailSender badHostSender = new(
            Options.Create(new SmtpOptions { Host = "", Port = 1025, From = "noreply@brainmemo.local" }),
            NullLogger<SmtpEmailSender>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            badHostSender.Send(new EmailMessage("a@b.com", "Subj", "<p>Body</p>")));

        SmtpEmailSender validSender = new(
            Options.Create(new SmtpOptions { Host = "localhost", Port = 1025, From = "noreply@brainmemo.local" }),
            NullLogger<SmtpEmailSender>.Instance);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            validSender.Send(new EmailMessage("", "Subj", "<p>Body</p>")));
    }

    [Fact]
    public void NotificationModule_RegistersAllRequiredServicesAndEventHandlers()
    {
        IConfiguration configuration = new EmptyTestConfiguration();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddBuildingBlocksInfrastructure(typeof(NotificationModule).Assembly);

        NotificationModule module = new();
        module.RegisterServices(services, configuration);

        Assert.Contains(services, d => d.ServiceType == typeof(NotificationDbContext));
        Assert.Contains(services, d => d.ServiceType == typeof(IEmailDeliveryRepository));
        Assert.Contains(services, d => d.ServiceType == typeof(IEmailTemplateRenderer));
        Assert.Contains(services, d => d.ServiceType == typeof(IEmailSender) && d.ImplementationType == typeof(SmtpEmailSender));
        Assert.Contains(services, d => d.ServiceType == typeof(IIntegrationEventHandler<EmailVerificationRequested>));
        Assert.Contains(services, d => d.ServiceType == typeof(IIntegrationEventHandler<PasswordResetRequested>));
        Assert.Contains(services, d => d.ServiceType == typeof(IIntegrationEventHandler<AccountLocked>));
        Assert.Contains(services, d => d.ServiceType == typeof(IHostedService));
        Assert.Contains(services, d => d.ServiceType == typeof(AccountLockedEmailRetryWorker));
    }

    private sealed class EmptyTestConfiguration : IConfiguration
    {
        public string? this[string key] { get => null; set { } }
        public IEnumerable<IConfigurationSection> GetChildren() => [];
        public IChangeToken GetReloadToken() => new CancellationChangeToken(CancellationToken.None);
        public IConfigurationSection GetSection(string key) => new EmptySection(key);

        private sealed class EmptySection(string key) : IConfigurationSection
        {
            public string? this[string k] { get => null; set { } }
            public string Key => key;
            public string Path => key;
            public string? Value { get => null; set { } }
            public IEnumerable<IConfigurationSection> GetChildren() => [];
            public IChangeToken GetReloadToken() => new CancellationChangeToken(CancellationToken.None);
            public IConfigurationSection GetSection(string k) => new EmptySection($"{key}:{k}");
        }
    }
}
