-- Thêm lớp chặn cuối ở database cho các luật trước đây chỉ kiểm tra trong code C#.
-- Code kiểm tra kiểu "đọc xem đã có chưa rồi mới ghi": 2 yêu cầu chạy cùng lúc đều thấy "chưa có" và cùng ghi được,
-- sinh ra 2 tài khoản cùng email, 2 mã giảm giá trùng nhau... Chỉ mục duy nhất làm database chỉ nhận 1 trong 2.
--
-- Chạy được trên TỪNG database của kiến trúc 6 database (bảng nào không có ở database đó thì bỏ qua) và trên
-- 1 database chung của Azure. Chạy lại không thay đổi gì.
-- KHÔNG xóa/sửa dữ liệu: gặp dữ liệu trùng, quá dài, sai luật hoặc trỏ tới dòng không có thì SQL Server báo lỗi
-- (nêu tên bảng, tên luật) và hủy toàn bộ thay đổi.
--
-- Lưu ý: bảng có chỉ mục kèm điều kiện (WHERE) đòi QUOTED_IDENTIFIER ON khi ghi. EF Core luôn bật; sqlcmd mặc định TẮT,
-- nên script sqlcmd nào ghi vào tai_khoans, ma_giam_gias, thanh_toans phải có SET QUOTED_IDENTIFIER ON.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_WARNINGS ON;
SET QUOTED_IDENTIFIER ON;
GO

-- Cột nvarchar(max) không làm khóa chỉ mục được: rút về độ dài vừa đủ (giữ nguyên NULL/NOT NULL và collation).
DECLARE @rutGon TABLE (stt int IDENTITY(1,1) PRIMARY KEY, bang sysname, cot sysname, do_dai int);
INSERT INTO @rutGon (bang, cot, do_dai) VALUES
    (N'tai_khoans', N'email', 255), (N'ma_giam_gias', N'ma_code', 50), (N'thanh_toans', N'ma_giao_dich', 255),
    (N'san_phams', N'slug', 255), (N'danh_mucs', N'slug', 255), (N'thuong_hieu', N'slug', 255),
    (N'bien_the_san_pham', N'ten_bien_the', 100);

