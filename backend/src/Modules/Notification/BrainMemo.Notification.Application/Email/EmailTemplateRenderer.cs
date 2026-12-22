using System.Globalization;
using System.Net;
using BrainMemo.BuildingBlocks.Abstractions.Email;
using BrainMemo.Identity.Contracts;
using BrainMemo.Notification.Application.Abstractions;
using BrainMemo.Notification.Application.Options;
using Microsoft.Extensions.Options;

namespace BrainMemo.Notification.Application.Email;

/// <summary>
/// Renders Vietnamese HTML and plain-text emails for <c>VERIFY_EMAIL</c>, <c>RESET_PASSWORD</c>, and <c>ACCOUNT_LOCKED</c>.
/// </summary>
public sealed class EmailTemplateRenderer(IOptions<NotificationOptions> options) : IEmailTemplateRenderer
{
    private readonly NotificationOptions _options = (options ?? throw new ArgumentNullException(nameof(options))).Value;

    public EmailMessage RenderVerifyEmail(string toEmail, string rawToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toEmail);
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);

        string verifyUrl = BuildActionUrl(_options.VerifyEmailPath, rawToken);
        string encodedUrl = WebUtility.HtmlEncode(verifyUrl);

        const string subject = "[BrainMemo] Xác minh địa chỉ email tài khoản";
        string htmlBody =
            $"""
            <!DOCTYPE html>
            <html lang="vi">
            <head><meta charset="utf-8" /></head>
            <body style="font-family: Arial, sans-serif; color: #1f2937; line-height: 1.6;">
              <h2>Xác minh địa chỉ email của bạn</h2>
              <p>Chào bạn,</p>
              <p>Cảm ơn bạn đã đăng ký tài khoản tại <strong>BrainMemo LMS</strong>. Vui lòng nhấn vào nút bên dưới để hoàn tất xác minh email:</p>
              <p style="margin: 24px 0;">
                <a href="{encodedUrl}" style="background-color: #ff7a1a; color: #ffffff; padding: 12px 20px; text-decoration: none; border-radius: 6px; font-weight: bold;">Xác minh email</a>
              </p>
              <p>Nếu nút không hoạt động, hãy sao chép đường dẫn sau vào trình duyệt:</p>
              <p><a href="{encodedUrl}">{encodedUrl}</a></p>
              <p>Liên kết xác minh chỉ sử dụng được một lần và có thời hạn theo chính sách hệ thống. Nếu bạn không yêu cầu đăng ký, vui lòng bỏ qua email này.</p>
              <p>Trân trọng,<br />Đội ngũ BrainMemo LMS</p>
            </body>
            </html>
            """;

        string textBody =
            $"Chào bạn,\n\n"
            + $"Cảm ơn bạn đã đăng ký tài khoản tại BrainMemo LMS.\n"
            + $"Vui lòng mở liên kết sau để xác minh email (chỉ dùng một lần):\n{verifyUrl}\n\n"
            + $"Nếu bạn không thực hiện yêu cầu này, vui lòng bỏ qua email.\n\n"
            + $"Trân trọng,\nĐội ngũ BrainMemo LMS";

        return new EmailMessage(toEmail.Trim(), subject, htmlBody, textBody);
    }

    public EmailMessage RenderResetPassword(string toEmail, string rawToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toEmail);
        ArgumentException.ThrowIfNullOrWhiteSpace(rawToken);

        string resetUrl = BuildActionUrl(_options.ResetPasswordPath, rawToken);
        string encodedUrl = WebUtility.HtmlEncode(resetUrl);

        const string subject = "[BrainMemo] Yêu cầu đặt lại mật khẩu";
        string htmlBody =
            $"""
            <!DOCTYPE html>
            <html lang="vi">
            <head><meta charset="utf-8" /></head>
            <body style="font-family: Arial, sans-serif; color: #1f2937; line-height: 1.6;">
              <h2>Đặt lại mật khẩu BrainMemo LMS</h2>
              <p>Chào bạn,</p>
              <p>Hệ thống vừa nhận được yêu cầu đặt lại mật khẩu cho tài khoản của bạn. Nhấn vào nút bên dưới để tạo mật khẩu mới:</p>
              <p style="margin: 24px 0;">
                <a href="{encodedUrl}" style="background-color: #ff7a1a; color: #ffffff; padding: 12px 20px; text-decoration: none; border-radius: 6px; font-weight: bold;">Đặt lại mật khẩu</a>
              </p>
              <p>Hoặc sao chép đường dẫn sau vào trình duyệt:</p>
              <p><a href="{encodedUrl}">{encodedUrl}</a></p>
              <p>Liên kết chỉ có hiệu lực trong thời gian ngắn và dùng được một lần. Nếu bạn không yêu cầu đặt lại mật khẩu, hãy bỏ qua email này — mật khẩu hiện tại của bạn vẫn an toàn.</p>
              <p>Trân trọng,<br />Đội ngũ BrainMemo LMS</p>
            </body>
            </html>
            """;

        string textBody =
            $"Chào bạn,\n\n"
            + $"Hệ thống vừa nhận được yêu cầu đặt lại mật khẩu cho tài khoản BrainMemo LMS của bạn.\n"
            + $"Mở liên kết sau để đặt lại mật khẩu (chỉ dùng một lần):\n{resetUrl}\n\n"
            + $"Nếu bạn không thực hiện yêu cầu này, vui lòng bỏ qua email.\n\n"
            + $"Trân trọng,\nĐội ngũ BrainMemo LMS";

        return new EmailMessage(toEmail.Trim(), subject, htmlBody, textBody);
    }

    public EmailMessage RenderAccountLocked(
        string toEmail,
        LockType lockType,
        DateTimeOffset? lockedUntil,
        string? lockReason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toEmail);

        bool isPermanent = lockType == LockType.Permanent;
        string lockLabel = isPermanent ? "khóa vĩnh viễn" : "tạm khóa";
        string untilText = !isPermanent && lockedUntil.HasValue
            ? lockedUntil.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)
            : (isPermanent ? "Không thời hạn (vĩnh viễn)" : "Theo quyết định quản trị viên");

        string normalizedReason = string.IsNullOrWhiteSpace(lockReason)
            ? "Vi phạm quy định sử dụng hệ thống."
            : lockReason.Trim();

        string encodedLabel = EscapeHtml(lockLabel);
        string encodedUntil = EscapeHtml(untilText);
        string encodedReason = EscapeHtml(normalizedReason);

        const string subject = "[BrainMemo] Thông báo khóa tài khoản";
        string htmlBody =
            $"""
            <!DOCTYPE html>
            <html lang="vi">
            <head><meta charset="utf-8" /></head>
            <body style="font-family: Arial, sans-serif; color: #1f2937; line-height: 1.6;">
              <h2>Thông báo trạng thái tài khoản BrainMemo LMS</h2>
              <p>Chào bạn,</p>
              <p>Tài khoản BrainMemo LMS của bạn hiện đã bị <strong>{encodedLabel}</strong>.</p>
              <ul>
                <li><strong>Hình thức:</strong> {encodedLabel}</li>
                <li><strong>Thời hạn:</strong> {encodedUntil}</li>
                <li><strong>Lý do:</strong> {encodedReason}</li>
              </ul>
              <p>Trong thời gian tài khoản bị khóa, mọi phiên đăng nhập hiện tại đã bị thu hồi và bạn sẽ không thể truy cập các tính năng yêu cầu đăng nhập.</p>
              <p>Trân trọng,<br />Đội ngũ Quản trị BrainMemo LMS</p>
            </body>
            </html>
            """;

        string textBody =
            $"Chào bạn,\n\n"
            + $"Tài khoản BrainMemo LMS của bạn hiện đã bị {lockLabel}.\n"
            + $"- Hình thức: {lockLabel}\n"
            + $"- Thời hạn: {untilText}\n"
            + $"- Lý do: {normalizedReason}\n\n"
            + $"Mọi phiên đăng nhập hiện tại đã bị thu hồi trong thời gian tài khoản bị khóa.\n\n"
            + $"Trân trọng,\nĐội ngũ Quản trị BrainMemo LMS";

        return new EmailMessage(toEmail.Trim(), subject, htmlBody, textBody);
    }

    private string BuildActionUrl(string relativePath, string rawToken)
    {
        string baseUrl = string.IsNullOrWhiteSpace(_options.FrontendBaseUrl)
            ? "http://localhost:5173"
            : _options.FrontendBaseUrl.Trim().TrimEnd('/');

        string path = string.IsNullOrWhiteSpace(relativePath)
            ? "/"
            : (relativePath.StartsWith('/') ? relativePath : "/" + relativePath);

        string escapedToken = Uri.EscapeDataString(rawToken);
        return $"{baseUrl}{path}?token={escapedToken}";
    }

    private static string EscapeHtml(string value) =>
        value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&#39;", StringComparison.Ordinal);
}
