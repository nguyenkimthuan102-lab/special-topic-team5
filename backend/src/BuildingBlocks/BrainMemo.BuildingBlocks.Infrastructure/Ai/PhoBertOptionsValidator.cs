using Microsoft.Extensions.Options;

namespace BrainMemo.BuildingBlocks.Infrastructure.Ai;

/// <summary>
/// Validates <see cref="PhoBertOptions"/> at startup without ever exposing secrets in validation messages.
/// </summary>
public sealed class PhoBertOptionsValidator : IValidateOptions<PhoBertOptions>
{
    public ValidateOptionsResult Validate(string? name, PhoBertOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> errors = [];

        if (string.IsNullOrWhiteSpace(options.BaseUrl)
            || !Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out Uri? baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            errors.Add("PhoBert:BaseUrl must be a valid absolute HTTP or HTTPS URL.");
        }
        else if (!string.IsNullOrEmpty(baseUri.UserInfo))
        {
            errors.Add("PhoBert:BaseUrl must not contain embedded credentials.");
        }

        if (options.TimeoutSeconds is < PhoBertOptions.MinTimeoutSeconds or > PhoBertOptions.MaxTimeoutSeconds)
        {
            errors.Add(
                $"PhoBert:TimeoutSeconds must be between {PhoBertOptions.MinTimeoutSeconds} and {PhoBertOptions.MaxTimeoutSeconds}.");
        }

        if (options.MaxRetries is < 0 or > PhoBertOptions.MaxAllowedRetries)
        {
            errors.Add($"PhoBert:MaxRetries must be between 0 and {PhoBertOptions.MaxAllowedRetries}.");
        }

        if (options.RetryBaseDelayMs is < 0 or > PhoBertOptions.MaxRetryBaseDelayMs)
        {
            errors.Add($"PhoBert:RetryBaseDelayMs must be between 0 and {PhoBertOptions.MaxRetryBaseDelayMs}.");
        }

        if (options.Enabled && options.RequireApiKey && string.IsNullOrWhiteSpace(options.InternalApiKey))
        {
            errors.Add(
                "PhoBert:InternalApiKey is required when PhoBert client is enabled in this environment.");
        }

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }
}
