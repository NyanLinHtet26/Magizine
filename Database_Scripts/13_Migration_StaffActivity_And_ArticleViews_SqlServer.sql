-- ============================================================================
-- MIGRATION 13: STAFF ACTIVITY AUDIT LOG & ARTICLE VIEW COUNT
-- Target Engine: Microsoft SQL Server 2017+ / Azure SQL Database
-- Safe to run multiple times (Idempotent)
-- ============================================================================

USE MagizineDB;
GO
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

-- ============================================================================
-- 1. ADD ViewCount TO dbo.Tbl_Article IF NOT EXISTS
-- ============================================================================

IF COL_LENGTH('dbo.Tbl_Article', 'ViewCount') IS NULL
BEGIN
    ALTER TABLE dbo.Tbl_Article
        ADD ViewCount INT NOT NULL CONSTRAINT DF_Article_ViewCount DEFAULT 0;
    PRINT 'Added ViewCount column to dbo.Tbl_Article.';
END;
GO

-- ============================================================================
-- 2. CREATE TABLE dbo.Tbl_StaffActivity IF NOT EXISTS
-- ============================================================================

IF OBJECT_ID('dbo.Tbl_StaffActivity', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Tbl_StaffActivity (
        ActivityId   VARCHAR(26)    NOT NULL PRIMARY KEY,
        ActorAdminId VARCHAR(26)    NULL CONSTRAINT FK_StaffActivity_Admin REFERENCES dbo.Tbl_Admin(AdminId),
        ActorName    NVARCHAR(100)  NOT NULL,
        ActorRole    NVARCHAR(30)   NOT NULL,
        Action       NVARCHAR(40)   NOT NULL,
        EntityType   NVARCHAR(50)   NOT NULL,
        EntityId     VARCHAR(26)    NULL,
        Summary      NVARCHAR(500)  NOT NULL,
        CreatedAt    DATETIMEOFFSET NOT NULL CONSTRAINT DF_StaffActivity_CreatedAt DEFAULT SYSDATETIMEOFFSET()
    );
    PRINT 'Created table dbo.Tbl_StaffActivity.';
END;
GO

-- ============================================================================
-- 3. CREATE PERFORMANCE INDEXES ON dbo.Tbl_StaffActivity
-- ============================================================================

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_Tbl_StaffActivity_CreatedAt'
      AND object_id = OBJECT_ID('dbo.Tbl_StaffActivity')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_Tbl_StaffActivity_CreatedAt
    ON dbo.Tbl_StaffActivity (CreatedAt DESC);
    PRINT 'Created index IX_Tbl_StaffActivity_CreatedAt on dbo.Tbl_StaffActivity.';
END;

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_Tbl_StaffActivity_Actor_Action'
      AND object_id = OBJECT_ID('dbo.Tbl_StaffActivity')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_Tbl_StaffActivity_Actor_Action
    ON dbo.Tbl_StaffActivity (ActorAdminId, Action, CreatedAt DESC);
    PRINT 'Created index IX_Tbl_StaffActivity_Actor_Action on dbo.Tbl_StaffActivity.';
END;
GO
