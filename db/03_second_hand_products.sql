IF OBJECT_ID(N'[dbo].[san_pham_2nd]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[san_pham_2nd] (
        [id] BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [ten] NVARCHAR(255) NOT NULL,
        [slug] NVARCHAR(255) NOT NULL UNIQUE,
        [danh_muc_slug] NVARCHAR(80) NOT NULL,
        [danh_muc_ten] NVARCHAR(120) NOT NULL,
        [thuong_hieu] NVARCHAR(120) NULL,
        [mo_ta_ngan] NVARCHAR(500) NULL,
        [mo_ta_day_du] NVARCHAR(MAX) NULL,
        [gia_ban] DECIMAL(18,2) NOT NULL,
        [gia_goc] DECIMAL(18,2) NULL,
        [so_luong_ton] INT NOT NULL DEFAULT 1,
        [tinh_trang] NVARCHAR(120) NULL,
        [tag] NVARCHAR(80) NULL,
        [anh_chinh] NVARCHAR(500) NOT NULL,
        [anh_phu] NVARCHAR(MAX) NULL,
        [diem_danh_gia] DECIMAL(18,2) NOT NULL DEFAULT 5,
        [so_luong_danh_gia] INT NOT NULL DEFAULT 0,
        [luot_xem] INT NOT NULL DEFAULT 0,
        [is_active] BIT NOT NULL DEFAULT 1,
        [ngay_tao] DATETIME2 NULL,
        [ngay_cap_nhat] DATETIME2 NULL
    );
END;
