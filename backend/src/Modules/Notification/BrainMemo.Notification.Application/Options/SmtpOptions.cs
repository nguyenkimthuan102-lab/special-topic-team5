namespace BrainMemo.Notification.Application.Options;

/// <summary>
/// Outbound SMTP connection options bound from the <c>Smtp</c> configuration section.
/// Credentials must come from environment variables or user secrets, never hardcoded.
/// </summary>
public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 1025;

    public bool UseSsl { get; set; }

    public string From { get; set; } = "noreply@brainmemo.local";

    public string FromName { get; set; } = "BrainMemo LMS";

    public string? Username { get; set; }

    public string? Password { get; set; }

    public int TimeoutSeconds { get; set; } = 10;

    public int GetNormalizedTimeoutMs() => Math.Clamp(TimeoutSeconds, 1, 60) * 1000;

    public override string ToString() =>
        $"SmtpOptions {{ Host = {Host}, Port = {Port}, UseSsl = {UseSsl}, From = {From}, Username = {(string.IsNullOrWhiteSpace(Username) ? "<none>" : "[CONFIGURED]")}, Password = {(string.IsNullOrWhiteSpace(Password) ? "<none>" : "[REDACTED]")} }}";
}
