/* =====================================================================
   27_tach_database_user.sql — Database per Service cho UserService (nhánh thử)

   Tách dữ liệu tài khoản ra database riêng của UserService:
     - Tạo database $(UserDb), chép bảng tai_khoans và password_reset_tokens từ $(NguonDb)
       (giữ khóa chính, chỉ mục, giá trị mặc định và khóa ngoại password_reset_tokens -> tai_khoans).
     - Ở $(NguonDb): bỏ các khóa ngoại trỏ tới tai_khoans (dia_chis, don_hangs, danh_gia_san_pham, phieu_nhaps,
       wishlists, yeu_cau_hoan_tra) rồi xóa 2 bảng. Các cột tai_khoan_id ở lại, chỉ còn là số tham chiếu.
       Từ đó WebMvc không còn đọc/ghi thẳng tài khoản mà gọi API api/users/...

   Chạy (trên database THỬ, không phải database thật):
     sqlcmd -S localhost -E -C -b -v NguonDb=YukiGamingStore_Thu UserDb=YukiGamingStore_User -f 65001 -i db\27_tach_database_user.sql
   ===================================================================== */
:on error exit
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_ID(N'$(UserDb)') IS NULL
    EXEC(N'CREATE DATABASE [$(UserDb)]');
GO

USE [$(UserDb)];
GO

IF OBJECT_ID(N'dbo.tai_khoans') IS NULL
BEGIN
    BEGIN TRANSACTION; -- 2 bảng cùng sang hoặc không bảng nào sang
    -- SELECT INTO giữ nguyên kiểu cột và thuộc tính IDENTITY của cột id (không chép mặc định/khóa: thêm lại bên dưới).
    SELECT * INTO dbo.tai_khoans FROM [$(NguonDb)].dbo.tai_khoans;
    ALTER TABLE dbo.tai_khoans ADD CONSTRAINT PK_tai_khoans PRIMARY KEY CLUSTERED (id);
    ALTER TABLE dbo.tai_khoans ADD CONSTRAINT DF_tai_khoans_so_lan_dang_nhap_sai DEFAULT (0) FOR so_lan_dang_nhap_sai;

    SELECT * INTO dbo.password_reset_tokens FROM [$(NguonDb)].dbo.password_reset_tokens;
    ALTER TABLE dbo.password_reset_tokens ADD CONSTRAINT PK_password_reset_tokens PRIMARY KEY CLUSTERED (id);
    ALTER TABLE dbo.password_reset_tokens ADD CONSTRAINT DF_password_reset_tokens_attempts DEFAULT (0) FOR attempts;
    ALTER TABLE dbo.password_reset_tokens ADD CONSTRAINT FK_password_reset_tokens_tai_khoans
        FOREIGN KEY (tai_khoan_id) REFERENCES dbo.tai_khoans(id) ON DELETE CASCADE; -- như db/04
    CREATE INDEX IX_password_reset_tokens_token ON dbo.password_reset_tokens(token);
    CREATE INDEX IX_password_reset_tokens_tai_khoan_id ON dbo.password_reset_tokens(tai_khoan_id);
    COMMIT TRANSACTION;
END
GO

USE [$(NguonDb)];
GO

-- Chỉ xóa bảng gốc khi MỌI dòng của nó đã nằm nguyên vẹn ở database mới. Kiểm tra trước khi bỏ khóa ngoại.
IF (OBJECT_ID(N'dbo.tai_khoans', N'U') IS NOT NULL AND OBJECT_ID(N'[$(UserDb)].dbo.tai_khoans', N'U') IS NULL)
   OR (OBJECT_ID(N'dbo.password_reset_tokens', N'U') IS NOT NULL AND OBJECT_ID(N'[$(UserDb)].dbo.password_reset_tokens', N'U') IS NULL)
    THROW 50027, N'$(UserDb) thiếu bảng tai_khoans hoặc password_reset_tokens. Chưa xóa gì ở $(NguonDb).', 1;
IF OBJECT_ID(N'dbo.tai_khoans', N'U') IS NOT NULL
    IF EXISTS (SELECT * FROM dbo.tai_khoans EXCEPT SELECT * FROM [$(UserDb)].dbo.tai_khoans)
        THROW 50027, N'Bảng tai_khoans ở $(NguonDb) có dòng chưa có (hoặc khác) ở $(UserDb). Chưa xóa gì ở $(NguonDb). Nếu $(UserDb) là database cũ còn sót thì sao lưu rồi đổi tên nó, sau đó chạy lại.', 1;
IF OBJECT_ID(N'dbo.password_reset_tokens', N'U') IS NOT NULL
    IF EXISTS (SELECT * FROM dbo.password_reset_tokens EXCEPT SELECT * FROM [$(UserDb)].dbo.password_reset_tokens)
        THROW 50027, N'Bảng password_reset_tokens ở $(NguonDb) có dòng chưa có (hoặc khác) ở $(UserDb). Chưa xóa gì ở $(NguonDb). Nếu $(UserDb) là database cũ còn sót thì sao lưu rồi đổi tên nó, sau đó chạy lại.', 1;
GO

-- Bỏ mọi khóa ngoại trỏ tới tai_khoans (khác database thì không giữ được khóa ngoại).
DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'ALTER TABLE ' + QUOTENAME(OBJECT_SCHEMA_NAME(parent_object_id)) + N'.' + QUOTENAME(OBJECT_NAME(parent_object_id))
             + N' DROP CONSTRAINT ' + QUOTENAME(name) + N';' + CHAR(10)
FROM sys.foreign_keys
WHERE referenced_object_id = OBJECT_ID(N'dbo.tai_khoans')
  AND parent_object_id <> ISNULL(OBJECT_ID(N'dbo.password_reset_tokens'), 0);
PRINT @sql;
EXEC sys.sp_executesql @sql;
GO

IF OBJECT_ID(N'dbo.password_reset_tokens') IS NOT NULL
    DROP TABLE dbo.password_reset_tokens;
IF OBJECT_ID(N'dbo.tai_khoans') IS NOT NULL
    DROP TABLE dbo.tai_khoans;
GO

PRINT N'Đã tách tai_khoans, password_reset_tokens sang $(UserDb).';
GO
