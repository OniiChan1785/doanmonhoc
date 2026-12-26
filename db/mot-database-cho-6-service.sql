/* =====================================================================
   mot-database-cho-6-service.sql — Chạy code 6 service trên 1 database duy nhất (Azure SQL, hoặc máy chỉ muốn 1 database).

   Dùng THAY cho db/25..30, chạy sau 03..24 và TRƯỚC 31, 32, 33. Azure SQL không chạy được 25..30 vì các file đó tạo
   database, sao lưu/khôi phục và truy vấn chéo database.
   Cả 6 chuỗi kết nối (Default, Catalog, Cart, Order, Payment, User) cùng trỏ vào database này; mỗi service vẫn chỉ
   đọc/ghi bảng của mình. Script thêm cho đủ các bảng/cột/chỉ mục như sau khi tách:
     - Cart:    luot_dung_ma_giam_gias (mới, ghi sẵn lượt dùng của đơn cũ), gio_hangs/gio_hang_items thêm cột mới (db/28)
     - Payment: chỉ mục duy nhất thanh_toans(don_hang_id)
     - User:    giá trị mặc định + chỉ mục như db/27
     - Catalog: kho_theo_don (mới)
     - Bỏ khóa ngoại giữa 2 nhóm bảng của 2 service khác nhau (giống khi tách thật).
   Không xóa bảng, không xóa dữ liệu. Chạy lại lần nữa không thay đổi gì.
   KHÔNG chạy trên database còn định tách thành 6 (db/25..30): đã chạy file này thì phải khôi phục lại file .bak rồi mới tách.

   Chạy trên máy: .\scripts\Update-DatabaseSchema.ps1 -Database <ten> -SingleDatabase
   Chạy tay:      sqlcmd -S <server> -d <database> ... -b -I -f 65001 -i db\mot-database-cho-6-service.sql
   Toàn bộ nằm trong 1 transaction; lỗi giữa chừng thì sqlcmd -b dừng, kết nối đóng, mọi thay đổi bị hủy.
   ===================================================================== */
SET NOCOUNT ON;
SET XACT_ABORT ON;
GO
IF OBJECT_ID(N'dbo.san_phams', N'U') IS NULL OR OBJECT_ID(N'dbo.don_hangs', N'U') IS NULL OR OBJECT_ID(N'dbo.ma_giam_gias', N'U') IS NULL
   OR OBJECT_ID(N'dbo.thanh_toans', N'U') IS NULL OR OBJECT_ID(N'dbo.tai_khoans', N'U') IS NULL
   OR OBJECT_ID(N'dbo.gio_hangs', N'U') IS NULL OR OBJECT_ID(N'dbo.gio_hang_items', N'U') IS NULL
    THROW 50001, N'Database thiếu bảng của bản 1 database (03..24). Dừng, không thay đổi gì.', 1;
GO
BEGIN TRANSACTION;
GO

/* ---------- CartService: lượt dùng mã giảm giá (db/25) ---------- */
IF OBJECT_ID(N'dbo.luot_dung_ma_giam_gias', N'U') IS NULL
BEGIN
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
    FROM dbo.don_hangs d
    WHERE d.ma_giam_gia_id IS NOT NULL
      AND EXISTS (SELECT 1 FROM dbo.ma_giam_gias m WHERE m.id = d.ma_giam_gia_id);
END
GO

/* ---------- CartService: giỏ hàng lưu trong database (db/28) ---------- */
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

WITH numbered AS (
    SELECT so_thu_tu, ROW_NUMBER() OVER (PARTITION BY gio_hang_id ORDER BY id) AS rn
    FROM dbo.gio_hang_items
)
UPDATE numbered SET so_thu_tu = rn WHERE so_thu_tu IS NULL;

UPDATE i
SET ten = ISNULL(sp.ten, N'Sản phẩm #' + CAST(i.san_pham_id AS nvarchar(20))),
    slug = sp.slug,
    thuong_hieu = th.ten,
    anh = (SELECT TOP 1 h.duong_dan FROM dbo.hinh_anh_san_pham h
           WHERE h.san_pham_id = i.san_pham_id ORDER BY h.is_main DESC, h.thu_tu)
FROM dbo.gio_hang_items i
LEFT JOIN dbo.san_phams sp ON sp.id = i.san_pham_id
LEFT JOIN dbo.thuong_hieu th ON th.id = sp.thuong_hieu_id
WHERE i.ten IS NULL;
GO
-- Chỉ mục trên ma_gio chưa có = lần chạy đầu: đặt NOT NULL trước khi tạo chỉ mục (có chỉ mục rồi thì không ALTER được cột).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.gio_hangs') AND name = N'UX_gio_hangs_ma_gio')
BEGIN
    ALTER TABLE dbo.gio_hangs ALTER COLUMN ma_gio nvarchar(80) NOT NULL;
    ALTER TABLE dbo.gio_hang_items ALTER COLUMN so_thu_tu int NOT NULL;
    ALTER TABLE dbo.gio_hang_items ALTER COLUMN ten nvarchar(255) NOT NULL;
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.gio_hangs') AND name = N'UX_gio_hangs_ma_gio')
    CREATE UNIQUE INDEX UX_gio_hangs_ma_gio ON dbo.gio_hangs(ma_gio);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.gio_hang_items') AND name = N'IX_gio_hang_items_gio_hang_id')
    CREATE INDEX IX_gio_hang_items_gio_hang_id ON dbo.gio_hang_items(gio_hang_id);