-- 2 chữ đầu của tên là loại: UX = chỉ mục duy nhất, IX = chỉ mục thường, CK = luật kiểm tra, FK = khóa ngoại.
DECLARE @them TABLE (stt int IDENTITY(1,1) PRIMARY KEY, bang sysname, ten sysname, noi_dung nvarchar(400));
INSERT INTO @them (bang, ten, noi_dung) VALUES
    -- UserService: 1 email = 1 tài khoản (không tính tài khoản đã xóa mềm)
    (N'tai_khoans', N'UX_tai_khoans_email', N'([email]) WHERE [deleted_at] IS NULL'),
    -- CartService
    (N'ma_giam_gias', N'UX_ma_giam_gias_ma_code', N'([ma_code]) WHERE [deleted_at] IS NULL'),
    (N'luot_dung_ma_giam_gias', N'IX_luot_dung_ma_giam_gias_ma', N'([ma_giam_gia_id])'),
    -- PaymentService: 1 mã giao dịch ngân hàng chỉ dùng cho 1 đơn
    (N'thanh_toans', N'UX_thanh_toans_ma_giao_dich', N'([ma_giao_dich]) WHERE [ma_giao_dich] IS NOT NULL'),
    -- CatalogService: đường dẫn trang sản phẩm / danh mục / thương hiệu
    (N'san_phams', N'UX_san_phams_slug', N'([slug])'),
    (N'danh_mucs', N'UX_danh_mucs_slug', N'([slug])'),
    (N'thuong_hieu', N'UX_thuong_hieu_slug', N'([slug])'),
    -- CatalogService: 1 sản phẩm không có 2 màu trùng tên (giỏ hàng, đơn hàng và kho tìm màu theo tên)
    (N'bien_the_san_pham', N'UX_bien_the_san_pham_ten', N'([san_pham_id], [ten_bien_the])'),
    -- WebMvc: mỗi khách 1 đánh giá và 1 lượt yêu thích cho 1 sản phẩm; mỗi đơn 1 yêu cầu hoàn trả
    (N'danh_gia_san_pham', N'UX_danh_gia_khach_san_pham', N'([tai_khoan_id], [san_pham_id])'),
    (N'wishlists', N'UX_wishlists_khach_san_pham', N'([tai_khoan_id], [san_pham_id])'),
    (N'yeu_cau_hoan_tra', N'UX_yeu_cau_hoan_tra_don', N'([don_hang_id])'),
    -- WebMvc: tra theo khách, không phải quét cả bảng
    (N'thong_baos', N'IX_thong_baos_khach', N'([tai_khoan_id], [created_at] DESC)'),
    (N'lich_su_diem', N'IX_lich_su_diem_khach', N'([tai_khoan_id])'),

    (N'san_phams', N'CK_san_phams_ton', N'[so_luong_ton] >= 0'),
    (N'san_phams', N'CK_san_phams_gia', N'[gia_ban] >= 0'),
    (N'bien_the_san_pham', N'CK_bien_the_ton', N'[so_luong_ton] >= 0'),
    (N'san_pham_2nd', N'CK_san_pham_2nd_ton', N'[so_luong_ton] >= 0'),
    (N'san_pham_2nd', N'CK_san_pham_2nd_gia', N'[gia_ban] >= 0'),
    (N'gio_hang_items', N'CK_gio_hang_items_so_luong', N'[so_luong] > 0'),
    (N'chi_tiet_phieu_nhaps', N'CK_chi_tiet_phieu_so_luong', N'[so_luong] > 0'),
    (N'ma_giam_gias', N'CK_ma_giam_gias_luot', N'[so_lan_da_dung] >= 0'),
    (N'don_hangs', N'CK_don_hangs_tong_tien', N'[tong_tien] >= 0'),
    (N'chi_tiet_don_hangs', N'CK_chi_tiet_don_so_luong', N'[so_luong] > 0'),
    (N'danh_gia_san_pham', N'CK_danh_gia_so_sao', N'[so_sao] BETWEEN 1 AND 5'),
    (N'ma_giam_gias', N'CK_ma_giam_gias_gia_tri', N'[gia_tri] > 0 AND ([loai] <> N''phan_tram'' OR [gia_tri] <= 100)'),
    -- Cột trạng thái/loại chỉ nhận đúng các giá trị mà code biết (gõ sai chính tả thì database từ chối).
    -- Code thêm giá trị mới thì phải sửa danh sách ở đây. Không khóa thong_baos.loai (chỉ là nhãn hiển thị, hay thêm loại mới)
    -- và lich_su_diem.loai (bảng chưa dùng).
    (N'ma_giam_gias', N'CK_ma_giam_gias_loai', N'[loai] IN (N''phan_tram'', N''so_tien'')'),
    (N'don_hangs', N'CK_don_hangs_trang_thai', N'[trang_thai_don_hang] IN (N''cho_xac_nhan'', N''dang_chuan_bi'', N''dang_giao'', N''da_giao'', N''da_huy'', N''da_hoan_tien'')'),
    (N'don_hangs', N'CK_don_hangs_trang_thai_tt', N'[trang_thai_thanh_toan] IN (N''chua_thanh_toan'', N''da_thanh_toan'', N''da_hoan_tien'', N''that_bai'')'),
    (N'don_hangs', N'CK_don_hangs_phuong_thuc', N'[phuong_thuc_thanh_toan] IN (N''cod'', N''qr'', N''momo'', N''vnpay'')'),
    (N'thanh_toans', N'CK_thanh_toans_cong', N'[cong_thanh_toan] IN (N''cod'', N''qr'', N''momo'', N''vnpay'')'),
    (N'thanh_toans', N'CK_thanh_toans_trang_thai', N'[trang_thai] IN (N''pending'', N''success'', N''failed'', N''refunded'')'),
    (N'tai_khoans', N'CK_tai_khoans_role', N'[role] IN (N''customer'', N''staff'', N''admin'')'),
    (N'tai_khoans', N'CK_tai_khoans_hang', N'[hang_thanh_vien] IN (N''bronze'', N''silver'', N''gold'', N''diamond'')'),
    (N'yeu_cau_hoan_tra', N'CK_yeu_cau_hoan_tra_trang_thai', N'[trang_thai] IN (N''cho_duyet'', N''da_duyet'', N''tu_choi'')'),
    (N'phieu_nhaps', N'CK_phieu_nhaps_trang_thai', N'[trang_thai] IN (N''hoan_tat'', N''da_huy'')'),
    (N'nha_phan_phois', N'CK_nha_phan_phois_trang_thai', N'[trang_thai] IN (N''active'', N''paused'', N''ended'')'),
    (N'thong_baos', N'CK_thong_baos_doi_tuong', N'[doi_tuong] IN (N''customer'', N''admin'')'),
    (N'dia_chis', N'CK_dia_chis_loai', N'[loai_dia_chi] IN (N''nha'', N''cong_ty'', N''khac'')'),

    -- Khóa ngoại giữa 2 bảng CÙNG một service.
    -- Xóa ảnh thì màu đang dùng ảnh đó tự bỏ liên kết, không trỏ vào ảnh đã mất
    (N'bien_the_san_pham', N'FK_bien_the_san_pham_hinh_anh', N'([hinh_anh_id]) REFERENCES dbo.hinh_anh_san_pham (id) ON DELETE SET NULL'),
    -- Xóa hẳn tài khoản thì xóa luôn mã đặt lại mật khẩu của tài khoản đó (như db/04; bản cũ của db/27 làm mất phần này)
    (N'password_reset_tokens', N'FK_password_reset_tokens_tai_khoans', N'([tai_khoan_id]) REFERENCES dbo.tai_khoans (id) ON DELETE CASCADE');

