/* =====================================================================
   29_tach_database_catalog_order.sql — Database per Service cho CatalogService và OrderService (nhánh thử, mức service)

   Sau script này:
     $(CatalogDb)  (CatalogService)  san_phams, bien_the_san_pham, hinh_anh_san_pham, thong_so_san_pham,
                                     danh_mucs, thuong_hieu, san_pham_2nd + kho_theo_don (sổ giữ/trả kho theo đơn, mới)
     $(OrderDb)    (OrderService)    don_hangs, chi_tiet_don_hangs
     $(NguonDb)    (WebMvc)          các bảng còn lại (banner, thông báo, địa chỉ, đánh giá, nhập kho, hoàn trả...)

   Cách làm: sao lưu $(NguonDb) (COPY_ONLY) rồi khôi phục thành 2 database mới — giữ nguyên khóa chính, chỉ mục
   (kể cả UX_don_hangs_ma_don_hang), giá trị mặc định, ràng buộc. Mỗi database mới chỉ giữ bảng của mình.
   Khóa ngoại giữa 2 nhóm (vd. chi_tiet_don_hangs -> san_phams) bị bỏ vì khác database.

   Ở $(NguonDb): xóa các bảng đã chuyển, KHÔNG tạo synonym: WebMvc (trang khách lẫn trang admin) đọc/ghi sản phẩm và
   đơn hàng qua API của CatalogService/OrderService. OrderService không chạm bảng sản phẩm, giữ/trả kho qua API
   của CatalogService. (Bản cũ của script này tạo 9 synonym; database đã tách bằng bản cũ thì chạy thêm db\30.)

   Chạy (trên database THỬ, không phải database thật):
     sqlcmd -S localhost -E -C -b -v NguonDb=YukiGamingStore_Thu CatalogDb=YukiGamingStore_Catalog OrderDb=YukiGamingStore_Order -f 65001 -i db\29_tach_database_catalog_order.sql
   File sao lưu tạm: <thư mục Backup mặc định của SQL Server>\$(NguonDb)_tach_29.bak (xóa tay nếu không cần).
   ===================================================================== */
:on error exit
SET NOCOUNT ON;
SET XACT_ABORT ON;
USE master;
GO

IF DB_ID(N'$(CatalogDb)') IS NULL OR DB_ID(N'$(OrderDb)') IS NULL
BEGIN
    IF OBJECT_ID(N'[$(NguonDb)].dbo.san_phams', N'U') IS NULL OR OBJECT_ID(N'[$(NguonDb)].dbo.don_hangs', N'U') IS NULL
        THROW 50001, N'$(NguonDb) không còn bảng san_phams/don_hangs (đã tách?). Dừng.', 1;

    DECLARE @bak nvarchar(4000) = CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(4000)) + N'\$(NguonDb)_tach_29.bak';
    DECLARE @dir nvarchar(4000) = CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(4000));
    DECLARE @dataName sysname = (SELECT name FROM sys.master_files WHERE database_id = DB_ID(N'$(NguonDb)') AND type = 0);
    DECLARE @logName sysname = (SELECT name FROM sys.master_files WHERE database_id = DB_ID(N'$(NguonDb)') AND type = 1);
    DECLARE @mdf nvarchar(4000), @ldf nvarchar(4000);

    BACKUP DATABASE [$(NguonDb)] TO DISK = @bak WITH COPY_ONLY, INIT, FORMAT;

    IF DB_ID(N'$(CatalogDb)') IS NULL
    BEGIN
        SET @mdf = @dir + N'$(CatalogDb).mdf'; SET @ldf = @dir + N'$(CatalogDb)_log.ldf';
        RESTORE DATABASE [$(CatalogDb)] FROM DISK = @bak WITH MOVE @dataName TO @mdf, MOVE @logName TO @ldf;
    END
    IF DB_ID(N'$(OrderDb)') IS NULL
    BEGIN
        SET @mdf = @dir + N'$(OrderDb).mdf'; SET @ldf = @dir + N'$(OrderDb)_log.ldf';
        RESTORE DATABASE [$(OrderDb)] FROM DISK = @bak WITH MOVE @dataName TO @mdf, MOVE @logName TO @ldf;
    END
