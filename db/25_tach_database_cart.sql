/* =====================================================================
   25_tach_database_cart.sql — Database per Service cho CartService (nhánh thử)

   Tách dữ liệu mã giảm giá ra database riêng của CartService:
     - Tạo database $(CartDb), chép bảng ma_giam_gias từ $(NguonDb).
     - Tạo bảng luot_dung_ma_giam_gias: mỗi đơn dùng mã ghi 1 dòng (khóa theo mã đơn)
       để giữ/trả lượt qua API mà gửi lại nhiều lần cũng không cộng/trừ 2 lần.
     - Ghi sẵn lượt dùng của các đơn cũ (đơn đã hủy coi như đã trả lượt).
     - Ở $(NguonDb): bỏ khóa ngoại don_hangs -> ma_giam_gias rồi xóa bảng ma_giam_gias,
       từ đó OrderService/WebMvc không còn đọc/ghi thẳng bảng của CartService.

   Chạy (ví dụ trên database THỬ, không phải database thật):
     sqlcmd -S localhost -E -C -b -v NguonDb=YukiGamingStore_Thu CartDb=YukiGamingStore_Cart -f 65001 -i db\25_tach_database_cart.sql
   ===================================================================== */
:on error exit
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_ID(N'$(CartDb)') IS NULL
    EXEC(N'CREATE DATABASE [$(CartDb)]');
GO

USE [$(CartDb)];
GO

IF OBJECT_ID(N'dbo.ma_giam_gias') IS NULL
BEGIN
    BEGIN TRANSACTION;
    -- SELECT INTO giữ nguyên kiểu cột và thuộc tính IDENTITY của cột id.
    SELECT * INTO dbo.ma_giam_gias FROM [$(NguonDb)].dbo.ma_giam_gias;
    ALTER TABLE dbo.ma_giam_gias ADD CONSTRAINT PK_ma_giam_gias PRIMARY KEY CLUSTERED (id);
    COMMIT TRANSACTION;
END
GO

IF OBJECT_ID(N'dbo.luot_dung_ma_giam_gias') IS NULL
BEGIN
    BEGIN TRANSACTION; -- tạo bảng và ghi lượt cũ cùng lúc: đứt giữa chừng thì chạy lại vẫn ghi đủ
    CREATE TABLE dbo.luot_dung_ma_giam_gias (
        id             BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_luot_dung_ma_giam_gias PRIMARY KEY,
        ma_giam_gia_id BIGINT        NOT NULL CONSTRAINT FK_luot_dung_ma_giam_gia REFERENCES dbo.ma_giam_gias(id),
        ma_don_hang    NVARCHAR(50)  NOT NULL,
        so_tien_giam   DECIMAL(18,2) NOT NULL,
        created_at     DATETIME2     NOT NULL,
        released_at    DATETIME2     NULL
    );
    CREATE UNIQUE INDEX UX_luot_dung_ma_giam_gias_ma_don_hang ON dbo.luot_dung_ma_giam_gias(ma_don_hang);

    INSERT INTO dbo.luot_dung_ma_giam_gias (ma_giam_gia_id, ma_don_hang, so_tien_giam, created_at, released_at)
    SELECT d.ma_giam_gia_id, d.ma_don_hang, d.giam_gia, ISNULL(d.created_at, SYSDATETIME()),
           CASE WHEN d.trang_thai_don_hang = N'da_huy' THEN ISNULL(d.updated_at, SYSDATETIME()) END
    FROM [$(NguonDb)].dbo.don_hangs d
    WHERE d.ma_giam_gia_id IS NOT NULL
      AND EXISTS (SELECT 1 FROM dbo.ma_giam_gias m WHERE m.id = d.ma_giam_gia_id);
    COMMIT TRANSACTION;
END
GO

USE [$(NguonDb)];
GO

IF OBJECT_ID(N'dbo.ma_giam_gias', N'U') IS NOT NULL
BEGIN
    -- Chỉ xóa bảng gốc khi MỌI dòng của nó đã nằm nguyên vẹn ở database mới.
    IF EXISTS (SELECT * FROM dbo.ma_giam_gias EXCEPT SELECT * FROM [$(CartDb)].dbo.ma_giam_gias)
        THROW 50025, N'Bảng ma_giam_gias ở $(NguonDb) có dòng chưa có (hoặc khác) ở $(CartDb). Chưa xóa gì ở $(NguonDb). Nếu $(CartDb) là database cũ còn sót thì sao lưu rồi đổi tên nó, sau đó chạy lại.', 1;

    DECLARE @fk SYSNAME = (SELECT TOP 1 name FROM sys.foreign_keys
                           WHERE parent_object_id = OBJECT_ID(N'dbo.don_hangs')
                             AND referenced_object_id = OBJECT_ID(N'dbo.ma_giam_gias'));
    IF @fk IS NOT NULL
        EXEC(N'ALTER TABLE dbo.don_hangs DROP CONSTRAINT [' + @fk + N']');
    DROP TABLE dbo.ma_giam_gias;
END
GO

PRINT N'Đã tách mã giảm giá sang database $(CartDb).';
