-- ============================================================================
-- MIGRATION 15: DAILY ARTICLE VIEWS & TRENDING OVERRIDE AUDIT TABLE (B15)
-- Target Engine: Microsoft SQL Server 2017+ / Azure SQL Database
-- Safe to run multiple times (Idempotent)
-- ============================================================================

USE MagizineDB;
GO
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

-- ============================================================================
-- 1. CREATE dbo.Tbl_ArticleViewDaily (Per-Day View Counts for 7-Day Trending)
-- ============================================================================

IF OBJECT_ID('dbo.Tbl_ArticleViewDaily', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Tbl_ArticleViewDaily (
        ArticleId VARCHAR(26) NOT NULL
            CONSTRAINT FK_ArticleViewDaily_Article REFERENCES dbo.Tbl_Article(ArticleId),
        ViewDate  DATE        NOT NULL,
        ViewCount INT         NOT NULL CONSTRAINT DF_ArticleViewDaily_ViewCount DEFAULT 0,
        CONSTRAINT PK_Tbl_ArticleViewDaily PRIMARY KEY (ArticleId, ViewDate)
    );

    CREATE NONCLUSTERED INDEX IX_Tbl_ArticleViewDaily_ViewDate
        ON dbo.Tbl_ArticleViewDaily (ViewDate)
        INCLUDE (ArticleId, ViewCount);

    PRINT 'Created dbo.Tbl_ArticleViewDaily.';
END;
GO

-- ============================================================================
-- 2. CREATE dbo.Tbl_TrendingOverride (Audited Admin Trending Selection)
-- ============================================================================

IF OBJECT_ID('dbo.Tbl_TrendingOverride', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Tbl_TrendingOverride (
        TrendingOverrideId VARCHAR(26)    NOT NULL PRIMARY KEY,
        ArticleId          VARCHAR(26)    NOT NULL
            CONSTRAINT FK_TrendingOverride_Article REFERENCES dbo.Tbl_Article(ArticleId),
        EndsAt             DATETIMEOFFSET NULL,
        SetByAdminId       VARCHAR(26)    NOT NULL
            CONSTRAINT FK_TrendingOverride_SetBy REFERENCES dbo.Tbl_Admin(AdminId),
        CreatedAt          DATETIMEOFFSET NOT NULL CONSTRAINT DF_TrendingOverride_CreatedAt DEFAULT SYSDATETIMEOFFSET(),
        RemovedAt          DATETIMEOFFSET NULL,
        RemovedByAdminId   VARCHAR(26)    NULL
            CONSTRAINT FK_TrendingOverride_RemovedBy REFERENCES dbo.Tbl_Admin(AdminId)
    );

    CREATE NONCLUSTERED INDEX IX_Tbl_TrendingOverride_Active
        ON dbo.Tbl_TrendingOverride (CreatedAt DESC)
        WHERE RemovedAt IS NULL;

    PRINT 'Created dbo.Tbl_TrendingOverride.';
END;
GO
