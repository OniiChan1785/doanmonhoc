namespace YukiGamingStore.Helpers;

public sealed record DevMail(Guid Id, DateTime At, string To, string Subject, string HtmlBody, string Reason);

// Hộp thư thử nghiệm trong bộ nhớ: chỉ dùng khi chạy ở chế độ Development và SMTP thật chưa dùng được.
public sealed class DevMailbox
{
    private readonly List<DevMail> _items = new();
    private readonly object _lock = new();

    public void Add(string to, string subject, string htmlBody, string reason)
    {
        lock (_lock)
        {
            _items.Insert(0, new DevMail(Guid.NewGuid(), DateTime.Now, to, subject, htmlBody, reason));
            if (_items.Count > 50) _items.RemoveAt(_items.Count - 1);
        }
    }

    public IReadOnlyList<DevMail> All()
    {
        lock (_lock) return _items.ToList();
    }
}

public sealed class ResilientEmailSender(
    SmtpEmailSender smtp,
    DevMailbox mailbox,
    IHostEnvironment environment,
    ILogger<ResilientEmailSender> logger) : IEmailSender
{
    public async Task<EmailSendResult> SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken)
    {
        try
        {
            return await smtp.SendAsync(toEmail, subject, htmlBody, cancellationToken);
        }
        catch (Exception exception) when (environment.IsDevelopment() && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Không gửi được email thật tới {To}, lưu vào hộp thư thử nghiệm.", toEmail);
            mailbox.Add(toEmail, subject, htmlBody, $"{exception.GetType().Name}: {exception.Message}");
            return EmailSendResult.SavedToDevMailbox;
        }
    }
}
