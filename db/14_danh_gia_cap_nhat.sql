-- Cho phép sửa lại đánh giá đã viết: thêm cột lưu thời điểm sửa gần nhất.
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'ngay_cap_nhat' AND object_id = OBJECT_ID('dbo.danh_gia_san_pham'))
    ALTER TABLE [dbo].[danh_gia_san_pham] ADD [ngay_cap_nhat] DATETIME NULL;
