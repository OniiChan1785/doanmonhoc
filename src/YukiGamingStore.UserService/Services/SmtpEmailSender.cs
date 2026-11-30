using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace YukiGamingStore.UserService.Services;

public sealed class SmtpEmailSender(
    IOptions<SmtpOptions> options,
    IHostEnvironment environment,
    ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken)
    {
        var smtp = options.Value;
        if (string.IsNullOrWhiteSpace(smtp.Host))
        {
            // Chỉ khi chạy Development mới cho phép ghi nội dung email (có mã OTP) ra log để thử trên máy cá nhân.
            // Môi trường khác mà thiếu SMTP thì báo lỗi: UserService sẽ xóa mã chưa gửi và trả thông báo lỗi,
            // không giả vờ "đã gửi" và không để lộ OTP trong log.
            if (!environment.IsDevelopment())
                throw new InvalidOperationException("SMTP chưa được cấu hình (thiếu Smtp:Host).");

            logger.LogWarning(
                "[DEV EMAIL] SMTP chưa được cấu hình, chỉ ghi log vì đang chạy Development. Email tới {ToEmail} (Tiêu đề: {Subject}): {HtmlBody}",
                toEmail, subject, htmlBody);
            return;
        }

        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(smtp.From));
        message.To.Add(MailboxAddress.Parse(toEmail));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

        var secure = smtp.Security.ToLowerInvariant() switch
        {
            "none" => SecureSocketOptions.None,
            "ssl" => SecureSocketOptions.SslOnConnect,
            "starttls" => SecureSocketOptions.StartTls,
            _ => smtp.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls
        };

        using var client = new SmtpClient { Timeout = 15000 };
        await client.ConnectAsync(smtp.Host, smtp.Port, secure, cancellationToken);
        if (!string.IsNullOrWhiteSpace(smtp.User))
            await client.AuthenticateAsync(smtp.User, smtp.Pass, cancellationToken);
        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
        logger.LogInformation("Sent email {Subject} to {ToEmail}.", subject, toEmail);
    }
}
