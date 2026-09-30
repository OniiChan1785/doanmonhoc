IF COL_LENGTH('dbo.lien_hes', 'phan_hoi') IS NULL
BEGIN
    ALTER TABLE [dbo].[lien_hes] ADD [phan_hoi] NVARCHAR(MAX) NULL;
END;
IF COL_LENGTH('dbo.lien_hes', 'phan_hoi_at') IS NULL
BEGIN
    ALTER TABLE [dbo].[lien_hes] ADD [phan_hoi_at] DATETIME2 NULL;
END;
