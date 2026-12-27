SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.SavedPacks', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.SavedPacks (
        Id uniqueidentifier NOT NULL CONSTRAINT PK_SavedPacks PRIMARY KEY,
        AccountId nvarchar(450) NOT NULL,
        Settings nvarchar(max) NOT NULL,
        Created bigint NOT NULL,
        CONSTRAINT FK_SavedPacks_AspNetUsers_AccountId FOREIGN KEY (AccountId)
            REFERENCES dbo.AspNetUsers(Id) ON DELETE CASCADE
    );
    CREATE INDEX IX_SavedPacks_AccountId ON dbo.SavedPacks(AccountId);
END;
COMMIT;
