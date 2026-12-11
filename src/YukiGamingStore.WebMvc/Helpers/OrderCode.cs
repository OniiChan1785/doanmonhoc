using System.Security.Cryptography;

namespace YukiGamingStore.Helpers;

// Mã đơn hàng: "SKT" + thời gian tới mili giây + 3 chữ số ngẫu nhiên, ví dụ SKT261124013012345678.
// Trước đây chỉ có thời gian nên 2 khách bấm đặt cùng một mili giây sẽ trùng mã: chỉ mục duy nhất chặn
// đơn thứ hai, khách đó gặp lỗi. Thêm 3 số ngẫu nhiên thì khả năng trùng trong cùng mili giây còn 1/1000.
public static class OrderCode
{
    public const string Prefix = "SKT";

    public static string New(DateTime now) =>
        Prefix + now.ToString("yyMMddHHmmssfff") + RandomNumberGenerator.GetInt32(0, 1000).ToString("000");
}
