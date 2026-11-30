namespace YukiGamingStore.Helpers;

// Điểm trung bình và số lượt đánh giá lưu sẵn trên san_phams là số TỔNG: dữ liệu mẫu ghi "4.5 (90 đánh giá)"
// nhưng không có dòng nào trong danh_gia_san_pham, admin cũng sửa tay được 2 số này.
// Trước đây mỗi lần có đánh giá thì tính lại chỉ từ bảng danh_gia_san_pham, nên đánh giá thật đầu tiên
// làm "4.5 (90 đánh giá)" thành "1.0 (1 đánh giá)". Giờ cộng dồn vào số đang có.
public static class ReviewStats
{
    // Thêm một đánh giá mới.
    public static (decimal Average, int Count) Add(decimal average, int count, int stars)
    {
        count = Math.Max(count, 0);
        var newCount = count + 1;
        return (Round((average * count + stars) / newCount), newCount);
    }

    // Khách sửa số sao của đánh giá đã có: số lượt giữ nguyên, điểm đổi theo chênh lệch.
    public static (decimal Average, int Count) Replace(decimal average, int count, int oldStars, int newStars)
    {
        if (count <= 0) return (Round(newStars), 1); // số tổng bị sửa tay về 0 nhưng vẫn có đánh giá này
        return (Round(average + (decimal)(newStars - oldStars) / count), count);
    }

    // Cột diem_danh_gia là decimal(3,2), điểm nằm trong 0-5.
    private static decimal Round(decimal value) =>
        Math.Clamp(Math.Round(value, 2, MidpointRounding.AwayFromZero), 0m, 5m);
}
