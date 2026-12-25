-- Thêm lớp chặn cuối ở database cho các luật trước đây chỉ kiểm tra trong code C#.
-- Code kiểm tra kiểu "đọc xem đã có chưa rồi mới ghi": 2 yêu cầu chạy cùng lúc đều thấy "chưa có" và cùng ghi được,
-- sinh ra 2 tài khoản cùng email, 2 mã giảm giá trùng nhau... Chỉ mục duy nhất làm database chỉ nhận 1 trong 2.
--
-- Chạy được trên TỪNG database của kiến trúc 6 database (bảng nào không có ở database đó thì bỏ qua) và trên
-- 1 database chung của Azure. Chạy lại không thay đổi gì.
-- KHÔNG xóa/sửa dữ liệu: gặp dữ liệu trùng, quá dài hoặc sai luật thì báo lỗi và hủy toàn bộ thay đổi.
-- Có xóa 3 chỉ mục cũ đã được chỉ mục duy nhất mới thay thế (xóa chỉ mục không làm mất dòng dữ liệu nào).
--
-- Lưu ý: bảng có chỉ mục kèm điều kiện (WHERE) đòi QUOTED_IDENTIFIER ON khi ghi. EF Core luôn bật; sqlcmd mặc định TẮT,
-- nên script sqlcmd nào ghi vào tai_khoans, ma_giam_gias, thanh_toans phải có SET QUOTED_IDENTIFIER ON.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DECLARE @chiMuc TABLE (
    stt int IDENTITY(1,1) PRIMARY KEY,
    bang sysname, ten sysname, duy_nhat bit,
    khoa nvarchar(200),              -- danh sách cột của chỉ mục
    dieu_kien nvarchar(200) NULL,    -- phần WHERE của chỉ mục
    cot_rut_gon sysname NULL,        -- cột nvarchar(max) phải rút ngắn thì mới tạo được chỉ mục
    do_dai int NULL
);
INSERT INTO @chiMuc (bang, ten, duy_nhat, khoa, dieu_kien, cot_rut_gon, do_dai) VALUES
    -- UserService: 1 email = 1 tài khoản (không tính tài khoản đã xóa mềm)
    (N'tai_khoans', N'UX_tai_khoans_email', 1, N'[email]', N'[deleted_at] IS NULL', N'email', 255),
    -- CartService
    (N'ma_giam_gias', N'UX_ma_giam_gias_ma_code', 1, N'[ma_code]', N'[deleted_at] IS NULL', N'ma_code', 50),
    (N'luot_dung_ma_giam_gias', N'IX_luot_dung_ma_giam_gias_ma', 0, N'[ma_giam_gia_id]', NULL, NULL, NULL),
    -- PaymentService: 1 mã giao dịch ngân hàng chỉ dùng cho 1 đơn
    (N'thanh_toans', N'UX_thanh_toans_ma_giao_dich', 1, N'[ma_giao_dich]', N'[ma_giao_dich] IS NOT NULL', N'ma_giao_dich', 255),
    -- CatalogService: đường dẫn trang sản phẩm / danh mục / thương hiệu
    (N'san_phams', N'UX_san_phams_slug', 1, N'[slug]', NULL, N'slug', 255),
    (N'danh_mucs', N'UX_danh_mucs_slug', 1, N'[slug]', NULL, N'slug', 255),
    (N'thuong_hieu', N'UX_thuong_hieu_slug', 1, N'[slug]', NULL, N'slug', 255),
    -- WebMvc: mỗi khách 1 đánh giá và 1 lượt yêu thích cho 1 sản phẩm; mỗi đơn 1 yêu cầu hoàn trả
    (N'danh_gia_san_pham', N'UX_danh_gia_khach_san_pham', 1, N'[tai_khoan_id], [san_pham_id]', NULL, NULL, NULL),
    (N'wishlists', N'UX_wishlists_khach_san_pham', 1, N'[tai_khoan_id], [san_pham_id]', NULL, NULL, NULL),
    (N'yeu_cau_hoan_tra', N'UX_yeu_cau_hoan_tra_don', 1, N'[don_hang_id]', NULL, NULL, NULL),
    -- WebMvc: tra theo khách, không phải quét cả bảng
    (N'thong_baos', N'IX_thong_baos_khach', 0, N'[tai_khoan_id], [created_at] DESC', NULL, NULL, NULL),
    (N'lich_su_diem', N'IX_lich_su_diem_khach', 0, N'[tai_khoan_id]', NULL, NULL, NULL);

