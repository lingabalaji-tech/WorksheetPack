SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.BrowserSessions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.BrowserSessions (
        Id uniqueidentifier NOT NULL CONSTRAINT PK_BrowserSessions PRIMARY KEY,
        AccountId nvarchar(450) NOT NULL,
        IdleUntil bigint NOT NULL,
        [Limit] bigint NOT NULL,
        CONSTRAINT FK_BrowserSessions_AspNetUsers_AccountId FOREIGN KEY (AccountId)
            REFERENCES dbo.AspNetUsers(Id) ON DELETE CASCADE
    );
    CREATE INDEX IX_BrowserSessions_AccountId ON dbo.BrowserSessions(AccountId);
    CREATE INDEX IX_BrowserSessions_IdleUntil ON dbo.BrowserSessions(IdleUntil);
END;
COMMIT;
