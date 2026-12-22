using BrainMemo.Notification.Application.Options;
using Microsoft.Extensions.Options;

namespace BrainMemo.Notification.Infrastructure.Options;

internal sealed class NotificationOptionsValidator : IValidateOptions<NotificationOptions>
{
    public ValidateOptionsResult Validate(string? name, NotificationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> errors = [];
        if (string.IsNullOrWhiteSpace(options.FrontendBaseUrl)
            || !Uri.TryCreate(options.FrontendBaseUrl, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            errors.Add("Notification:FrontendBaseUrl must be an absolute HTTP or HTTPS URL.");
        }

        if (options.InMemoryMaxAttempts < 1 || options.InMemoryMaxAttempts > 10)
        {
            errors.Add("Notification:InMemoryMaxAttempts must be between 1 and 10.");
        }

        if (options.PersistentMaxAttempts < 1 || options.PersistentMaxAttempts > 20)
        {
            errors.Add("Notification:PersistentMaxAttempts must be between 1 and 20.");
        }

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }
}

internal sealed class SmtpOptionsValidator : IValidateOptions<SmtpOptions>
{
    public ValidateOptionsResult Validate(string? name, SmtpOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> errors = [];
        if (options.Port is <= 0 or > 65535)
        {
            errors.Add("Smtp:Port must be between 1 and 65535.");
        }

        if (options.TimeoutSeconds is < 1 or > 60)
        {
            errors.Add("Smtp:TimeoutSeconds must be between 1 and 60.");
        }

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }
}
