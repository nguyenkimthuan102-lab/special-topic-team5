namespace BrainMemo.Notification.Domain.Enums;

/// <summary>
/// Outbound transactional email templates matching <c>ntf_email_delivery.template</c> (FR-NTF-03).
/// </summary>
public enum EmailTemplate
{
    VerifyEmail = 0,
    ResetPassword = 1,
    AccountLocked = 2,
}

public static class EmailTemplateExtensions
{
    public static bool ContainsSensitiveToken(this EmailTemplate template) =>
        template is EmailTemplate.VerifyEmail or EmailTemplate.ResetPassword;

    public static string ToDatabaseValue(this EmailTemplate template) => template switch
    {
        EmailTemplate.VerifyEmail => "VERIFY_EMAIL",
        EmailTemplate.ResetPassword => "RESET_PASSWORD",
        EmailTemplate.AccountLocked => "ACCOUNT_LOCKED",
        _ => throw new ArgumentOutOfRangeException(nameof(template), template, "Unsupported email template."),
    };

    public static EmailTemplate ParseEmailTemplate(string value) => value switch
    {
        "VERIFY_EMAIL" => EmailTemplate.VerifyEmail,
        "RESET_PASSWORD" => EmailTemplate.ResetPassword,
        "ACCOUNT_LOCKED" => EmailTemplate.AccountLocked,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown email template value."),
    };
}
