IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'vi_tri' AND object_id = OBJECT_ID('dbo.banners'))
    ALTER TABLE [dbo].[banners] ADD [vi_tri] NVARCHAR(20) NOT NULL DEFAULT 'hero';

IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'nhan' AND object_id = OBJECT_ID('dbo.banners'))
    ALTER TABLE [dbo].[banners] ADD [nhan] NVARCHAR(40) NULL;
