using BrainMemo.BuildingBlocks.Abstractions.Email;
using BrainMemo.Identity.Contracts;
using BrainMemo.Notification.Application.Email;
using BrainMemo.Notification.Application.Options;
using Microsoft.Extensions.Options;
using Xunit;

namespace Notification.UnitTests.Email;

public sealed class EmailTemplateRendererTests
{
    private static EmailTemplateRenderer CreateRenderer(
        string frontendBaseUrl = "https://app.brainmemo.example",
        string verifyPath = "/verify-email",
        string resetPath = "/reset-password")
    {
        NotificationOptions options = new()
        {
            FrontendBaseUrl = frontendBaseUrl,
            VerifyEmailPath = verifyPath,
            ResetPasswordPath = resetPath,
        };
        return new EmailTemplateRenderer(Options.Create(options));
    }

    [Fact]
    public void RenderVerifyEmail_ProducesVietnameseHtmlAndTextWithConfiguredUrl()
    {
        EmailTemplateRenderer renderer = CreateRenderer("https://staging.brainmemo.local/");
        const string token = "verify+tok/123=abc";

        EmailMessage message = renderer.RenderVerifyEmail("learner@brainmemo.local", token);

        Assert.Equal("learner@brainmemo.local", message.ToEmail);
        Assert.Contains("Xác minh", message.Subject, StringComparison.Ordinal);
        string expectedLink = "https://staging.brainmemo.local/verify-email?token=" + Uri.EscapeDataString(token);
        Assert.Contains(expectedLink, message.HtmlBody, StringComparison.Ordinal);
        Assert.NotNull(message.TextBody);
        Assert.Contains(expectedLink, message.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("brainmemo.com", message.HtmlBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RenderResetPassword_ProducesVietnameseHtmlAndTextWithConfiguredUrl()
    {
        EmailTemplateRenderer renderer = CreateRenderer("https://lms.example.org", resetPath: "/auth/reset");
        const string token = "reset_token_xyz_789";

        EmailMessage message = renderer.RenderResetPassword("user@example.org", token);

        Assert.Equal("user@example.org", message.ToEmail);
        Assert.Contains("đặt lại mật khẩu", message.Subject, StringComparison.OrdinalIgnoreCase);
        string expectedLink = "https://lms.example.org/auth/reset?token=reset_token_xyz_789";
        Assert.Contains(expectedLink, message.HtmlBody, StringComparison.Ordinal);
        Assert.NotNull(message.TextBody);
        Assert.Contains(expectedLink, message.TextBody, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderAccountLocked_Temporary_IncludesExpiryAndHtmlEncodesReason()
    {
        EmailTemplateRenderer renderer = CreateRenderer();
        DateTimeOffset until = new(2026, 12, 31, 14, 30, 0, TimeSpan.Zero);

        EmailMessage message = renderer.RenderAccountLocked(
            "locked@brainmemo.local",
            LockType.Temporary,
            until,
            "Vi phạm <script>alert(1)</script> quy định");

        Assert.Equal("locked@brainmemo.local", message.ToEmail);
        Assert.Contains("khóa tài khoản", message.Subject, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("tạm khóa", message.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("2026-12-31 14:30 UTC", message.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", message.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", message.HtmlBody, StringComparison.Ordinal);
        Assert.NotNull(message.TextBody);
        Assert.Contains("2026-12-31 14:30 UTC", message.TextBody, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderAccountLocked_Permanent_DescribesPermanentLockWithDefaultReason()
    {
        EmailTemplateRenderer renderer = CreateRenderer();

        EmailMessage message = renderer.RenderAccountLocked(
            "perm@brainmemo.local",
            LockType.Permanent,
            lockedUntil: null,
            lockReason: null);

        Assert.Contains("khóa vĩnh viễn", message.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Không thời hạn", message.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(message.TextBody);
        Assert.Contains("khóa vĩnh viễn", message.TextBody, StringComparison.OrdinalIgnoreCase);
    }
}
