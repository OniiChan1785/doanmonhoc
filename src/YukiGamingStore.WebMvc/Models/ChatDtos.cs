using System.Text.Json.Serialization;

namespace YukiGamingStore.Models;

// DTO nhận JSON body từ widget chatbot
public class ChatAskRequest
{
    [JsonPropertyName("message")] public string? Message { get; set; }
    [JsonPropertyName("history")] public List<ChatTurn>? History { get; set; }
}

public class ChatTurn
{
    [JsonPropertyName("role")] public string? Role { get; set; }
    [JsonPropertyName("text")] public string? Text { get; set; }
}

public class ChatProductDto
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Slug { get; set; } = "";
    public decimal Price { get; set; }
    public string PriceFormatted { get; set; } = "";
    public string MainImage { get; set; } = "";
}

// Phản hồi khi thành công (HTTP 200). Khi lỗi, controller trả { error: string } với mã
// HTTP tương ứng (400/503) thay vì lồng cờ success trong body 200 — để JS phân biệt qua status code.
public class ChatAskResponse
{
    public string Advice { get; set; } = "";
    public List<ChatProductDto> Products { get; set; } = new();
}
