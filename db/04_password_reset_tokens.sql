IF OBJECT_ID(N'[dbo].[password_reset_tokens]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[password_reset_tokens] (
        [id] BIGINT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [tai_khoan_id] BIGINT NOT NULL,
        [token] NVARCHAR(200) NOT NULL,
        [expires_at] DATETIME2 NOT NULL,
        [used_at] DATETIME2 NULL,
        [created_at] DATETIME2 NOT NULL,
        CONSTRAINT [FK_password_reset_tokens_tai_khoans] FOREIGN KEY ([tai_khoan_id])
            REFERENCES [dbo].[tai_khoans] ([id]) ON DELETE CASCADE
    );
    CREATE UNIQUE INDEX [IX_password_reset_tokens_token] ON [dbo].[password_reset_tokens] ([token]);
    CREATE INDEX [IX_password_reset_tokens_tai_khoan_id] ON [dbo].[password_reset_tokens] ([tai_khoan_id]);
END;
