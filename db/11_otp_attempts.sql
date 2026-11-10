IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE name = 'attempts' AND object_id = OBJECT_ID('dbo.password_reset_tokens'))
    ALTER TABLE [dbo].[password_reset_tokens] ADD [attempts] INT NOT NULL CONSTRAINT DF_password_reset_tokens_attempts DEFAULT 0;
