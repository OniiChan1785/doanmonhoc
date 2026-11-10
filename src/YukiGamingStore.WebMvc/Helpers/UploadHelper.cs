namespace YukiGamingStore.Helpers;

public static class UploadHelper
{
    public const long MaxImageBytes = 8 * 1024 * 1024;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".gif"
    };

    // Không tin Content-Type do trình duyệt tự khai: chỉ nhận đuôi file ảnh trong danh sách an toàn,
    // tránh việc up file .html/.svg giả làm ảnh rồi bị phục vụ lại từ chính website.
    public static bool TryGetImageExtension(IFormFile? file, out string extension)
    {
        extension = "";
        if (file == null || file.Length == 0 || file.Length > MaxImageBytes) return false;
        if (!file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return false;

        var ext = Path.GetExtension(file.FileName);
        if (!ImageExtensions.Contains(ext)) return false;
        if (!HasImageSignature(file)) return false;

        extension = ext.ToLowerInvariant();
        return true;
    }

    // Đọc vài byte đầu file ("chữ ký" định dạng): đổi đuôi một file .html/.exe thành .jpg cũng không qua được.
    private static bool HasImageSignature(IFormFile file)
    {
        Span<byte> head = stackalloc byte[12];
        int read;
        using (var stream = file.OpenReadStream())
        {
            read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        }
        if (read < 4) return false;
        head = head[..read];

        return head[..3].SequenceEqual(new byte[] { 0xFF, 0xD8, 0xFF })                    // JPEG
            || head.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) // PNG
            || head.StartsWith("GIF87a"u8) || head.StartsWith("GIF89a"u8)                  // GIF
            || (read >= 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8)); // WEBP
    }

    // Link do admin nhập chỉ được là đường dẫn nội bộ hoặc http(s), chặn javascript: và các kiểu khác.
    public static string? SafeLink(string? link)
    {
        if (string.IsNullOrWhiteSpace(link)) return null;
        link = link.Trim();
        if (link.StartsWith("/") && !link.StartsWith("//")) return link;
        if (link.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            link.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return link;
        return null;
    }
}
