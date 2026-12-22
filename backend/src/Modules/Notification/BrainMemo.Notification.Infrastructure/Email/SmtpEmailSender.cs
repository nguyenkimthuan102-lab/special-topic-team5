using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using BrainMemo.BuildingBlocks.Abstractions.Email;
using BrainMemo.Notification.Application.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BrainMemo.Notification.Infrastructure.Email;

/// <summary>
/// SMTP / Mailpit implementation of <see cref="IEmailSender"/> using <see cref="SmtpClient"/>.
/// Connects lazily on send so host startup does not depend on SMTP server availability,
/// and never logs message bodies, tokens, or SMTP credentials (NFR-04).
/// </summary>
public sealed class SmtpEmailSender(
    IOptions<SmtpOptions> options,
    ILogger<SmtpEmailSender> logger) : IEmailSender
{
    private readonly SmtpOptions _options = (options ?? throw new ArgumentNullException(nameof(options))).Value;

    public async Task Send(EmailMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (string.IsNullOrWhiteSpace(message.ToEmail))
        {
            throw new ArgumentException("Recipient email address cannot be empty.", nameof(message));
        }

        if (string.IsNullOrWhiteSpace(message.Subject))
        {
            throw new ArgumentException("Email subject cannot be empty.", nameof(message));
        }

        if (string.IsNullOrWhiteSpace(message.HtmlBody) && string.IsNullOrWhiteSpace(message.TextBody))
        {
            throw new ArgumentException("Email body cannot be empty.", nameof(message));
        }

        if (string.IsNullOrWhiteSpace(_options.Host) || _options.Port is <= 0 or > 65535)
        {
            throw new InvalidOperationException("SMTP host or port is not configured properly.");
        }

        if (string.IsNullOrWhiteSpace(_options.From))
        {
            throw new InvalidOperationException("SMTP sender address (Smtp:From) is not configured.");
        }

        using MailMessage mailMessage = BuildMailMessage(message);
        using SmtpClient client = CreateClient();

        logger.LogDebug(
            "Sending email via SMTP {Host}:{Port} (UseSsl={UseSsl}, HasAuth={HasAuth}).",
            _options.Host,
            _options.Port,
            _options.UseSsl,
            !string.IsNullOrWhiteSpace(_options.Username));

        await client.SendMailAsync(mailMessage, ct).ConfigureAwait(false);
    }

    internal MailMessage BuildMailMessage(EmailMessage message)
    {
        MailAddress from = string.IsNullOrWhiteSpace(_options.FromName)
            ? new MailAddress(_options.From.Trim())
            : new MailAddress(_options.From.Trim(), _options.FromName.Trim(), Encoding.UTF8);

        MailAddress to = string.IsNullOrWhiteSpace(message.ToName)
            ? new MailAddress(message.ToEmail.Trim())
            : new MailAddress(message.ToEmail.Trim(), message.ToName.Trim(), Encoding.UTF8);

        MailMessage mail = new(from, to)
        {
            Subject = message.Subject.Trim(),
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8,
        };

        if (!string.IsNullOrWhiteSpace(message.TextBody) && !string.IsNullOrWhiteSpace(message.HtmlBody))
        {
            mail.Body = message.TextBody;
            mail.IsBodyHtml = false;
            mail.AlternateViews.Add(
                AlternateView.CreateAlternateViewFromString(message.TextBody, Encoding.UTF8, MediaTypeNames.Text.Plain));
            mail.AlternateViews.Add(
                AlternateView.CreateAlternateViewFromString(message.HtmlBody, Encoding.UTF8, MediaTypeNames.Text.Html));
        }
        else if (!string.IsNullOrWhiteSpace(message.HtmlBody))
        {
            mail.Body = message.HtmlBody;
            mail.IsBodyHtml = true;
        }
        else
        {
            mail.Body = message.TextBody ?? string.Empty;
            mail.IsBodyHtml = false;
        }

        return mail;
    }

    private SmtpClient CreateClient()
    {
        SmtpClient client = new(_options.Host.Trim(), _options.Port)
        {
            DeliveryMethod = SmtpDeliveryMethod.Network,
            EnableSsl = _options.UseSsl,
            Timeout = _options.GetNormalizedTimeoutMs(),
            UseDefaultCredentials = false,
        };

        if (!string.IsNullOrWhiteSpace(_options.Username))
        {
            client.Credentials = new NetworkCredential(_options.Username, _options.Password ?? string.Empty);
        }

        return client;
    }
}
