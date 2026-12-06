-- Thông tin vận chuyển của đơn hàng: hãng vận chuyển và mã vận đơn do admin/nhân viên nhập khi giao hàng.
-- Chỉ THÊM 2 cột cho phép NULL, không sửa hay xóa dữ liệu cũ. Chạy lại nhiều lần không sao (có kiểm tra trước).
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.don_hangs') AND name = 'don_vi_van_chuyen')
    ALTER TABLE [dbo].[don_hangs] ADD [don_vi_van_chuyen] NVARCHAR(50) NULL;
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.don_hangs') AND name = 'ma_van_don')
    ALTER TABLE [dbo].[don_hangs] ADD [ma_van_don] NVARCHAR(50) NULL;
GO

SELECT name, TYPE_NAME(user_type_id) AS kieu, max_length / 2 AS do_dai, is_nullable
FROM sys.columns
WHERE object_id = OBJECT_ID('dbo.don_hangs') AND name IN ('don_vi_van_chuyen', 'ma_van_don');
