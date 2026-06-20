IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [banners] (
        [id] bigint NOT NULL IDENTITY,
        [tieu_de] nvarchar(max) NOT NULL,
        [mo_ta] nvarchar(max) NULL,
        [hinh_anh] nvarchar(max) NOT NULL,
        [link] nvarchar(max) NULL,
        [thu_tu] int NOT NULL,
        [is_active] bit NOT NULL,
        [created_at] datetime2 NULL,
        [updated_at] datetime2 NULL,
        CONSTRAINT [PK_banners] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [danh_mucs] (
        [id] bigint NOT NULL IDENTITY,
        [ten] nvarchar(max) NOT NULL,
        [slug] nvarchar(max) NOT NULL,
        [icon] nvarchar(max) NULL,
        [mo_ta] nvarchar(max) NULL,
        [hinh_anh] nvarchar(max) NULL,
        [thu_tu] int NOT NULL,
        [is_active] bit NOT NULL,
        [ngay_tao] datetime2 NULL,
        CONSTRAINT [PK_danh_mucs] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [gio_hangs] (
        [id] bigint NOT NULL IDENTITY,
        [tai_khoan_id] bigint NULL,
        [session_id] nvarchar(max) NULL,
        [created_at] datetime2 NULL,
        [updated_at] datetime2 NULL,
        CONSTRAINT [PK_gio_hangs] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [lien_hes] (
        [id] bigint NOT NULL IDENTITY,
        [ho_ten] nvarchar(max) NOT NULL,
        [email] nvarchar(max) NOT NULL,
        [so_dien_thoai] nvarchar(max) NULL,
        [chu_de] nvarchar(max) NOT NULL,
        [noi_dung] nvarchar(max) NOT NULL,
        [da_xu_ly] bit NOT NULL,
        [created_at] datetime2 NULL,
        [updated_at] datetime2 NULL,
        CONSTRAINT [PK_lien_hes] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [ma_giam_gias] (
        [id] bigint NOT NULL IDENTITY,
        [ma_code] nvarchar(max) NOT NULL,
        [loai] nvarchar(max) NOT NULL,
        [gia_tri] decimal(10,2) NOT NULL,
        [gia_tri_don_toi_thieu] decimal(18,2) NOT NULL,
        [so_lan_su_dung_toi_da] int NULL,
        [so_lan_da_dung] int NOT NULL,
        [ngay_bat_dau] datetime2 NULL,
        [ngay_het_han] datetime2 NULL,
        [trang_thai] bit NOT NULL,
        [deleted_at] datetime2 NULL,
        [created_at] datetime2 NULL,
        [updated_at] datetime2 NULL,
        CONSTRAINT [PK_ma_giam_gias] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [nha_phan_phois] (
        [id] bigint NOT NULL IDENTITY,
        [ten] nvarchar(max) NOT NULL,
        [mo_ta] nvarchar(max) NULL,
        [email] nvarchar(max) NULL,
        [sdt] nvarchar(max) NULL,
        [quoc_gia] nvarchar(max) NULL,
        [icon] nvarchar(max) NOT NULL,
        [so_sku] int NOT NULL,
        [hop_dong_den] datetime2 NULL,
        [trang_thai] nvarchar(max) NOT NULL,
        [ghi_chu] nvarchar(max) NULL,
        [created_at] datetime2 NULL,
        [updated_at] datetime2 NULL,
        [deleted_at] datetime2 NULL,
        CONSTRAINT [PK_nha_phan_phois] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [setups] (
        [id] bigint NOT NULL IDENTITY,
        [ten_setup] nvarchar(max) NOT NULL,
        [ten_game_thu] nvarchar(max) NULL,
        [anh_chinh] nvarchar(max) NOT NULL,
        [mo_ta] nvarchar(max) NULL,
        [san_phams_trong_setup] nvarchar(max) NULL,
        [noi_bat] bit NOT NULL,
        [thu_tu] int NOT NULL,
        [deleted_at] datetime2 NULL,
        [created_at] datetime2 NULL,
        [updated_at] datetime2 NULL,
        CONSTRAINT [PK_setups] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [tai_khoans] (
        [id] bigint NOT NULL IDENTITY,
        [ho_ten] nvarchar(max) NOT NULL,
        [email] nvarchar(max) NOT NULL,
        [mat_khau] nvarchar(max) NOT NULL,
        [so_dien_thoai] nvarchar(max) NULL,
        [ngay_sinh] datetime2 NULL,
        [gioi_tinh] nvarchar(max) NULL,
        [avatar] nvarchar(max) NULL,
        [hang_thanh_vien] nvarchar(max) NOT NULL,
        [diem_tich_luy] int NOT NULL,
        [role] nvarchar(max) NOT NULL,
        [is_active] bit NOT NULL,
        [email_verified_at] datetime2 NULL,
        [lan_dang_nhap_cuoi] datetime2 NULL,
        [remember_token] nvarchar(max) NULL,
        [ngay_tao] datetime2 NULL,
        [deleted_at] datetime2 NULL,
        CONSTRAINT [PK_tai_khoans] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [thong_baos] (
        [id] bigint NOT NULL IDENTITY,
        [tai_khoan_id] bigint NULL,
        [doi_tuong] nvarchar(max) NOT NULL,
        [loai] nvarchar(max) NOT NULL,
        [tieu_de] nvarchar(max) NOT NULL,
        [noi_dung] nvarchar(max) NOT NULL,
        [link] nvarchar(max) NULL,
        [da_doc] bit NOT NULL,
        [created_at] datetime2 NOT NULL,
        CONSTRAINT [PK_thong_baos] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [thuong_hieu] (
        [id] bigint NOT NULL IDENTITY,
        [ten] nvarchar(max) NOT NULL,
        [slug] nvarchar(max) NOT NULL,
        [logo] nvarchar(max) NULL,
        [is_active] bit NOT NULL,
        CONSTRAINT [PK_thuong_hieu] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [dia_chis] (
        [id] int NOT NULL IDENTITY,
        [tai_khoan_id] bigint NOT NULL,
        [ten_nguoi_nhan] nvarchar(max) NOT NULL,
        [so_dien_thoai] nvarchar(max) NOT NULL,
        [tinh_thanh] nvarchar(max) NOT NULL,
        [quan_huyen] nvarchar(max) NOT NULL,
        [phuong_xa] nvarchar(max) NULL,
        [dia_chi_cu_the] nvarchar(max) NOT NULL,
        [loai_dia_chi] nvarchar(max) NOT NULL,
        [is_mac_dinh] bit NOT NULL,
        [ngay_tao] datetime2 NULL,
        [ngay_cap_nhat] datetime2 NULL,
        [deleted_at] datetime2 NULL,
        CONSTRAINT [PK_dia_chis] PRIMARY KEY ([id]),
        CONSTRAINT [FK_dia_chis_tai_khoans_tai_khoan_id] FOREIGN KEY ([tai_khoan_id]) REFERENCES [tai_khoans] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [don_hangs] (
        [id] bigint NOT NULL IDENTITY,
        [ma_don_hang] nvarchar(max) NOT NULL,
        [tai_khoan_id] bigint NULL,
        [ma_giam_gia_id] bigint NULL,
        [ten_nguoi_nhan] nvarchar(max) NOT NULL,
        [sdt_nguoi_nhan] nvarchar(max) NOT NULL,
        [email_nguoi_nhan] nvarchar(max) NULL,
        [dia_chi_giao_hang] nvarchar(max) NOT NULL,
        [tinh_thanh] nvarchar(max) NULL,
        [quan_huyen] nvarchar(max) NULL,
        [phuong_xa] nvarchar(max) NULL,
        [tam_tinh] decimal(18,2) NOT NULL,
        [phi_ship] decimal(18,2) NOT NULL,
        [giam_gia] decimal(18,2) NOT NULL,
        [tong_tien] decimal(18,2) NOT NULL,
        [phuong_thuc_thanh_toan] nvarchar(max) NOT NULL,
        [trang_thai_thanh_toan] nvarchar(max) NOT NULL,
        [trang_thai_don_hang] nvarchar(max) NOT NULL,
        [ghi_chu] nvarchar(max) NULL,
        [deleted_at] datetime2 NULL,
        [created_at] datetime2 NULL,
        [updated_at] datetime2 NULL,
        CONSTRAINT [PK_don_hangs] PRIMARY KEY ([id]),
        CONSTRAINT [FK_don_hangs_ma_giam_gias_ma_giam_gia_id] FOREIGN KEY ([ma_giam_gia_id]) REFERENCES [ma_giam_gias] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_don_hangs_tai_khoans_tai_khoan_id] FOREIGN KEY ([tai_khoan_id]) REFERENCES [tai_khoans] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [san_phams] (
        [id] bigint NOT NULL IDENTITY,
        [danh_muc_id] bigint NOT NULL,
        [thuong_hieu_id] bigint NULL,
        [ten] nvarchar(max) NOT NULL,
        [slug] nvarchar(max) NOT NULL,
        [mo_ta_ngan] nvarchar(max) NULL,
        [mo_ta_day_du] nvarchar(max) NULL,
        [gia_ban] decimal(18,2) NOT NULL,
        [gia_goc] decimal(18,2) NULL,
        [so_luong_ton] int NOT NULL,
        [luot_xem] int NOT NULL,
        [luot_ban] int NOT NULL,
        [diem_danh_gia] decimal(3,2) NOT NULL,
        [so_luong_danh_gia] int NOT NULL,
        [is_hot] bit NOT NULL,
        [is_sale] bit NOT NULL,
        [is_active] bit NOT NULL,
        [ngay_tao] datetime2 NULL,
        [ngay_cap_nhat] datetime2 NULL,
        [deleted_at] datetime2 NULL,
        CONSTRAINT [PK_san_phams] PRIMARY KEY ([id]),
        CONSTRAINT [FK_san_phams_danh_mucs_danh_muc_id] FOREIGN KEY ([danh_muc_id]) REFERENCES [danh_mucs] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_san_phams_thuong_hieu_thuong_hieu_id] FOREIGN KEY ([thuong_hieu_id]) REFERENCES [thuong_hieu] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [chi_tiet_don_hangs] (
        [id] bigint NOT NULL IDENTITY,
        [don_hang_id] bigint NOT NULL,
        [san_pham_id] bigint NOT NULL,
        [ten_san_pham] nvarchar(max) NOT NULL,
        [anh_san_pham] nvarchar(max) NULL,
        [mau_sac] nvarchar(max) NULL,
        [so_luong] int NOT NULL,
        [don_gia] decimal(18,2) NOT NULL,
        [thanh_tien] decimal(18,2) NOT NULL,
        [created_at] datetime2 NULL,
        [updated_at] datetime2 NULL,
        CONSTRAINT [PK_chi_tiet_don_hangs] PRIMARY KEY ([id]),
        CONSTRAINT [FK_chi_tiet_don_hangs_don_hangs_don_hang_id] FOREIGN KEY ([don_hang_id]) REFERENCES [don_hangs] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [thanh_toans] (
        [id] bigint NOT NULL IDENTITY,
        [don_hang_id] bigint NOT NULL,
        [ma_giao_dich] nvarchar(max) NULL,
        [cong_thanh_toan] nvarchar(max) NOT NULL,
        [so_tien] decimal(18,2) NOT NULL,
        [trang_thai] nvarchar(max) NOT NULL,
        [du_lieu_callback] nvarchar(max) NULL,
        [thoi_gian_thanh_toan] datetime2 NULL,
        [created_at] datetime2 NULL,
        [updated_at] datetime2 NULL,
        CONSTRAINT [PK_thanh_toans] PRIMARY KEY ([id]),
        CONSTRAINT [FK_thanh_toans_don_hangs_don_hang_id] FOREIGN KEY ([don_hang_id]) REFERENCES [don_hangs] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [bien_the_san_pham] (
        [id] bigint NOT NULL IDENTITY,
        [san_pham_id] bigint NOT NULL,
        [ten_bien_the] nvarchar(max) NOT NULL,
        [ma_hex] nvarchar(max) NULL,
        [hinh_anh_id] bigint NULL,
        [gia_chenh_lech] decimal(18,2) NOT NULL,
        [so_luong_ton] int NOT NULL,
        [is_active] bit NOT NULL,
        CONSTRAINT [PK_bien_the_san_pham] PRIMARY KEY ([id]),
        CONSTRAINT [FK_bien_the_san_pham_san_phams_san_pham_id] FOREIGN KEY ([san_pham_id]) REFERENCES [san_phams] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [danh_gia_san_pham] (
        [id] bigint NOT NULL IDENTITY,
        [san_pham_id] bigint NOT NULL,
        [tai_khoan_id] bigint NOT NULL,
        [don_hang_id] bigint NULL,
        [so_sao] tinyint NOT NULL,
        [noi_dung] nvarchar(max) NULL,
        [hinh_anh] nvarchar(max) NULL,
        [is_verified_purchase] bit NOT NULL,
        [is_active] bit NOT NULL,
        [ngay_tao] datetime2 NOT NULL,
        CONSTRAINT [PK_danh_gia_san_pham] PRIMARY KEY ([id]),
        CONSTRAINT [FK_danh_gia_san_pham_san_phams_san_pham_id] FOREIGN KEY ([san_pham_id]) REFERENCES [san_phams] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_danh_gia_san_pham_tai_khoans_tai_khoan_id] FOREIGN KEY ([tai_khoan_id]) REFERENCES [tai_khoans] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [gio_hang_items] (
        [id] bigint NOT NULL IDENTITY,
        [gio_hang_id] bigint NOT NULL,
        [san_pham_id] bigint NOT NULL,
        [so_luong] int NOT NULL,
        [gia_tai_thoi_diem] decimal(18,2) NOT NULL,
        [mau_sac] nvarchar(max) NULL,
        [created_at] datetime2 NULL,
        [updated_at] datetime2 NULL,
        CONSTRAINT [PK_gio_hang_items] PRIMARY KEY ([id]),
        CONSTRAINT [FK_gio_hang_items_gio_hangs_gio_hang_id] FOREIGN KEY ([gio_hang_id]) REFERENCES [gio_hangs] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_gio_hang_items_san_phams_san_pham_id] FOREIGN KEY ([san_pham_id]) REFERENCES [san_phams] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [hinh_anh_san_pham] (
        [id] bigint NOT NULL IDENTITY,
        [san_pham_id] bigint NOT NULL,
        [duong_dan] nvarchar(max) NOT NULL,
        [thu_tu] int NOT NULL,
        [is_main] bit NOT NULL,
        CONSTRAINT [PK_hinh_anh_san_pham] PRIMARY KEY ([id]),
        CONSTRAINT [FK_hinh_anh_san_pham_san_phams_san_pham_id] FOREIGN KEY ([san_pham_id]) REFERENCES [san_phams] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [thong_so_san_pham] (
        [id] bigint NOT NULL IDENTITY,
        [san_pham_id] bigint NOT NULL,
        [ten] nvarchar(max) NOT NULL,
        [gia_tri] nvarchar(max) NOT NULL,
        [thu_tu] int NOT NULL,
        CONSTRAINT [PK_thong_so_san_pham] PRIMARY KEY ([id]),
        CONSTRAINT [FK_thong_so_san_pham_san_phams_san_pham_id] FOREIGN KEY ([san_pham_id]) REFERENCES [san_phams] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE TABLE [wishlists] (
        [id] int NOT NULL IDENTITY,
        [tai_khoan_id] bigint NOT NULL,
        [san_pham_id] bigint NOT NULL,
        [ngay_tao] datetime2 NULL,
        CONSTRAINT [PK_wishlists] PRIMARY KEY ([id]),
        CONSTRAINT [FK_wishlists_san_phams_san_pham_id] FOREIGN KEY ([san_pham_id]) REFERENCES [san_phams] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_wishlists_tai_khoans_tai_khoan_id] FOREIGN KEY ([tai_khoan_id]) REFERENCES [tai_khoans] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_bien_the_san_pham_san_pham_id] ON [bien_the_san_pham] ([san_pham_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_chi_tiet_don_hangs_don_hang_id] ON [chi_tiet_don_hangs] ([don_hang_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_danh_gia_san_pham_san_pham_id] ON [danh_gia_san_pham] ([san_pham_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_danh_gia_san_pham_tai_khoan_id] ON [danh_gia_san_pham] ([tai_khoan_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_dia_chis_tai_khoan_id] ON [dia_chis] ([tai_khoan_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_don_hangs_ma_giam_gia_id] ON [don_hangs] ([ma_giam_gia_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_don_hangs_tai_khoan_id] ON [don_hangs] ([tai_khoan_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_gio_hang_items_gio_hang_id] ON [gio_hang_items] ([gio_hang_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_gio_hang_items_san_pham_id] ON [gio_hang_items] ([san_pham_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_hinh_anh_san_pham_san_pham_id] ON [hinh_anh_san_pham] ([san_pham_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_san_phams_danh_muc_id] ON [san_phams] ([danh_muc_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_san_phams_thuong_hieu_id] ON [san_phams] ([thuong_hieu_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE UNIQUE INDEX [IX_thanh_toans_don_hang_id] ON [thanh_toans] ([don_hang_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_thong_so_san_pham_san_pham_id] ON [thong_so_san_pham] ([san_pham_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_wishlists_san_pham_id] ON [wishlists] ([san_pham_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    CREATE INDEX [IX_wishlists_tai_khoan_id] ON [wishlists] ([tai_khoan_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20260620143743_Init'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20260620143743_Init', N'10.0.9');
END;

COMMIT;
GO

