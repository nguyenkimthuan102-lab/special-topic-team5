using System.Net.Mail;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using BrainMemo.Notification.Domain.Entities;

namespace BrainMemo.Notification.Application.Email;

/// <summary>
/// Scrubs raw tokens, verification/reset URLs, and credentials from error strings before DB/log storage (NFR-04).
/// </summary>
public static partial class SensitiveDataSanitizer
{
    [GeneratedRegex(@"(?i)(token|password|secret|apikey|api_key)\s*[=:]\s*[^\s&;""'<>]+", RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveQueryOrKeyValueRegex();

    public static string BuildSafeErrorSummary(Exception exception, string? rawTokenToRedact = null)
    {
        ArgumentNullException.ThrowIfNull(exception);

        string message = $"{exception.GetType().Name}: {exception.Message}";
        if (exception is SmtpException smtpEx)
        {
            message = $"SmtpException ({smtpEx.StatusCode}): {smtpEx.Message}";
        }

        return Sanitize(message, rawTokenToRedact);
    }

    public static string Sanitize(string? input, string? rawTokenToRedact = null)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return "Email delivery failed.";
        }

        string cleaned = input.Replace('\r', ' ').Replace('\n', ' ').Trim();

        if (!string.IsNullOrWhiteSpace(rawTokenToRedact))
        {
            cleaned = cleaned.Replace(rawTokenToRedact, "[REDACTED]", StringComparison.Ordinal);
            string escaped = Uri.EscapeDataString(rawTokenToRedact);
            if (!string.Equals(escaped, rawTokenToRedact, StringComparison.Ordinal))
            {
                cleaned = cleaned.Replace(escaped, "[REDACTED]", StringComparison.Ordinal);
            }
        }

        cleaned = SensitiveQueryOrKeyValueRegex().Replace(cleaned, "$1=[REDACTED]");

        return cleaned.Length <= EmailDelivery.MaxLastErrorLength
            ? cleaned
            : cleaned[..EmailDelivery.MaxLastErrorLength];
    }
}

/// <summary>
/// Classifies SMTP and network exceptions into transient (retryable) vs permanent (non-retryable).
/// </summary>
public static class SmtpErrorClassifier
{
    public static bool IsTransient(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is OperationCanceledException)
        {
            return false;
        }

        if (exception is TimeoutException or IOException or SocketException)
        {
            return true;
        }

        if (exception is SmtpException smtpEx)
        {
            if (smtpEx.InnerException is IOException or SocketException or TimeoutException)
            {
                return true;
            }

            return smtpEx.StatusCode switch
            {
                SmtpStatusCode.ServiceNotAvailable => true,
                SmtpStatusCode.ServiceClosingTransmissionChannel => true,
                SmtpStatusCode.MailboxBusy => true,
                SmtpStatusCode.LocalErrorInProcessing => true,
                SmtpStatusCode.InsufficientStorage => true,
                SmtpStatusCode.ClientNotPermitted => true,
                SmtpStatusCode.TransactionFailed => true,
                SmtpStatusCode.GeneralFailure => true,
                _ => false,
            };
        }

        return exception.InnerException is not null && IsTransient(exception.InnerException);
    }
}
