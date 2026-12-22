using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.Identity.Contracts.Events;
using BrainMemo.Notification.Application.Abstractions;
using BrainMemo.Notification.Application.Email;
using BrainMemo.Notification.Domain.Enums;

namespace BrainMemo.Notification.Application.EventHandlers;

/// <summary>
/// Handles Identity <see cref="EmailVerificationRequested"/> events by rendering and delivering <c>VERIFY_EMAIL</c>
/// with in-memory retries and zero raw-token persistence (FR-NTF-03, NFR-04).
/// </summary>
internal sealed class EmailVerificationRequestedHandler(
    TokenEmailDeliveryCoordinator coordinator,
    IEmailTemplateRenderer templateRenderer)
    : IIntegrationEventHandler<EmailVerificationRequested>
{
    public Task HandleAsync(EmailVerificationRequested @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        return coordinator.DeliverAsync(
            @event.EventId,
            @event.UserId,
            EmailTemplate.VerifyEmail,
            @event.RawToken,
            templateRenderer.RenderVerifyEmail,
            ct);
    }
}
