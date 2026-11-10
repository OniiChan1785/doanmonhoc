-- Phiếu nhập hàng từ nhà phân phối: lưu xong thì tồn kho sản phẩm tăng; hủy phiếu thì trừ lại.
IF OBJECT_ID('dbo.phieu_nhaps', 'U') IS NULL
CREATE TABLE [dbo].[phieu_nhaps] (
    [id]               BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
    [ma_phieu]         NVARCHAR(30)  NOT NULL CONSTRAINT UQ_phieu_nhaps_ma_phieu UNIQUE,
    [nha_phan_phoi_id] BIGINT        NOT NULL CONSTRAINT FK_phieu_nhaps_nha_phan_phois REFERENCES [dbo].[nha_phan_phois]([id]),
    [tai_khoan_id]     BIGINT        NULL     CONSTRAINT FK_phieu_nhaps_tai_khoans REFERENCES [dbo].[tai_khoans]([id]),
    [tong_so_luong]    INT           NOT NULL CONSTRAINT DF_phieu_nhaps_tong_so_luong DEFAULT 0,
    [tong_tien]        DECIMAL(18,2) NOT NULL CONSTRAINT DF_phieu_nhaps_tong_tien DEFAULT 0,
    [trang_thai]       NVARCHAR(20)  NOT NULL CONSTRAINT DF_phieu_nhaps_trang_thai DEFAULT 'hoan_tat', -- hoan_tat | da_huy
    [ghi_chu]          NVARCHAR(500) NULL,
    [created_at]       DATETIME2     NULL,
    [huy_luc]          DATETIME2     NULL
);

IF OBJECT_ID('dbo.chi_tiet_phieu_nhaps', 'U') IS NULL
CREATE TABLE [dbo].[chi_tiet_phieu_nhaps] (
    [id]            BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
    [phieu_nhap_id] BIGINT        NOT NULL CONSTRAINT FK_chi_tiet_phieu_nhaps_phieu_nhaps REFERENCES [dbo].[phieu_nhaps]([id]),
    [san_pham_id]   BIGINT        NOT NULL CONSTRAINT FK_chi_tiet_phieu_nhaps_san_phams REFERENCES [dbo].[san_phams]([id]),
    [ten_san_pham]  NVARCHAR(255) NOT NULL,
    [so_luong]      INT           NOT NULL,
    [don_gia]       DECIMAL(18,2) NOT NULL,
    [thanh_tien]    DECIMAL(18,2) NOT NULL
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_chi_tiet_phieu_nhaps_phieu_nhap_id')
    CREATE INDEX IX_chi_tiet_phieu_nhaps_phieu_nhap_id ON [dbo].[chi_tiet_phieu_nhaps]([phieu_nhap_id]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_phieu_nhaps_nha_phan_phoi_id')
    CREATE INDEX IX_phieu_nhaps_nha_phan_phoi_id ON [dbo].[phieu_nhaps]([nha_phan_phoi_id]);
