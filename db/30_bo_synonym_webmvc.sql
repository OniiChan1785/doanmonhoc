/* =====================================================================
   30_bo_synonym_webmvc.sql — Bỏ synonym sản phẩm/đơn hàng ở database của WebMvc (nhánh thử, Database per Service)

   Bản cũ của db\29 để lại 9 SYNONYM ở $(NguonDb) trỏ sang database của CatalogService/OrderService để các trang
   phía khách của WebMvc đọc/ghi thẳng. Nay mọi trang của WebMvc (khách, admin, VietQR) dùng API của 2 service nên
   các synonym này không còn ai dùng: xóa đi để WebMvc thật sự không chạm được database của service khác.

   Chỉ xóa SYNONYM (không xóa bảng, không đụng dữ liệu). Đã xóa rồi thì chạy lại không làm gì.
   Chạy (trên database THỬ, không phải database thật):
     sqlcmd -S localhost -E -C -b -v NguonDb=YukiGamingStore_Thu -f 65001 -i db\30_bo_synonym_webmvc.sql
   ===================================================================== */
SET NOCOUNT ON;
SET XACT_ABORT ON;
USE [$(NguonDb)];
GO

DECLARE @names TABLE (name sysname PRIMARY KEY);
INSERT @names VALUES
    (N'san_phams'), (N'bien_the_san_pham'), (N'hinh_anh_san_pham'), (N'thong_so_san_pham'), (N'danh_mucs'),
    (N'thuong_hieu'), (N'san_pham_2nd'), (N'don_hangs'), (N'chi_tiet_don_hangs');
DECLARE @count int = (SELECT COUNT(*) FROM sys.synonyms s WHERE s.schema_id = SCHEMA_ID(N'dbo') AND s.name IN (SELECT name FROM @names));
DECLARE @sql nvarchar(max) = N'';
SELECT @sql += N'DROP SYNONYM dbo.' + QUOTENAME(s.name) + N';' + CHAR(10)
FROM sys.synonyms s
WHERE s.schema_id = SCHEMA_ID(N'dbo') AND s.name IN (SELECT name FROM @names);
BEGIN TRANSACTION;
EXEC sys.sp_executesql @sql;
COMMIT TRANSACTION;
DECLARE @left int = (SELECT COUNT(*) FROM sys.synonyms);
PRINT N'Đã xóa ' + CAST(@count AS nvarchar(10)) + N' synonym sản phẩm/đơn hàng ở $(NguonDb). Còn lại: '
    + CAST(@left AS nvarchar(10)) + N' synonym.';
GO
