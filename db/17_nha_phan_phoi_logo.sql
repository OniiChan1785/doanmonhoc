-- Nhà phân phối có logo để hiện ở mục "Các hãng hợp tác" cuối trang chủ (trước đây là 12 ảnh cứng brand-01..12).
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'logo' AND object_id = OBJECT_ID('dbo.nha_phan_phois'))
    ALTER TABLE [dbo].[nha_phan_phois] ADD [logo] NVARCHAR(500) NULL;
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'website' AND object_id = OBJECT_ID('dbo.nha_phan_phois'))
    ALTER TABLE [dbo].[nha_phan_phois] ADD [website] NVARCHAR(500) NULL;
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'hien_trang_chu' AND object_id = OBJECT_ID('dbo.nha_phan_phois'))
    ALTER TABLE [dbo].[nha_phan_phois] ADD [hien_trang_chu] BIT NOT NULL CONSTRAINT DF_nha_phan_phois_hien_trang_chu DEFAULT 0;
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'thu_tu' AND object_id = OBJECT_ID('dbo.nha_phan_phois'))
    ALTER TABLE [dbo].[nha_phan_phois] ADD [thu_tu] INT NOT NULL CONSTRAINT DF_nha_phan_phois_thu_tu DEFAULT 0;
GO

-- Chỉ chạy một lần (khi chưa hãng nào có logo): đưa 12 logo đang hiện ở trang chủ vào bảng, giữ đúng thứ tự.
-- Hãng đã có sẵn trong bảng (Finalmouse, Pulsar) thì chỉ gắn logo, không tạo trùng.
IF NOT EXISTS (SELECT 1 FROM [dbo].[nha_phan_phois] WHERE [logo] IS NOT NULL)
BEGIN
    DECLARE @logos TABLE ([ten] NVARCHAR(200), [logo] NVARCHAR(500), [thu_tu] INT);
    INSERT INTO @logos VALUES
        ('Yuki Aim',   'assets/images/brands/brand-01.jpg', 1),
        ('Fnatic',     'assets/images/brands/brand-02.jpg', 2),
        ('Pwnage',     'assets/images/brands/brand-03.jpg', 3),
        ('Lamzu',      'assets/images/brands/brand-04.jpg', 4),
        ('Pulsar',     'assets/images/brands/brand-05.jpg', 5),
        ('Rawm',       'assets/images/brands/brand-06.jpg', 6),
        ('WLMouse',    'assets/images/brands/brand-07.jpg', 7),
        ('Finalmouse', 'assets/images/brands/brand-08.jpg', 8),
        ('Artisan',    'assets/images/brands/brand-09.jpg', 9),
        ('Scyrox',     'assets/images/brands/brand-10.jpg', 10),
        ('Esptiger',   'assets/images/brands/brand-11.jpg', 11),
        ('Dysphoria',  'assets/images/brands/brand-12.jpg', 12);

    UPDATE n SET n.[logo] = l.[logo], n.[hien_trang_chu] = 1, n.[thu_tu] = l.[thu_tu], n.[updated_at] = GETDATE()
    FROM [dbo].[nha_phan_phois] n
    JOIN @logos l ON n.[ten] LIKE l.[ten] + '%'
    WHERE n.[deleted_at] IS NULL;

    INSERT INTO [dbo].[nha_phan_phois] ([ten], [icon], [so_sku], [trang_thai], [logo], [hien_trang_chu], [thu_tu], [created_at], [updated_at])
    SELECT l.[ten], 'fa-solid fa-truck-field', 0, 'active', l.[logo], 1, l.[thu_tu], GETDATE(), GETDATE()
    FROM @logos l
    WHERE NOT EXISTS (SELECT 1 FROM [dbo].[nha_phan_phois] n WHERE n.[ten] LIKE l.[ten] + '%');
END
