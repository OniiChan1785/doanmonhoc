-- Các mã giảm giá demo (GIAM50K, SALE20, NEWBIE10, TET2026) đã hết hạn hoặc chưa tới ngày
-- theo lịch thực tế hiện nay, khiến việc test tính năng giảm giá trông như "không áp dụng được".
-- Gia hạn lại cho các mã KHÔNG cố ý làm ví dụ lỗi (giữ nguyên HETHAN/HETLUOT vì tên gọi cho thấy
-- chúng được tạo ra để test thông báo "đã hết hạn" / "đã hết lượt").
UPDATE dbo.ma_giam_gias SET ngay_bat_dau = DATEADD(DAY, -30, GETDATE()), ngay_het_han = DATEADD(DAY, 90, GETDATE())
WHERE ma_code IN ('GIAM50K', 'SALE20', 'NEWBIE10');

UPDATE dbo.ma_giam_gias SET ngay_bat_dau = DATEADD(DAY, -1, GETDATE())
WHERE ma_code = 'TET2026' AND ngay_bat_dau > GETDATE();
