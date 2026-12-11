/* =====================================================================
   26_tach_database_payment.sql — Database per Service cho PaymentService (nhánh thử)

   Tách dữ liệu thanh toán ra database riêng của PaymentService:
     - Tạo database $(PaymentDb), chép bảng thanh_toans từ $(NguonDb)
       (giữ khóa chính và chỉ mục duy nhất theo don_hang_id: mỗi đơn 1 bản ghi thanh toán).
     - Ở $(NguonDb): xóa bảng thanh_toans (kèm khóa ngoại thanh_toans -> don_hangs).
       Từ đó OrderService/WebMvc không còn đọc/ghi thẳng bảng thanh toán mà gọi API api/payments/...
     - don_hangs.trang_thai_thanh_toan vẫn ở lại database đơn hàng: đó là "đơn đã trả tiền chưa"
       theo góc nhìn của đơn, do phía đơn hàng quyết định (chặn ghi nhận tiền cho đơn đã hủy).

   Chạy (trên database THỬ, không phải database thật):
     sqlcmd -S localhost -E -C -b -v NguonDb=YukiGamingStore_Thu PaymentDb=YukiGamingStore_Payment -f 65001 -i db\26_tach_database_payment.sql
   ===================================================================== */
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_ID(N'$(PaymentDb)') IS NULL
    EXEC(N'CREATE DATABASE [$(PaymentDb)]');
GO

USE [$(PaymentDb)];
GO

IF OBJECT_ID(N'dbo.thanh_toans') IS NULL
BEGIN
    -- SELECT INTO giữ nguyên kiểu cột và thuộc tính IDENTITY của cột id.
    SELECT * INTO dbo.thanh_toans FROM [$(NguonDb)].dbo.thanh_toans;
    ALTER TABLE dbo.thanh_toans ADD CONSTRAINT PK_thanh_toans PRIMARY KEY CLUSTERED (id);
    CREATE UNIQUE INDEX IX_thanh_toans_don_hang_id ON dbo.thanh_toans(don_hang_id);
END
GO

USE [$(NguonDb)];
GO

IF OBJECT_ID(N'dbo.thanh_toans') IS NOT NULL
    DROP TABLE dbo.thanh_toans;   -- khóa ngoại thanh_toans -> don_hangs nằm trên bảng này nên bị xóa theo
GO

PRINT N'Đã tách thanh toán sang database $(PaymentDb).';
