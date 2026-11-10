IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_password_reset_tokens_token' AND object_id = OBJECT_ID('dbo.password_reset_tokens') AND is_unique = 1)
BEGIN
    DROP INDEX [IX_password_reset_tokens_token] ON [dbo].[password_reset_tokens];
    CREATE INDEX [IX_password_reset_tokens_token] ON [dbo].[password_reset_tokens] ([token]);
END;
