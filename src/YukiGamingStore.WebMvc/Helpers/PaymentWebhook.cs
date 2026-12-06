using System.Globalization;
using System.Text.Json;

namespace YukiGamingStore.Helpers;

// Giao dịch tiền vào đọc được từ webhook. OrderCode đã bỏ dấu gạch (VietQr.Compact); null = nội dung không có mã đơn.
public sealed record PaymentNotice(string? OrderCode, decimal Amount, string TransactionCode, bool IsIncoming);

public static class PaymentWebhook
{
    // Nhận 2 dạng: {orderCode, amount, transactionCode} và payload SePay {id, content, transferType, transferAmount}.
    // Trả về null khi JSON sai hoặc thiếu trường.
    public static PaymentNotice? Parse(ReadOnlyMemory<byte> body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            if (root.TryGetProperty("transferAmount", out var transferAmount))
            {
                if (!TryAmount(transferAmount, out var sepayAmount) || Text(root, "id") is not { Length: > 0 and <= 80 } id) return null;
                var incoming = string.Equals(Text(root, "transferType"), "in", StringComparison.OrdinalIgnoreCase);
                return new PaymentNotice(VietQr.FindOrderCode(Text(root, "content")), sepayAmount, "SEPAY" + id, incoming);
            }

            if (!root.TryGetProperty("amount", out var amountElement) || !TryAmount(amountElement, out var amount)) return null;
            if (Text(root, "orderCode") is not { Length: > 0 and <= 60 } code) return null;
            if (Text(root, "transactionCode")?.Trim() is not { Length: > 0 and <= 80 } transaction) return null;
            var compact = VietQr.Compact(code);
            return new PaymentNotice(VietQr.FindOrderCode(compact) ?? compact, amount, transaction, true);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement root, string name) =>
        !root.TryGetProperty(name, out var value) ? null : value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };

    private static bool TryAmount(JsonElement element, out decimal amount)
    {
        amount = 0;
        var ok = element.ValueKind switch
        {
            JsonValueKind.Number => element.TryGetDecimal(out amount),
            JsonValueKind.String => decimal.TryParse(element.GetString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount),
            _ => false
        };
        return ok && amount > 0;
    }
}
