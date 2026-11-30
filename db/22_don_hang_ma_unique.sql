-- Mã đơn hàng phải là duy nhất. Trước đây WebMvc có thể tạo đơn dự phòng trùng mã với đơn OrderService
-- vừa tạo (khi gọi OrderService bị hết thời gian chờ) và database không chặn vì không có ràng buộc.
-- Code đã được sửa (CheckoutController.Place); index này là lớp chặn cuối ở database.
--
-- ma_don_hang đang là nvarchar(max), SQL Server không cho tạo index trên kiểu max,
-- nên đổi về nvarchar(50) trước (mã do hệ thống sinh: "SKT" + 15 chữ số = 18 ký tự).
-- Không tự xóa/sửa dữ liệu: nếu đang có mã trùng hoặc mã dài hơn 50 ký tự thì dừng và báo lỗi.
IF EXISTS (SELECT 1 FROM [dbo].[don_hangs] GROUP BY [ma_don_hang] HAVING COUNT(*) > 1)
    THROW 50022, N'22_don_hang_ma_unique: bảng don_hangs đang có mã đơn trùng nhau. Hãy xử lý các đơn trùng trước khi chạy lại.', 1;
IF EXISTS (SELECT 1 FROM [dbo].[don_hangs] WHERE LEN([ma_don_hang]) > 50)
    THROW 50023, N'22_don_hang_ma_unique: có mã đơn dài hơn 50 ký tự, không thể đổi cột về nvarchar(50).', 1;

IF EXISTS (SELECT 1 FROM sys.columns
           WHERE object_id = OBJECT_ID('dbo.don_hangs') AND name = 'ma_don_hang' AND max_length = -1)
BEGIN
    -- Thống kê (statistics) tạo trên cột sẽ chặn ALTER COLUMN, nên bỏ trước; SQL Server tự tạo lại khi cần.
    DECLARE @dropStats NVARCHAR(MAX) = N'';
    SELECT @dropStats += N'DROP STATISTICS [dbo].[don_hangs].' + QUOTENAME(s.name) + N';'
    FROM sys.stats s
    JOIN sys.stats_columns sc ON sc.object_id = s.object_id AND sc.stats_id = s.stats_id
    JOIN sys.columns c ON c.object_id = sc.object_id AND c.column_id = sc.column_id
    WHERE s.object_id = OBJECT_ID('dbo.don_hangs') AND c.name = 'ma_don_hang'
      AND (s.auto_created = 1 OR s.user_created = 1);
    IF @dropStats <> N'' EXEC sys.sp_executesql @dropStats;

    ALTER TABLE [dbo].[don_hangs] ALTER COLUMN [ma_don_hang] NVARCHAR(50) NOT NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID('dbo.don_hangs') AND name = 'UX_don_hangs_ma_don_hang')
    CREATE UNIQUE NONCLUSTERED INDEX [UX_don_hangs_ma_don_hang] ON [dbo].[don_hangs] ([ma_don_hang]);
GO