DECLARE @i int, @bang sysname, @ten sysname, @cot sysname, @doDai int, @noiDung nvarchar(400), @sql nvarchar(max);

BEGIN TRANSACTION;

SET @i = 0;
WHILE 1 = 1
BEGIN
    SELECT TOP 1 @i = stt, @bang = bang, @cot = cot, @doDai = do_dai FROM @rutGon WHERE stt > @i ORDER BY stt;
    IF @@ROWCOUNT = 0 BREAK;
    IF ISNULL(COLUMNPROPERTY(OBJECT_ID(N'dbo.' + @bang), @cot, 'PRECISION'), 0) <> -1 CONTINUE; -- -1 = nvarchar(max)

    -- Thống kê tự tạo trên cột chặn ALTER COLUMN; SQL Server sẽ tự tạo lại khi cần.
    SET @sql = N'';
    SELECT @sql += N'DROP STATISTICS dbo.' + QUOTENAME(@bang) + N'.' + QUOTENAME(s.name) + N';'
    FROM sys.stats s
    JOIN sys.stats_columns sc ON sc.object_id = s.object_id AND sc.stats_id = s.stats_id
    WHERE s.object_id = OBJECT_ID(N'dbo.' + @bang) AND COL_NAME(sc.object_id, sc.column_id) = @cot AND (s.auto_created = 1 OR s.user_created = 1);

    SELECT @sql += N'ALTER TABLE dbo.' + QUOTENAME(@bang) + N' ALTER COLUMN ' + QUOTENAME(@cot) + N' nvarchar(' + CAST(@doDai AS nvarchar(10))
        + N') COLLATE ' + collation_name + CASE WHEN is_nullable = 1 THEN N' NULL' ELSE N' NOT NULL' END
    FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.' + @bang) AND name = @cot;
    EXEC sys.sp_executesql @sql;
END

-- Bản cũ của db/27 tạo khóa này thiếu ON DELETE CASCADE: bỏ đi để tạo lại cho đúng bên dưới.
IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_password_reset_tokens_tai_khoans' AND delete_referential_action_desc <> N'CASCADE')
    ALTER TABLE dbo.password_reset_tokens DROP CONSTRAINT FK_password_reset_tokens_tai_khoans;

SET @i = 0;
WHILE 1 = 1
BEGIN
    SELECT TOP 1 @i = stt, @bang = bang, @ten = ten, @noiDung = noi_dung FROM @them WHERE stt > @i ORDER BY stt;
    IF @@ROWCOUNT = 0 BREAK;
    IF OBJECT_ID(N'dbo.' + @bang, N'U') IS NULL OR OBJECT_ID(N'dbo.' + @ten) IS NOT NULL
       OR INDEXPROPERTY(OBJECT_ID(N'dbo.' + @bang), @ten, 'IndexID') IS NOT NULL CONTINUE;

    SET @sql = CASE LEFT(@ten, 2)
        WHEN N'UX' THEN N'CREATE UNIQUE INDEX ' + @ten + N' ON dbo.' + @bang + N' ' + @noiDung
        WHEN N'IX' THEN N'CREATE INDEX ' + @ten + N' ON dbo.' + @bang + N' ' + @noiDung
        WHEN N'CK' THEN N'ALTER TABLE dbo.' + @bang + N' WITH CHECK ADD CONSTRAINT ' + @ten + N' CHECK (' + @noiDung + N')'
        WHEN N'FK' THEN N'ALTER TABLE dbo.' + @bang + N' WITH CHECK ADD CONSTRAINT ' + @ten + N' FOREIGN KEY ' + @noiDung END;
    EXEC sys.sp_executesql @sql;
    PRINT N'  + ' + @bang + N': ' + @ten;
END

-- Chỉ mục cũ dư: cột của nó là cột đầu của chỉ mục duy nhất vừa có ở trên, nên chỉ mục mới phục vụ được cùng câu tìm.
IF INDEXPROPERTY(OBJECT_ID(N'dbo.yeu_cau_hoan_tra'), N'IX_yeu_cau_hoan_tra_don_hang_id', 'IndexID') IS NOT NULL
    DROP INDEX IX_yeu_cau_hoan_tra_don_hang_id ON dbo.yeu_cau_hoan_tra;
IF INDEXPROPERTY(OBJECT_ID(N'dbo.danh_gia_san_pham'), N'IX_danh_gia_san_pham_tai_khoan_id', 'IndexID') IS NOT NULL
    DROP INDEX IX_danh_gia_san_pham_tai_khoan_id ON dbo.danh_gia_san_pham;
IF INDEXPROPERTY(OBJECT_ID(N'dbo.wishlists'), N'IX_wishlists_tai_khoan_id', 'IndexID') IS NOT NULL
    DROP INDEX IX_wishlists_tai_khoan_id ON dbo.wishlists;

COMMIT TRANSACTION;
GO
