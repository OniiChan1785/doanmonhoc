-- Chống dò mật khẩu theo từng tài khoản: đếm số lần nhập sai liên tiếp, sai 5 lần thì tạm khóa đăng nhập 15 phút.
-- (Giới hạn theo IP đã có sẵn ở WebMvc, nhưng kẻ tấn công đổi IP liên tục thì chỉ chặn theo tài khoản mới hiệu quả.)
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'so_lan_dang_nhap_sai' AND object_id = OBJECT_ID('dbo.tai_khoans'))
    ALTER TABLE [dbo].[tai_khoans] ADD [so_lan_dang_nhap_sai] INT NOT NULL CONSTRAINT DF_tai_khoans_so_lan_dang_nhap_sai DEFAULT 0;
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'khoa_dang_nhap_den' AND object_id = OBJECT_ID('dbo.tai_khoans'))
    ALTER TABLE [dbo].[tai_khoans] ADD [khoa_dang_nhap_den] DATETIME2 NULL;
GO
