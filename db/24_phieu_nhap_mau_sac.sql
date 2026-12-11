-- Tồn kho theo màu: phiếu nhập ghi rõ nhập màu nào (sản phẩm có từ 2 màu giữ tồn riêng từng màu).
-- Chỉ THÊM 1 cột cho phép NULL, không sửa hay xóa dữ liệu cũ (phiếu cũ để NULL = nhập chung cho sản phẩm).
-- Chạy lại nhiều lần không sao (có kiểm tra trước).
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.chi_tiet_phieu_nhaps') AND name = 'mau_sac')
    ALTER TABLE [dbo].[chi_tiet_phieu_nhaps] ADD [mau_sac] NVARCHAR(100) NULL;
GO

SELECT name, TYPE_NAME(user_type_id) AS kieu, max_length / 2 AS do_dai, is_nullable
FROM sys.columns
WHERE object_id = OBJECT_ID('dbo.chi_tiet_phieu_nhaps') AND name = 'mau_sac';
