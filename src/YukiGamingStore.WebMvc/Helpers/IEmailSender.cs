namespace YukiGamingStore.Helpers;

public enum EmailSendResult
{
    Delivered,
    SavedToDevMailbox
}

public interface IEmailSender
{
    Task<EmailSendResult> SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken);
}
