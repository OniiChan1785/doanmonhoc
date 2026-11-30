using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace YukiGamingStore.Helpers;

public sealed record ChatCandidate(long Id, string Name, string Category, string? Brand, decimal LowPrice, decimal Rating, int Stock);

// Gợi ý sản phẩm khi không gọi được AI (mọi model Gemini quá tải hoặc khóa API bị từ chối).
// Trước đây khách chỉ nhận câu "đang quá tải", không có sản phẩm nào. Giờ đọc từ khóa trong câu hỏi
// (loại sản phẩm, hãng, ngân sách "dưới 2 triệu", "từ 1 đến 3 triệu") và chọn sản phẩm thật trong cửa hàng.
public static partial class ChatFallback
{
    // Thứ tự quan trọng: "lót chuột" phải được nhận trước "chuột".
    private static readonly (string[] Words, string Category)[] CategoryWords =
    {
        (new[] { "lot chuot", "mousepad", "mouse pad", "ban di", "pad" }, "lot chuot"),
        (new[] { "ban phim", "keyboard", "phim co" }, "ban phim"),
        (new[] { "chuot", "mouse" }, "chuot gaming"), // danh mục "Chuột gaming", không lẫn "Lót chuột"
        (new[] { "feet", "grip", "phu kien", "skate" }, "phu kien"),
    };

    public static IReadOnlyList<long> Suggest(string message, IEnumerable<ChatCandidate> catalog, int take = 3)
    {
        var text = Normalize(message);
        var items = catalog.ToList();

        var category = CategoryWords.FirstOrDefault(c => c.Words.Any(w => ContainsWord(text, w))).Category;
        var brands = items.Select(p => p.Brand).Where(b => !string.IsNullOrWhiteSpace(b)).Distinct()
            .Where(b => ContainsWord(text, Normalize(b!))).Select(b => Normalize(b!)).ToList();
        var (min, max) = Budget(text);

        IEnumerable<ChatCandidate> Filter(bool useBrand, bool useBudget) => items.Where(p =>
            (category is null || Normalize(p.Category).Contains(category))
            && (!useBrand || brands.Count == 0 || (p.Brand != null && brands.Contains(Normalize(p.Brand))))
            && (!useBudget || ((min is null || p.LowPrice >= min) && (max is null || p.LowPrice <= max))));

        // Bỏ dần điều kiện khi không còn sản phẩm nào: hãng trước, rồi ngân sách; loại sản phẩm luôn giữ.
        var picked = Filter(true, true).ToList();
        if (picked.Count == 0) picked = Filter(false, true).ToList();
        if (picked.Count == 0) picked = Filter(false, false).ToList();
        if (picked.Count == 0) picked = items;

        return picked
            .OrderByDescending(p => p.Stock > 0)
            .ThenByDescending(p => p.Rating)
            .ThenBy(p => p.LowPrice)
            .Take(take)
            .Select(p => p.Id)
            .ToList();
    }

    // "dưới 2 triệu", "tối đa 1.5tr", "không quá 800k", "từ 1 đến 3 triệu", "trên 5 triệu".
    public static (decimal? Min, decimal? Max) Budget(string normalizedText)
    {
        var range = RangePattern().Match(normalizedText);
        if (range.Success)
            return (Money(range.Groups[1].Value, range.Groups[3].Value), Money(range.Groups[2].Value, range.Groups[3].Value));
        var under = UnderPattern().Match(normalizedText);
        if (under.Success) return (null, Money(under.Groups[1].Value, under.Groups[2].Value));
        var over = OverPattern().Match(normalizedText);
        if (over.Success) return (Money(over.Groups[1].Value, over.Groups[2].Value), null);
        return (null, null);
    }

    private static decimal? Money(string number, string unit)
    {
        if (!decimal.TryParse(number.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var value)) return null;
        return unit switch
        {
            "trieu" or "tr" or "m" => value * 1_000_000,
            "k" or "nghin" or "ngan" => value * 1_000,
            _ => value >= 1000 ? value : value * 1_000_000, // "dưới 2" hiểu là 2 triệu
        };
    }

    private const string Num = @"(\d+(?:[.,]\d+)?)";
    private const string Unit = @"\s*(trieu|tr|m|k|nghin|ngan)?";

    [GeneratedRegex(@"tu\s*" + Num + @"\s*(?:den|toi|-)\s*" + Num + Unit)]
    private static partial Regex RangePattern();

    [GeneratedRegex(@"(?:duoi|toi da|khong qua|it hon|<=?)\s*" + Num + Unit)]
    private static partial Regex UnderPattern();

    [GeneratedRegex(@"(?:tren|hon|tu|>=?)\s*" + Num + Unit)]
    private static partial Regex OverPattern();

    private static bool ContainsWord(string text, string word) =>
        Regex.IsMatch(text, @"(^|[^a-z0-9])" + Regex.Escape(word) + @"($|[^a-z0-9])");

    // Chữ thường, bỏ dấu tiếng Việt: "Bàn phím cơ" -> "ban phim co".
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var decomposed = text.Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return Regex.Replace(sb.ToString().Normalize(NormalizationForm.FormC), @"\s+", " ");
    }
}
