using YukiGamingStore.Integrations.Users;
using YukiGamingStore.Models;

namespace YukiGamingStore.Helpers;

// Database per Service: tên/email/ảnh khách nằm ở database riêng của UserService, không JOIN được với đơn hàng,
// đánh giá, phiếu nhập... nữa. Sau khi đọc danh sách, gọi FillAsync để lấy tài khoản theo lô (1 lời gọi API)
// rồi gán vào thuộc tính TaiKhoan (chỉ để hiển thị). UserService không phản hồi thì bỏ trống: giao diện đã có
// chữ thay thế (tên người nhận, "Khách hàng", "—").
public static class UserLookup
{
    public static async Task FillAsync<T>(
        HttpContext http, IEnumerable<T> items, Func<T, long?> getId, Action<T, TaiKhoan> set)
    {
        var list = items.ToList();
        var ids = list.Select(getId).Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();
        if (ids.Count == 0) return;
        try
        {
            var users = (await http.RequestServices.GetRequiredService<IUserApiClient>().GetManyAsync(ids, http.RequestAborted))
                .ToDictionary(user => user.Id, user => user.ToModel());
            foreach (var item in list)
                if (getId(item) is { } id && users.TryGetValue(id, out var user))
                    set(item, user);
        }
        catch (Exception exception) when (UserApi.IsUnavailable(exception, http.RequestAborted))
        {
            http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(UserLookup))
                .LogWarning(exception, "UserService unavailable: customer names are not shown.");
        }
    }
}