-- Xóa giỏ thì xóa luôn các dòng (giống db/28): thay khóa ngoại cũ (không cascade) bằng khóa có ON DELETE CASCADE.
IF OBJECT_ID(N'dbo.FK_gio_hang_items_gio_hangs') IS NULL
BEGIN
    DECLARE @old nvarchar(max) = N'';
    SELECT @old += N'ALTER TABLE dbo.gio_hang_items DROP CONSTRAINT ' + QUOTENAME(name) + N';'
    FROM sys.foreign_keys
    WHERE parent_object_id = OBJECT_ID(N'dbo.gio_hang_items') AND referenced_object_id = OBJECT_ID(N'dbo.gio_hangs');
    EXEC sys.sp_executesql @old;
    ALTER TABLE dbo.gio_hang_items ADD CONSTRAINT FK_gio_hang_items_gio_hangs
        FOREIGN KEY (gio_hang_id) REFERENCES dbo.gio_hangs(id) ON DELETE CASCADE;
END
GO

/* ---------- PaymentService: mỗi đơn 1 giao dịch (db/26) ---------- */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.thanh_toans') AND name = N'IX_thanh_toans_don_hang_id')
    CREATE UNIQUE INDEX IX_thanh_toans_don_hang_id ON dbo.thanh_toans(don_hang_id);
GO

/* ---------- UserService: mặc định + chỉ mục (db/27) ---------- */
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.tai_khoans')
               AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.tai_khoans'), N'so_lan_dang_nhap_sai', 'ColumnId'))
    ALTER TABLE dbo.tai_khoans ADD CONSTRAINT DF_tai_khoans_so_lan_dang_nhap_sai DEFAULT (0) FOR so_lan_dang_nhap_sai;
IF NOT EXISTS (SELECT 1 FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.password_reset_tokens')
               AND parent_column_id = COLUMNPROPERTY(OBJECT_ID(N'dbo.password_reset_tokens'), N'attempts', 'ColumnId'))
    ALTER TABLE dbo.password_reset_tokens ADD CONSTRAINT DF_password_reset_tokens_attempts DEFAULT (0) FOR attempts;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.password_reset_tokens') AND name = N'IX_password_reset_tokens_token')
    CREATE INDEX IX_password_reset_tokens_token ON dbo.password_reset_tokens(token);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.password_reset_tokens') AND name = N'IX_password_reset_tokens_tai_khoan_id')
    CREATE INDEX IX_password_reset_tokens_tai_khoan_id ON dbo.password_reset_tokens(tai_khoan_id);
GO

/* ---------- CatalogService: sổ giữ/trả kho theo đơn và phiếu nhập (db/29) ---------- */
IF OBJECT_ID(N'dbo.kho_theo_don', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.kho_theo_don (
        id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_kho_theo_don PRIMARY KEY,
        ma_don_hang nvarchar(50) NOT NULL,
        loai nvarchar(10) NOT NULL CONSTRAINT CK_kho_theo_don_loai CHECK (loai IN (N'giu', N'tra', N'nhap', N'huy_nhap')),
        created_at datetime2 NOT NULL CONSTRAINT DF_kho_theo_don_created_at DEFAULT (SYSDATETIME())
    );
    CREATE UNIQUE INDEX UX_kho_theo_don_ma_don_hang_loai ON dbo.kho_theo_don(ma_don_hang, loai);
END
GO

/* ---------- Bỏ khóa ngoại giữa bảng của 2 service khác nhau ---------- */
DECLARE @nhom TABLE (bang sysname PRIMARY KEY, service sysname NOT NULL);
INSERT @nhom VALUES
    (N'ma_giam_gias', N'Cart'), (N'luot_dung_ma_giam_gias', N'Cart'), (N'gio_hangs', N'Cart'), (N'gio_hang_items', N'Cart'),
    (N'thanh_toans', N'Payment'),
    (N'tai_khoans', N'User'), (N'password_reset_tokens', N'User'),
    (N'san_phams', N'Catalog'), (N'bien_the_san_pham', N'Catalog'), (N'hinh_anh_san_pham', N'Catalog'), (N'thong_so_san_pham', N'Catalog'),
    (N'danh_mucs', N'Catalog'), (N'thuong_hieu', N'Catalog'), (N'san_pham_2nd', N'Catalog'), (N'kho_theo_don', N'Catalog'),
    (N'don_hangs', N'Order'), (N'chi_tiet_don_hangs', N'Order');
DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'ALTER TABLE ' + QUOTENAME(OBJECT_SCHEMA_NAME(fk.parent_object_id)) + N'.' + QUOTENAME(OBJECT_NAME(fk.parent_object_id))
             + N' DROP CONSTRAINT ' + QUOTENAME(fk.name) + N';' + CHAR(10)
FROM sys.foreign_keys fk
LEFT JOIN @nhom p ON p.bang = OBJECT_NAME(fk.parent_object_id)
LEFT JOIN @nhom r ON r.bang = OBJECT_NAME(fk.referenced_object_id)
WHERE ISNULL(p.service, N'WebMvc') <> ISNULL(r.service, N'WebMvc');
IF LEN(@sql) > 0 PRINT N'Bỏ khóa ngoại giữa 2 service:' + CHAR(10) + @sql;
EXEC sys.sp_executesql @sql;
GO

COMMIT TRANSACTION;
GO
PRINT N'Xong: database dùng được cho 6 chuỗi kết nối (Database per Service mức logic).';
GO