END
GO

/* ---------- Kiểm tra trước khi xóa bất cứ bảng nào ----------
   $(CatalogDb)/$(OrderDb) có sẵn từ trước (không phải vừa khôi phục ở trên) thì có thể là bản cũ hoặc database khác.
   Bảng nào còn ở $(NguonDb) thì mọi dòng của nó phải nằm nguyên vẹn ở database mới, không thì dừng, chưa xóa gì.
   Đã tách xong rồi chạy lại: $(NguonDb) không còn các bảng này nên bỏ qua. */
USE [$(NguonDb)];
GO
DECLARE @chuyen TABLE (stt int IDENTITY(1,1) PRIMARY KEY, bang sysname, sang sysname);
INSERT INTO @chuyen (bang, sang) VALUES
    (N'san_phams', N'$(CatalogDb)'), (N'bien_the_san_pham', N'$(CatalogDb)'), (N'hinh_anh_san_pham', N'$(CatalogDb)'),
    (N'thong_so_san_pham', N'$(CatalogDb)'), (N'danh_mucs', N'$(CatalogDb)'), (N'thuong_hieu', N'$(CatalogDb)'),
    (N'san_pham_2nd', N'$(CatalogDb)'), (N'don_hangs', N'$(OrderDb)'), (N'chi_tiet_don_hangs', N'$(OrderDb)');
DECLARE @i int = 0, @bang sysname, @sang sysname, @cot nvarchar(max), @sql nvarchar(max), @khac int, @loi nvarchar(1000);
WHILE 1 = 1
BEGIN
    SELECT TOP 1 @i = stt, @bang = bang, @sang = sang FROM @chuyen WHERE stt > @i ORDER BY stt;
    IF @@ROWCOUNT = 0 BREAK;
    IF OBJECT_ID(N'dbo.' + QUOTENAME(@bang), N'U') IS NULL CONTINUE;

    SET @khac = 1;
    IF OBJECT_ID(QUOTENAME(@sang) + N'.dbo.' + QUOTENAME(@bang), N'U') IS NOT NULL
    BEGIN
        SET @cot = N'';
        SELECT @cot += CASE WHEN @cot = N'' THEN N'' ELSE N', ' END + QUOTENAME(name)
        FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.' + QUOTENAME(@bang)) ORDER BY column_id;
        SET @sql = N'SELECT @khac = COUNT(*) FROM (SELECT ' + @cot + N' FROM dbo.' + QUOTENAME(@bang)
            + N' EXCEPT SELECT ' + @cot + N' FROM ' + QUOTENAME(@sang) + N'.dbo.' + QUOTENAME(@bang) + N') t';
        EXEC sys.sp_executesql @sql, N'@khac int OUTPUT', @khac OUTPUT;
    END
    IF ISNULL(@khac, 1) <> 0
    BEGIN
        SET @loi = N'Bảng ' + @bang + N' ở $(NguonDb) có dòng chưa có (hoặc khác) ở ' + @sang
            + N'. Chưa xóa gì. Nếu ' + @sang + N' là database cũ còn sót thì sao lưu rồi đổi tên nó, sau đó chạy lại.';
        THROW 50029, @loi, 1;
    END
END
GO

/* ---------- Database của CatalogService: chỉ giữ bảng sản phẩm ---------- */
USE [$(CatalogDb)];
GO
DECLARE @keep TABLE (name sysname PRIMARY KEY);
INSERT @keep VALUES (N'san_phams'), (N'bien_the_san_pham'), (N'hinh_anh_san_pham'), (N'thong_so_san_pham'),
                    (N'danh_mucs'), (N'thuong_hieu'), (N'san_pham_2nd'), (N'kho_theo_don');
DECLARE @sql nvarchar(max) = N'';
-- Bỏ khóa ngoại có ít nhất 1 đầu là bảng không giữ.
SELECT @sql += N'ALTER TABLE ' + QUOTENAME(OBJECT_NAME(fk.parent_object_id)) + N' DROP CONSTRAINT ' + QUOTENAME(fk.name) + N';' + CHAR(10)
FROM sys.foreign_keys fk
WHERE OBJECT_NAME(fk.parent_object_id) NOT IN (SELECT name FROM @keep)
   OR OBJECT_NAME(fk.referenced_object_id) NOT IN (SELECT name FROM @keep);
