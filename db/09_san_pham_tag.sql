IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'tag' AND object_id = OBJECT_ID('dbo.san_phams'))
    ALTER TABLE [dbo].[san_phams] ADD [tag] NVARCHAR(80) NULL;
