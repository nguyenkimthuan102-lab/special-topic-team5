namespace BrainMemo.Notification.Domain.Enums;

/// <summary>
/// Email delivery tracking status matching <c>ntf_email_delivery.status</c>.
/// </summary>
public enum EmailDeliveryStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2,
}

public static class EmailDeliveryStatusExtensions
{
    public static string ToDatabaseValue(this EmailDeliveryStatus status) => status switch
    {
        EmailDeliveryStatus.Pending => "PENDING",
        EmailDeliveryStatus.Sent => "SENT",
        EmailDeliveryStatus.Failed => "FAILED",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported email delivery status."),
    };

    public static EmailDeliveryStatus ParseEmailDeliveryStatus(string value) => value switch
    {
        "PENDING" => EmailDeliveryStatus.Pending,
        "SENT" => EmailDeliveryStatus.Sent,
        "FAILED" => EmailDeliveryStatus.Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown email delivery status value."),
    };
}
