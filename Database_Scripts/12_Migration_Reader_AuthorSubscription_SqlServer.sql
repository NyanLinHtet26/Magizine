-- ============================================================================
-- MIGRATION 12: PUBLIC READER AUTHOR SUBSCRIPTIONS
-- Target Engine: Microsoft SQL Server 2017+ / Azure SQL Database
-- Safe to run multiple times (Idempotent)
-- ============================================================================

USE MagizineDB;
GO
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

-- ============================================================================
-- 1. CREATE TABLE dbo.Tbl_ReaderAuthorSubscription IF NOT EXISTS
-- ============================================================================

IF OBJECT_ID('dbo.Tbl_ReaderAuthorSubscription', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Tbl_ReaderAuthorSubscription (
        ReaderAuthorSubscriptionId VARCHAR(26)    NOT NULL PRIMARY KEY,
        ReaderId                   VARCHAR(26)    NOT NULL CONSTRAINT FK_ReaderAuthorSubscription_Reader REFERENCES dbo.Tbl_Reader(ReaderId) ON DELETE CASCADE,
        AuthorId                   VARCHAR(26)    NOT NULL CONSTRAINT FK_ReaderAuthorSubscription_Author REFERENCES dbo.Tbl_Author(AuthorId) ON DELETE CASCADE,
        CreatedAt                  DATETIMEOFFSET NOT NULL CONSTRAINT DF_ReaderAuthorSubscription_CreatedAt DEFAULT SYSDATETIMEOFFSET(),
        CONSTRAINT UQ_ReaderAuthorSubscription_Reader_Author UNIQUE NONCLUSTERED (ReaderId, AuthorId)
    );
    PRINT 'Created table dbo.Tbl_ReaderAuthorSubscription.';
END;
GO

-- ============================================================================
-- 2. CREATE PERFORMANCE INDEXES
-- ============================================================================

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_Tbl_ReaderAuthorSubscription_ReaderId_CreatedAt'
      AND object_id = OBJECT_ID('dbo.Tbl_ReaderAuthorSubscription')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_Tbl_ReaderAuthorSubscription_ReaderId_CreatedAt
    ON dbo.Tbl_ReaderAuthorSubscription (ReaderId, CreatedAt DESC);
    PRINT 'Created index IX_Tbl_ReaderAuthorSubscription_ReaderId_CreatedAt on dbo.Tbl_ReaderAuthorSubscription.';
END;

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_Tbl_ReaderAuthorSubscription_AuthorId'
      AND object_id = OBJECT_ID('dbo.Tbl_ReaderAuthorSubscription')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_Tbl_ReaderAuthorSubscription_AuthorId
    ON dbo.Tbl_ReaderAuthorSubscription (AuthorId);
    PRINT 'Created index IX_Tbl_ReaderAuthorSubscription_AuthorId on dbo.Tbl_ReaderAuthorSubscription.';
END;
GO
