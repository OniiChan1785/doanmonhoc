IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'kich_thuoc' AND object_id = OBJECT_ID('dbo.san_pham_2nd'))
    ALTER TABLE [dbo].[san_pham_2nd] ADD [kich_thuoc] NVARCHAR(100) NULL;

IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'mau_sac' AND object_id = OBJECT_ID('dbo.san_pham_2nd'))
    ALTER TABLE [dbo].[san_pham_2nd] ADD [mau_sac] NVARCHAR(100) NULL;
