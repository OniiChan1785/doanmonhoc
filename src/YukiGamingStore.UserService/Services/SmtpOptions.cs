namespace YukiGamingStore.UserService.Services;

public sealed class SmtpOptions
{
    public string Host { get; init; } = "";
    public int Port { get; init; } = 587;
    public string User { get; init; } = "";
    public string Pass { get; init; } = "";
    public string From { get; init; } = "YukiGamingStore <no-reply@yukigamingstore.test>";

    // StartTls (cổng 587, mặc định) | Ssl (cổng 465) | None (chỉ dùng cho máy chủ mail nội bộ để thử nghiệm)
    public string Security { get; init; } = "";
}