-- Chỉ mục cũ dư: cột của nó là cột đầu của chỉ mục duy nhất mới cùng bảng, nên chỉ mục mới phục vụ được cùng câu tìm.
DECLARE @thayThe TABLE (stt int IDENTITY(1,1) PRIMARY KEY, bang sysname, ten_cu sysname, ten_moi sysname);
INSERT INTO @thayThe (bang, ten_cu, ten_moi) VALUES
    (N'yeu_cau_hoan_tra', N'IX_yeu_cau_hoan_tra_don_hang_id', N'UX_yeu_cau_hoan_tra_don'),
    (N'danh_gia_san_pham', N'IX_danh_gia_san_pham_tai_khoan_id', N'UX_danh_gia_khach_san_pham'),
    (N'wishlists', N'IX_wishlists_tai_khoan_id', N'UX_wishlists_khach_san_pham');

DECLARE @kiemTra TABLE (stt int IDENTITY(1,1) PRIMARY KEY, bang sysname, ten sysname, luat nvarchar(200));
INSERT INTO @kiemTra (bang, ten, luat) VALUES
    (N'san_phams', N'CK_san_phams_ton', N'[so_luong_ton] >= 0'),
    (N'san_phams', N'CK_san_phams_gia', N'[gia_ban] >= 0'),
    (N'bien_the_san_pham', N'CK_bien_the_ton', N'[so_luong_ton] >= 0'),
    (N'san_pham_2nd', N'CK_san_pham_2nd_ton', N'[so_luong_ton] >= 0'),
    (N'ma_giam_gias', N'CK_ma_giam_gias_luot', N'[so_lan_da_dung] >= 0'),
    (N'don_hangs', N'CK_don_hangs_tong_tien', N'[tong_tien] >= 0'),
    (N'chi_tiet_don_hangs', N'CK_chi_tiet_don_so_luong', N'[so_luong] > 0'),
    (N'danh_gia_san_pham', N'CK_danh_gia_so_sao', N'[so_sao] BETWEEN 1 AND 5');

DECLARE @i int, @bang sysname, @ten sysname, @duyNhat bit, @khoa nvarchar(200), @dieuKien nvarchar(200),
        @cot sysname, @doDai int, @luat nvarchar(200), @doiTuong int, @sql nvarchar(max), @loi nvarchar(400), @dem int,
        @null nvarchar(10), @collation sysname, @toiDa int, @tenCu sysname;

BEGIN TRANSACTION;

SET @i = 0;
WHILE 1 = 1
BEGIN
    SELECT TOP 1 @i = stt, @bang = bang, @ten = ten, @duyNhat = duy_nhat, @khoa = khoa, @dieuKien = dieu_kien,
                 @cot = cot_rut_gon, @doDai = do_dai
    FROM @chiMuc WHERE stt > @i ORDER BY stt;
    IF @@ROWCOUNT = 0 BREAK;

    SET @doiTuong = OBJECT_ID(N'dbo.' + QUOTENAME(@bang), N'U');
    IF @doiTuong IS NULL OR EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = @doiTuong AND name = @ten) CONTINUE;

    -- 1. Dữ liệu trùng thì dừng, không tự xóa dòng nào.
    IF @duyNhat = 1
    BEGIN
        SET @sql = N'SELECT @dem = COUNT(*) FROM (SELECT 1 AS x FROM dbo.' + QUOTENAME(@bang)
            + ISNULL(N' WHERE ' + @dieuKien, N'') + N' GROUP BY ' + @khoa + N' HAVING COUNT(*) > 1) t';
        EXEC sys.sp_executesql @sql, N'@dem int OUTPUT', @dem OUTPUT;
        IF @dem > 0
        BEGIN
            SET @loi = N'31_rang_buoc_du_lieu: bảng ' + @bang + N' có ' + CAST(@dem AS nvarchar(20))
                + N' nhóm dữ liệu trùng theo (' + @khoa + N'). Hãy xử lý dữ liệu trùng rồi chạy lại. Chưa thay đổi gì.';
            THROW 50031, @loi, 1;
        END
    END

    -- 2. nvarchar(max) không làm khóa chỉ mục được: rút về độ dài vừa đủ, giữ nguyên NULL/NOT NULL và collation.
    IF @cot IS NOT NULL AND EXISTS (SELECT 1 FROM sys.columns WHERE object_id = @doiTuong AND name = @cot AND max_length = -1)
    BEGIN
        SET @sql = N'SELECT @dem = COUNT(*) FROM dbo.' + QUOTENAME(@bang) + N' WHERE DATALENGTH(' + QUOTENAME(@cot) + N') > @toiDa';
        SET @dem = 0;
        SET @toiDa = @doDai * 2;
        EXEC sys.sp_executesql @sql, N'@toiDa int, @dem int OUTPUT', @toiDa, @dem OUTPUT;
        IF @dem > 0
        BEGIN
            SET @loi = N'31_rang_buoc_du_lieu: cột ' + @bang + N'.' + @cot + N' có giá trị dài hơn '
                + CAST(@doDai AS nvarchar(10)) + N' ký tự. Chưa thay đổi gì.';
            THROW 50032, @loi, 1;
        END

        -- Thống kê tự tạo trên cột chặn ALTER COLUMN; SQL Server sẽ tự tạo lại khi cần.
        SET @sql = N'';
        SELECT @sql += N'DROP STATISTICS dbo.' + QUOTENAME(@bang) + N'.' + QUOTENAME(s.name) + N';'
        FROM sys.stats s
        JOIN sys.stats_columns sc ON sc.object_id = s.object_id AND sc.stats_id = s.stats_id
        JOIN sys.columns c ON c.object_id = sc.object_id AND c.column_id = sc.column_id
        WHERE s.object_id = @doiTuong AND c.name = @cot AND (s.auto_created = 1 OR s.user_created = 1);
        IF @sql <> N'' EXEC sys.sp_executesql @sql;

        SELECT @null = CASE WHEN is_nullable = 1 THEN N'NULL' ELSE N'NOT NULL' END, @collation = collation_name
        FROM sys.columns WHERE object_id = @doiTuong AND name = @cot;
        SET @sql = N'ALTER TABLE dbo.' + QUOTENAME(@bang) + N' ALTER COLUMN ' + QUOTENAME(@cot)
            + N' nvarchar(' + CAST(@doDai AS nvarchar(10)) + N') COLLATE ' + @collation + N' ' + @null;
        EXEC sys.sp_executesql @sql;
    END

    -- 3. Tạo chỉ mục.
    SET @sql = N'CREATE ' + CASE WHEN @duyNhat = 1 THEN N'UNIQUE ' ELSE N'' END + N'NONCLUSTERED INDEX ' + QUOTENAME(@ten)
        + N' ON dbo.' + QUOTENAME(@bang) + N' (' + @khoa + N')' + ISNULL(N' WHERE ' + @dieuKien, N'');
    EXEC sys.sp_executesql @sql;
    PRINT N'  + ' + @bang + N': ' + @ten;
