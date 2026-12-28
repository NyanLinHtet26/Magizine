-- Deploy before the API binaries. Do not infer identity links from email or older pitches.
-- Existing reader/author pairs must be verified by staff and linked by their IDs.
USE MagizineDB;
GO
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH('dbo.Tbl_Author', 'ReaderId') IS NULL
    EXEC(N'ALTER TABLE dbo.Tbl_Author ADD ReaderId VARCHAR(26) NULL');

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE name = 'FK_Author_Reader' AND parent_object_id = OBJECT_ID('dbo.Tbl_Author')
)
    EXEC(N'ALTER TABLE dbo.Tbl_Author ADD CONSTRAINT FK_Author_Reader
           FOREIGN KEY (ReaderId) REFERENCES dbo.Tbl_Reader(ReaderId)');

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'UX_Tbl_Author_ReaderId' AND object_id = OBJECT_ID('dbo.Tbl_Author')
)
    EXEC(N'CREATE UNIQUE NONCLUSTERED INDEX UX_Tbl_Author_ReaderId
           ON dbo.Tbl_Author(ReaderId) WHERE ReaderId IS NOT NULL AND IsDeleted = 0');

IF COL_LENGTH('dbo.Tbl_Admin', 'ActiveSessionId') IS NULL
    ALTER TABLE dbo.Tbl_Admin ADD ActiveSessionId VARCHAR(26) NULL;

COMMIT TRANSACTION;
GO
