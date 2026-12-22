using BrainMemo.BuildingBlocks.Abstractions.Email;
using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.BuildingBlocks.Abstractions.Modules;
using BrainMemo.Content.Contracts.Events;
using BrainMemo.Course.Contracts.Events;
using BrainMemo.Identity.Contracts.Events;
using BrainMemo.Learning.Contracts.Events;
using BrainMemo.Notification.Application.Abstractions;
using BrainMemo.Notification.Application.Email;
using BrainMemo.Notification.Application.EventHandlers;
using BrainMemo.Notification.Application.Options;
using BrainMemo.Notification.Infrastructure.Background;
using BrainMemo.Notification.Infrastructure.Email;
using BrainMemo.Notification.Infrastructure.Options;
using BrainMemo.Notification.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace BrainMemo.Notification.Infrastructure;

/// <summary>
/// Registers Notification persistence, SMTP email sender, templates, Identity email event handlers,
/// and persistent retry background worker into the BrainMemo host container.
/// </summary>
public sealed class NotificationModule : IModule
{
    private const string FallbackDevConnectionString =
        "Server=localhost;Port=3307;Database=brainmemo_lms;User=brainmemo;Password=brainmemo_dev_pw;SslMode=None;AllowPublicKeyRetrieval=True;";

    public string Name => "Notification";

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<NotificationOptions>(configuration.GetSection(NotificationOptions.SectionName));
        services.Configure<SmtpOptions>(configuration.GetSection(SmtpOptions.SectionName));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<NotificationOptions>, NotificationOptionsValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<SmtpOptions>, SmtpOptionsValidator>());

        string? connectionString = configuration.GetConnectionString("Default");
        string resolvedConnectionString = string.IsNullOrWhiteSpace(connectionString)
            ? FallbackDevConnectionString
            : connectionString;

        services.AddDbContext<NotificationDbContext>(options =>
            options.UseMySql(
                resolvedConnectionString,
                NotificationDbContext.DefaultMySqlServerVersion));

        services.AddScoped<IEmailDeliveryRepository, EmailDeliveryRepository>();
        services.AddScoped<INotificationRepository, NotificationRepository>();
        services.AddScoped<IAnnouncementRepository, AnnouncementRepository>();
        services.TryAddSingleton<IEmailTemplateRenderer, EmailTemplateRenderer>();
        services.TryAddSingleton<IEmailRetryDelay, SystemEmailRetryDelay>();
        services.TryAddSingleton<IEmailSender, SmtpEmailSender>();

        services.AddScoped<TokenEmailDeliveryCoordinator>();
        services.AddScoped<AccountLockedHandler>();
        services.AddScoped<IAccountLockedEmailProcessor, AccountLockedEmailRetryProcessor>();

        services.AddScoped<IIntegrationEventHandler<EmailVerificationRequested>, EmailVerificationRequestedHandler>();
        services.AddScoped<IIntegrationEventHandler<PasswordResetRequested>, PasswordResetRequestedHandler>();
        services.AddScoped<IIntegrationEventHandler<AccountLocked>>(sp => sp.GetRequiredService<AccountLockedHandler>());

        services.TryAddSingleton<AccountLockedEmailRetryWorker>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, AccountLockedEmailRetryWorker>(
            sp => sp.GetRequiredService<AccountLockedEmailRetryWorker>()));

        services.AddScoped<IIntegrationEventHandler<EnrollmentChanged>, EnrollmentChangedEventHandler>();
        services.AddScoped<IIntegrationEventHandler<CommentCreated>, CommentCreatedEventHandler>();
        services.AddScoped<IIntegrationEventHandler<ChapterPublished>, ChapterPublishedEventHandler>();
        services.AddScoped<IIntegrationEventHandler<BrainMemo.Course.Contracts.Events.CourseApprovalDecided>, CourseApprovalDecidedEventHandler>();
        services.AddScoped<IIntegrationEventHandler<BrainMemo.Messaging.Contracts.Events.NewMessageReceived>, NewMessageReceivedEventHandler>();
    }
}
