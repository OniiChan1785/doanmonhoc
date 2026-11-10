-- Popup chào mừng (sau đăng nhập) và popup đặt hàng thành công (mua sắm).
-- Nội dung mặc định khớp với bản cứng đang hiển thị trước đây.
IF OBJECT_ID('dbo.popup_contents', 'U') IS NULL
CREATE TABLE [dbo].[popup_contents] (
    [ma]         NVARCHAR(30)  NOT NULL PRIMARY KEY,
    [nhan]       NVARCHAR(40)  NULL,
    [tieu_de]    NVARCHAR(120) NOT NULL,
    [noi_dung]   NVARCHAR(300) NULL,
    [nut_chu]    NVARCHAR(60)  NULL,
    [hinh_anh]   NVARCHAR(300) NOT NULL DEFAULT '',
    [is_active]  BIT           NOT NULL DEFAULT 1,
    [updated_at] DATETIME      NULL
);

IF NOT EXISTS (SELECT 1 FROM dbo.popup_contents WHERE ma = 'dang_nhap')
INSERT INTO dbo.popup_contents (ma, nhan, tieu_de, noi_dung, nut_chu, hinh_anh, is_active, updated_at)
VALUES ('dang_nhap', N'YUKI — Pro Pick', N'Chào Mừng Chiến Binh!',
        N'**Tarik** đã chọn được chuột,' + NCHAR(10) + N'còn bạn thì sao?',
        N'VÀO CHIẾN TRƯỜNG', 'assets/images/library/Tarik.png', 1, GETDATE());

IF NOT EXISTS (SELECT 1 FROM dbo.popup_contents WHERE ma = 'dat_hang')
INSERT INTO dbo.popup_contents (ma, nhan, tieu_de, noi_dung, nut_chu, hinh_anh, is_active, updated_at)
VALUES ('dat_hang', N'⚡ Order Confirmed · YUKI', N'Chuột đã trên tay,',
        N'**Aim ngang TenZ thôi nào!!**',
        NULL, 'assets/images/library/Tenz.png', 1, GETDATE());
