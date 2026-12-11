using System.Text.RegularExpressions;
using YukiGamingStore.Shared;

namespace YukiGamingStore.Helpers;

public sealed record CheckoutAddress(
    string Name, string Phone, string? Email, string Province, string? District, string Ward, string Address, string? Note);

// Kiểm tra thông tin giao hàng ở máy chủ trước khi tạo đơn. Ô "required" trên trang thanh toán chỉ chặn được
// người dùng bình thường; form sửa tay hoặc gọi thẳng vẫn gửi được ô trống, trước đây làm trang lỗi 500.
public static class CheckoutInput
{
    public const int NameMax = 100;
    public const int AreaMax = 100;
    public const int AddressMax = 255;
    public const int NoteMax = 500;

    // Cùng luật với sổ địa chỉ (NguoiDungController): bắt đầu bằng 0, tổng 10-11 chữ số.
    private static readonly Regex PhonePattern = new(@"^0\d{9,10}$");
    private static readonly Regex PhoneSeparators = new(@"[\s.\-()]");

    public static string? Validate(
        string? name, string? phone, string? email, string? province, string? district, string? ward,
        string? address, string? note, out CheckoutAddress? clean)
    {
        clean = null;
        name = name?.Trim();
        province = province?.Trim();
        // Đơn vị hành chính 2 cấp (từ 01/07/2025): Tỉnh/Thành -> Phường/Xã. Quận/Huyện chỉ còn ở dữ liệu cũ.
        district = string.IsNullOrWhiteSpace(district) ? null : district.Trim();
        ward = ward?.Trim();
        address = address?.Trim();
        email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        if (string.IsNullOrEmpty(name)) return "Vui lòng nhập họ và tên người nhận.";
        if (name.Length > NameMax) return $"Họ và tên tối đa {NameMax} ký tự.";

        var normalizedPhone = NormalizePhone(phone);
        if (normalizedPhone is null) return "Vui lòng nhập số điện thoại người nhận.";
        if (!PhonePattern.IsMatch(normalizedPhone)) return "Số điện thoại không hợp lệ (bắt đầu bằng 0, gồm 10-11 chữ số).";

        if (email != null && AccountRules.ValidateEmail(email) is { } emailError) return emailError;

        if (string.IsNullOrEmpty(province)) return "Vui lòng chọn Tỉnh / Thành phố.";
        if (string.IsNullOrEmpty(ward)) return "Vui lòng chọn Phường / Xã.";
        if (province.Length > AreaMax || district?.Length > AreaMax || ward.Length > AreaMax)
            return $"Tên tỉnh, phường/xã tối đa {AreaMax} ký tự.";

        if (string.IsNullOrEmpty(address)) return "Vui lòng nhập địa chỉ cụ thể (số nhà, tên đường).";
        if (address.Length > AddressMax) return $"Địa chỉ cụ thể tối đa {AddressMax} ký tự.";
        if (note?.Length > NoteMax) return $"Ghi chú tối đa {NoteMax} ký tự.";

        clean = new CheckoutAddress(name, normalizedPhone, email, province, district, ward, address, note);
        return null;
    }

    // "0901 234 567", "0901.234.567", "+84 901 234 567" đều thành "0901234567".
    public static string? NormalizePhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var digits = PhoneSeparators.Replace(phone.Trim(), "");
        if (digits.StartsWith("+84")) digits = "0" + digits[3..];
        return digits.Length == 0 ? null : digits;
    }
}
