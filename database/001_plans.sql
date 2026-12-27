SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.Plans', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Plans (
        Id int IDENTITY PRIMARY KEY,
        Code varchar(16) NOT NULL,
        Version int NOT NULL CHECK (Version > 0),
        AmountPaise int NOT NULL CHECK (AmountPaise >= 0),
        Quota int NOT NULL CHECK (Quota > 0),
        Period varchar(20) NOT NULL CHECK (Period IN ('ist-day','once','billing-month')),
        Published bit NOT NULL,
        UNIQUE (Code, Version)
    );
    CREATE UNIQUE INDEX UX_Plans_Published ON dbo.Plans(Code) WHERE Published = 1;
    INSERT dbo.Plans (Code, Version, AmountPaise, Quota, Period, Published) VALUES
        ('free',1,0,1,'ist-day',1),
        ('weekly',1,1900,1,'once',1),
        ('monthly',1,4900,10,'billing-month',1);
END;
COMMIT;
