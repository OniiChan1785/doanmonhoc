-- Bảng đã có trong db/YukiGamingStore.sql nhưng chưa có script cập nhật riêng.
-- Các cột khớp với Models/LichSuDiem.cs; chỉ tạo khi bảng còn thiếu.
IF OBJECT_ID(N'dbo.lich_su_diem', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[lich_su_diem] (
        [id] BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [tai_khoan_id] BIGINT NOT NULL,
        [don_hang_id] BIGINT NULL,
        [diem] INT NOT NULL,
        [loai] NVARCHAR(20) NOT NULL,
        [mo_ta] NVARCHAR(255) NULL,
        [created_at] DATETIME2 NOT NULL
    );
END;
