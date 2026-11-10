-- Yêu cầu hoàn tiền / hoàn hàng: khách gửi yêu cầu trên đơn đã giao, admin duyệt hoặc từ chối.
IF OBJECT_ID('dbo.yeu_cau_hoan_tra', 'U') IS NULL
CREATE TABLE [dbo].[yeu_cau_hoan_tra] (
    [id]             BIGINT IDENTITY(1,1) PRIMARY KEY,
    [don_hang_id]    BIGINT NOT NULL,
    [tai_khoan_id]   BIGINT NOT NULL,
    [ly_do]          NVARCHAR(500) NOT NULL,
    [so_tien_hoan]   DECIMAL(18,2) NOT NULL DEFAULT 0,
    [trang_thai]     NVARCHAR(20) NOT NULL DEFAULT 'cho_duyet', -- cho_duyet | da_duyet | tu_choi
    [ghi_chu_admin]  NVARCHAR(500) NULL,
    [created_at]     DATETIME NOT NULL DEFAULT GETDATE(),
    [xu_ly_luc]      DATETIME NULL,
    CONSTRAINT FK_yeu_cau_hoan_tra_don_hang FOREIGN KEY (don_hang_id) REFERENCES dbo.don_hangs(id),
    CONSTRAINT FK_yeu_cau_hoan_tra_tai_khoan FOREIGN KEY (tai_khoan_id) REFERENCES dbo.tai_khoans(id)
);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_yeu_cau_hoan_tra_don_hang_id' AND object_id = OBJECT_ID('dbo.yeu_cau_hoan_tra'))
    CREATE INDEX IX_yeu_cau_hoan_tra_don_hang_id ON dbo.yeu_cau_hoan_tra(don_hang_id);
