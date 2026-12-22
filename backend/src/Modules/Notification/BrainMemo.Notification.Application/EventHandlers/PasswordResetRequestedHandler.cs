using BrainMemo.BuildingBlocks.Abstractions.Events;
using BrainMemo.Identity.Contracts.Events;
using BrainMemo.Notification.Application.Abstractions;
using BrainMemo.Notification.Application.Email;
using BrainMemo.Notification.Domain.Enums;

namespace BrainMemo.Notification.Application.EventHandlers;

/// <summary>
/// Handles Identity <see cref="PasswordResetRequested"/> events by rendering and delivering <c>RESET_PASSWORD</c>
/// with in-memory retries and zero raw-token persistence (FR-NTF-03, NFR-04).
/// </summary>
internal sealed class PasswordResetRequestedHandler(
    TokenEmailDeliveryCoordinator coordinator,
    IEmailTemplateRenderer templateRenderer)
    : IIntegrationEventHandler<PasswordResetRequested>
{
    public Task HandleAsync(PasswordResetRequested @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        return coordinator.DeliverAsync(
            @event.EventId,
            @event.UserId,
            EmailTemplate.ResetPassword,
            @event.RawToken,
            templateRenderer.RenderResetPassword,
            ct);
    }
}
