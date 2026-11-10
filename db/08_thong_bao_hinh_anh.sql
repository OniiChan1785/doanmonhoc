IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'hinh_anh' AND object_id = OBJECT_ID('dbo.thong_baos'))
    ALTER TABLE [dbo].[thong_baos] ADD [hinh_anh] NVARCHAR(500) NULL;