END

-- Xóa chỉ mục cũ dư, chỉ khi chỉ mục duy nhất thay thế đã có và đang bật.
SET @i = 0;
WHILE 1 = 1
BEGIN
    SELECT TOP 1 @i = stt, @bang = bang, @tenCu = ten_cu, @ten = ten_moi FROM @thayThe WHERE stt > @i ORDER BY stt;
    IF @@ROWCOUNT = 0 BREAK;

    SET @doiTuong = OBJECT_ID(N'dbo.' + QUOTENAME(@bang), N'U');
    IF @doiTuong IS NULL
       OR NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = @doiTuong AND name = @ten AND is_unique = 1 AND is_disabled = 0)
       OR NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = @doiTuong AND name = @tenCu) CONTINUE;

    SET @sql = N'DROP INDEX ' + QUOTENAME(@tenCu) + N' ON dbo.' + QUOTENAME(@bang);
    EXEC sys.sp_executesql @sql;
    PRINT N'  - ' + @bang + N': ' + @tenCu + N' (đã có ' + @ten + N')';
END

SET @i = 0;
WHILE 1 = 1
BEGIN
    SELECT TOP 1 @i = stt, @bang = bang, @ten = ten, @luat = luat FROM @kiemTra WHERE stt > @i ORDER BY stt;
    IF @@ROWCOUNT = 0 BREAK;

    SET @doiTuong = OBJECT_ID(N'dbo.' + QUOTENAME(@bang), N'U');
    IF @doiTuong IS NULL OR EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = @doiTuong AND name = @ten) CONTINUE;

    SET @sql = N'SELECT @dem = COUNT(*) FROM dbo.' + QUOTENAME(@bang) + N' WHERE NOT (' + @luat + N')';
    EXEC sys.sp_executesql @sql, N'@dem int OUTPUT', @dem OUTPUT;
    IF @dem > 0
    BEGIN
        SET @loi = N'31_rang_buoc_du_lieu: bảng ' + @bang + N' có ' + CAST(@dem AS nvarchar(20))
            + N' dòng sai luật ' + @luat + N'. Chưa thay đổi gì.';
        THROW 50033, @loi, 1;
    END
    SET @sql = N'ALTER TABLE dbo.' + QUOTENAME(@bang) + N' WITH CHECK ADD CONSTRAINT ' + QUOTENAME(@ten) + N' CHECK (' + @luat + N')';
    EXEC sys.sp_executesql @sql;
    PRINT N'  + ' + @bang + N': ' + @ten;
END

COMMIT TRANSACTION;
GO
