using System.Net;
using Microsoft.AspNetCore.Html;

namespace YukiGamingStore.Helpers;

// Hiển thị nội dung popup: chữ nằm giữa cặp "**" được tô màu nhấn, Enter thành xuống dòng.
public static class PopupText
{
    public static IHtmlContent Render(string? text)
    {
        if (string.IsNullOrEmpty(text)) return HtmlString.Empty;

        var parts = text.Split("**");
        var html = new System.Text.StringBuilder();
        for (var i = 0; i < parts.Length; i++)
        {
            var safe = WebUtility.HtmlEncode(parts[i]).Replace("\r\n", "\n").Replace("\n", "<br>");
            if (i % 2 == 1) html.Append("<em>").Append(safe).Append("</em>");
            else html.Append(safe);
        }
        return new HtmlString(html.ToString());
    }
}
