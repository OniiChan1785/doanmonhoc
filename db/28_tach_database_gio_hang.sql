/* =====================================================================
   28_tach_database_gio_hang.sql — Database per Service: giỏ hàng về CartService (nhánh thử)

   Trước: giỏ hàng chỉ nằm trong Session của WebMvc (RAM), bảng gio_hangs/gio_hang_items là dữ liệu mẫu cũ không ai dùng.
   Sau:  CartService lưu giỏ trong database riêng $(CartDb). Mỗi giỏ có mã ma_gio:
           u-<tai_khoan_id>  giỏ của tài khoản (đăng nhập máy nào cũng thấy)
           g-<32 ký tự hex>  giỏ của khách chưa đăng nhập (mã nằm trong cookie)
         Dòng giỏ lưu kèm tên/ảnh/giá lúc thêm để hiển thị nhanh; mở giỏ/thanh toán thì CartService lấy lại giá mới từ Catalog.

   Script chép 2 bảng cũ từ $(NguonDb) sang $(CartDb), thêm cột mới, rồi xóa 2 bảng ở $(NguonDb)
   (bỏ luôn khóa ngoại gio_hang_items -> san_phams vì khác database).
   Giỏ cũ có tai_khoan_id thành u-<id>; giỏ cũ theo session (không còn khớp cookie nào) thành cu-<id>, chỉ để lưu lại.

   Chạy (trên database THỬ, không phải database thật):
     sqlcmd -S localhost -E -C -b -v NguonDb=YukiGamingStore_Thu CartDb=YukiGamingStore_Cart -f 65001 -i db\28_tach_database_gio_hang.sql
   ===================================================================== */
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_ID(N'$(CartDb)') IS NULL
    EXEC(N'CREATE DATABASE [$(CartDb)]');
GO

USE [$(CartDb)];
GO

IF OBJECT_ID(N'dbo.gio_hangs') IS NULL
BEGIN
    SELECT * INTO dbo.gio_hangs FROM [$(NguonDb)].dbo.gio_hangs;
    ALTER TABLE dbo.gio_hangs ADD CONSTRAINT PK_gio_hangs PRIMARY KEY CLUSTERED (id);

    SELECT * INTO dbo.gio_hang_items FROM [$(NguonDb)].dbo.gio_hang_items;
    ALTER TABLE dbo.gio_hang_items ADD CONSTRAINT PK_gio_hang_items PRIMARY KEY CLUSTERED (id);
END
GO

IF COL_LENGTH(N'dbo.gio_hangs', N'ma_gio') IS NULL
    ALTER TABLE dbo.gio_hangs ADD
        ma_gio nvarchar(80) NULL,
        ma_giam_gia nvarchar(50) NULL,
        giam_gia decimal(18,2) NOT NULL CONSTRAINT DF_gio_hangs_giam_gia DEFAULT (0);
IF COL_LENGTH(N'dbo.gio_hang_items', N'so_thu_tu') IS NULL
    ALTER TABLE dbo.gio_hang_items ADD
        so_thu_tu int NULL,
        ten nvarchar(255) NULL,
        slug nvarchar(255) NULL,
        anh nvarchar(500) NULL,
        thuong_hieu nvarchar(255) NULL;
GO

-- Mã giỏ cho dữ liệu cũ: mỗi tài khoản chỉ giữ 1 giỏ (mới nhất) là u-<id>, còn lại cu-<id>.
WITH ranked AS (
    SELECT id, tai_khoan_id, ma_gio,
           ROW_NUMBER() OVER (PARTITION BY tai_khoan_id ORDER BY ISNULL(updated_at, created_at) DESC, id DESC) AS rn
    FROM dbo.gio_hangs
)
UPDATE ranked
SET ma_gio = CASE WHEN tai_khoan_id IS NOT NULL AND rn = 1
                  THEN N'u-' + CAST(tai_khoan_id AS nvarchar(20))
                  ELSE N'cu-' + CAST(id AS nvarchar(20)) END
WHERE ma_gio IS NULL;

-- Số thứ tự dòng trong giỏ (trang giỏ hàng dùng số này để sửa/xóa dòng).
WITH numbered AS (
    SELECT so_thu_tu, ROW_NUMBER() OVER (PARTITION BY gio_hang_id ORDER BY id) AS rn
    FROM dbo.gio_hang_items
)
UPDATE numbered SET so_thu_tu = rn WHERE so_thu_tu IS NULL;

-- Tên/ảnh/thương hiệu chép từ catalog cho dòng giỏ cũ. Chạy lại sau khi file 29 đã chuyển san_phams khỏi $(NguonDb)
-- thì bỏ qua (tên đã chép từ lần đầu). Dùng SQL động để không bị lỗi tên bảng khi bảng nguồn không còn.
IF OBJECT_ID(N'[$(NguonDb)].dbo.san_phams', N'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM dbo.gio_hang_items WHERE ten IS NULL)
    EXEC sys.sp_executesql N'
UPDATE i
SET ten = ISNULL(sp.ten, N''Sản phẩm #'' + CAST(i.san_pham_id AS nvarchar(20))),
    slug = sp.slug,
    thuong_hieu = th.ten,
    anh = (SELECT TOP 1 h.duong_dan FROM [$(NguonDb)].dbo.hinh_anh_san_pham h
           WHERE h.san_pham_id = i.san_pham_id ORDER BY h.is_main DESC, h.thu_tu)
FROM dbo.gio_hang_items i
LEFT JOIN [$(NguonDb)].dbo.san_phams sp ON sp.id = i.san_pham_id
LEFT JOIN [$(NguonDb)].dbo.thuong_hieu th ON th.id = sp.thuong_hieu_id
WHERE i.ten IS NULL;';
GO

ALTER TABLE dbo.gio_hangs ALTER COLUMN ma_gio nvarchar(80) NOT NULL;
ALTER TABLE dbo.gio_hang_items ALTER COLUMN so_thu_tu int NOT NULL;
ALTER TABLE dbo.gio_hang_items ALTER COLUMN ten nvarchar(255) NOT NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_gio_hangs_ma_gio')
    CREATE UNIQUE INDEX UX_gio_hangs_ma_gio ON dbo.gio_hangs(ma_gio);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_gio_hang_items_gio_hang_id')
    CREATE INDEX IX_gio_hang_items_gio_hang_id ON dbo.gio_hang_items(gio_hang_id);
IF OBJECT_ID(N'dbo.FK_gio_hang_items_gio_hangs') IS NULL
    ALTER TABLE dbo.gio_hang_items ADD CONSTRAINT FK_gio_hang_items_gio_hangs
        FOREIGN KEY (gio_hang_id) REFERENCES dbo.gio_hangs(id) ON DELETE CASCADE;
GO

USE [$(NguonDb)];
GO

IF OBJECT_ID(N'dbo.gio_hang_items') IS NOT NULL
    DROP TABLE dbo.gio_hang_items;   -- khóa ngoại của chính bảng này (tới gio_hangs, san_phams) bị xóa theo
IF OBJECT_ID(N'dbo.gio_hangs') IS NOT NULL
    DROP TABLE dbo.gio_hangs;
GO

PRINT N'Đã tách gio_hangs, gio_hang_items sang $(CartDb).';
GO