EXEC sys.sp_executesql @sql;
SET @sql = N'';
SELECT @sql += N'DROP TABLE dbo.' + QUOTENAME(t.name) + N';' + CHAR(10)
FROM sys.tables t WHERE t.name NOT IN (SELECT name FROM @keep);
EXEC sys.sp_executesql @sql;
GO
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
-- Sổ ghi cả phiếu nhập kho (mã phiếu PN...): "nhap" khi tạo phiếu, "huy_nhap" khi hủy phiếu.
-- Bản chạy trước chỉ cho "giu"/"tra": nới ràng buộc nếu còn bản cũ.
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_kho_theo_don_loai' AND definition NOT LIKE N'%nhap%')
BEGIN
    ALTER TABLE dbo.kho_theo_don DROP CONSTRAINT CK_kho_theo_don_loai;
    ALTER TABLE dbo.kho_theo_don ADD CONSTRAINT CK_kho_theo_don_loai CHECK (loai IN (N'giu', N'tra', N'nhap', N'huy_nhap'));
END
GO

/* ---------- Database của OrderService: chỉ giữ bảng đơn hàng ---------- */
USE [$(OrderDb)];
GO
DECLARE @keep TABLE (name sysname PRIMARY KEY);
INSERT @keep VALUES (N'don_hangs'), (N'chi_tiet_don_hangs'), (N'don_hang_dang_tao'); -- don_hang_dang_tao: db/33
DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'ALTER TABLE ' + QUOTENAME(OBJECT_NAME(fk.parent_object_id)) + N' DROP CONSTRAINT ' + QUOTENAME(fk.name) + N';' + CHAR(10)
FROM sys.foreign_keys fk
WHERE OBJECT_NAME(fk.parent_object_id) NOT IN (SELECT name FROM @keep)
   OR OBJECT_NAME(fk.referenced_object_id) NOT IN (SELECT name FROM @keep);
EXEC sys.sp_executesql @sql;
SET @sql = N'';
SELECT @sql += N'DROP TABLE dbo.' + QUOTENAME(t.name) + N';' + CHAR(10)
FROM sys.tables t WHERE t.name NOT IN (SELECT name FROM @keep);
EXEC sys.sp_executesql @sql;
GO

/* ---------- Database còn lại (WebMvc): xóa bảng đã chuyển ---------- */
USE [$(NguonDb)];
GO
DECLARE @moved TABLE (name sysname PRIMARY KEY);
INSERT @moved VALUES
    -- sang $(CatalogDb)
    (N'san_phams'), (N'bien_the_san_pham'), (N'hinh_anh_san_pham'), (N'thong_so_san_pham'),
    (N'danh_mucs'), (N'thuong_hieu'), (N'san_pham_2nd'),
    -- sang $(OrderDb)
    (N'don_hangs'), (N'chi_tiet_don_hangs');
DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'ALTER TABLE ' + QUOTENAME(OBJECT_NAME(fk.parent_object_id)) + N' DROP CONSTRAINT ' + QUOTENAME(fk.name) + N';' + CHAR(10)
FROM sys.foreign_keys fk
WHERE OBJECT_NAME(fk.parent_object_id) IN (SELECT name FROM @moved)
   OR OBJECT_NAME(fk.referenced_object_id) IN (SELECT name FROM @moved);
EXEC sys.sp_executesql @sql;
SET @sql = N'';
SELECT @sql += N'DROP TABLE dbo.' + QUOTENAME(m.name) + N';' + CHAR(10)
FROM @moved m WHERE OBJECT_ID(N'dbo.' + m.name, N'U') IS NOT NULL;
EXEC sys.sp_executesql @sql;
GO

PRINT N'Đã tách: sản phẩm -> $(CatalogDb), đơn hàng -> $(OrderDb). WebMvc dùng API của 2 service, không dùng synonym.';
GO
