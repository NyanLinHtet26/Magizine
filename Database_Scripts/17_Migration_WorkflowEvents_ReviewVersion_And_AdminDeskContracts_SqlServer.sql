-- ============================================================================
-- Migration 17: Durable Workflow Events, ReviewVersion Optimistic Concurrency,
--               Lightweight Request Lists, and Explicit Author ReaderLink Fields
-- Target: SQL Server (MagizineDB)
-- ============================================================================

USE MagizineDB;
GO
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

-- 1. Add ReviewVersion to dbo.Tbl_RequestArticle (non-null 26-char opaque version token)
IF COL_LENGTH('dbo.Tbl_RequestArticle', 'ReviewVersion') IS NULL
BEGIN
    ALTER TABLE dbo.Tbl_RequestArticle
        ADD ReviewVersion VARCHAR(26) NOT NULL
            CONSTRAINT DF_RequestArticle_ReviewVersion DEFAULT '';
END;
GO

-- Backfill any empty ReviewVersion values with a unique 26-char token
UPDATE dbo.Tbl_RequestArticle
SET ReviewVersion = LEFT(REPLACE(CONVERT(VARCHAR(36), NEWID()), '-', ''), 26)
WHERE ReviewVersion IS NULL OR LTRIM(RTRIM(ReviewVersion)) = '';
GO

-- 2. Create dbo.Tbl_RequestArticleWorkflowEvent for immutable Submitted/Rejected history
IF OBJECT_ID('dbo.Tbl_RequestArticleWorkflowEvent', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Tbl_RequestArticleWorkflowEvent (
        WorkflowEventId  VARCHAR(26) NOT NULL PRIMARY KEY,
        RequestArticleId VARCHAR(26) NOT NULL
            CONSTRAINT FK_RequestArticleWorkflowEvent_RequestArticle
                REFERENCES dbo.Tbl_RequestArticle(RequestArticleId),
        EventType        NVARCHAR(20) NOT NULL
            CONSTRAINT CK_RequestArticleWorkflowEvent_Type
                CHECK (EventType IN (N'Submitted', N'Rejected')),
        ActorId          VARCHAR(26) NULL,
        OccurredAt       DATETIMEOFFSET NOT NULL
            CONSTRAINT DF_RequestArticleWorkflowEvent_OccurredAt DEFAULT SYSDATETIMEOFFSET()
    );

    CREATE NONCLUSTERED INDEX IX_Tbl_RequestArticleWorkflowEvent_OccurredAt_EventType
        ON dbo.Tbl_RequestArticleWorkflowEvent(OccurredAt, EventType);

    CREATE NONCLUSTERED INDEX IX_Tbl_RequestArticleWorkflowEvent_RequestArticleId
        ON dbo.Tbl_RequestArticleWorkflowEvent(RequestArticleId);
END;
GO

-- 3. Conservative backfill of reliably evidenced existing rows + WorkflowHistoryFrom cutoff
IF NOT EXISTS (SELECT 1 FROM dbo.Tbl_RequestArticleWorkflowEvent)
   AND EXISTS (SELECT 1 FROM dbo.Tbl_RequestArticle WHERE IsDeleted = 0)
BEGIN
    INSERT INTO dbo.Tbl_RequestArticleWorkflowEvent (WorkflowEventId, RequestArticleId, EventType, ActorId, OccurredAt)
    SELECT
        LEFT(REPLACE(CONVERT(VARCHAR(36), NEWID()), '-', ''), 26),
        r.RequestArticleId,
        N'Submitted',
        r.AuthorId,
        r.SubmittedAt
    FROM dbo.Tbl_RequestArticle r
    WHERE r.IsDeleted = 0
      AND r.[Status] IN (N'Submitted', N'Approved')
      AND r.SubmittedAt IS NOT NULL;

    INSERT INTO dbo.Tbl_RequestArticleWorkflowEvent (WorkflowEventId, RequestArticleId, EventType, ActorId, OccurredAt)
    SELECT
        LEFT(REPLACE(CONVERT(VARCHAR(36), NEWID()), '-', ''), 26),
        r.RequestArticleId,
        N'Rejected',
        r.ReviewedByAdminId,
        r.ReviewedAt
    FROM dbo.Tbl_RequestArticle r
    WHERE r.IsDeleted = 0
      AND r.[Status] = N'Rejected'
      AND r.ReviewedAt IS NOT NULL;

    IF NOT EXISTS (SELECT 1 FROM dbo.Tbl_AboutAndAppData WHERE [Key] = N'WorkflowHistoryFrom')
    BEGIN
        DECLARE @v_yangon_today NVARCHAR(10) =
            CONVERT(NVARCHAR(10), CAST(SWITCHOFFSET(SYSDATETIMEOFFSET(), '+06:30') AS DATE), 23);

        INSERT INTO dbo.Tbl_AboutAndAppData (AppDataId, [Key], [Value], GroupName, CreatedAt)
        VALUES (
            LEFT(REPLACE(CONVERT(VARCHAR(36), NEWID()), '-', ''), 26),
            N'WorkflowHistoryFrom',
            @v_yangon_today,
            N'Dashboard',
            SYSDATETIMEOFFSET()
        );
    END;
END;
GO

-- 4. Update fn_get_author_list (2 result sets + ReaderId + WritingOpen + deterministic tie-breaker)
CREATE OR ALTER PROCEDURE dbo.fn_get_author_list
    @p_search_keyword NVARCHAR(100) = NULL,
    @p_is_approved    BIT           = NULL,
    @p_is_active      BIT           = NULL,
    @p_page           INT           = 1,
    @p_page_size      INT           = 10
AS
BEGIN
    SET NOCOUNT ON;

    SET @p_page = CASE WHEN @p_page IS NULL OR @p_page < 1 THEN 1 WHEN @p_page > 10000 THEN 10000 ELSE @p_page END;
    SET @p_page_size = CASE WHEN @p_page_size IS NULL OR @p_page_size < 1 THEN 10 WHEN @p_page_size > 100 THEN 100 ELSE @p_page_size END;

    DECLARE @v_offset BIGINT = CAST(@p_page - 1 AS BIGINT) * CAST(@p_page_size AS BIGINT);
    DECLARE @v_total BIGINT;

    SELECT @v_total = COUNT(1)
    FROM dbo.Tbl_Author a
    WHERE a.IsDeleted = 0
      AND (@p_search_keyword IS NULL OR a.FirstName LIKE N'%' + @p_search_keyword + N'%' OR a.LastName LIKE N'%' + @p_search_keyword + N'%' OR a.Email LIKE N'%' + @p_search_keyword + N'%')
      AND (@p_is_approved IS NULL OR a.IsApproved = @p_is_approved)
      AND (@p_is_active IS NULL OR a.IsActive = @p_is_active);

    SELECT @v_total AS TotalCount;

    SELECT
        a.AuthorId,
        a.ReaderId,
        CAST(
            CASE
                WHEN a.ReaderId IS NOT NULL
                 AND a.IsApproved = 1
                 AND a.IsActive = 1
                 AND r.ReaderId IS NOT NULL
                 AND r.IsActive = 1
                THEN 1
                ELSE 0
            END AS BIT
        ) AS WritingOpen,
        a.FirstName,
        a.LastName,
        a.Email,
        a.Title,
        a.Bio,
        a.PhotoUrl,
        a.InstagramUrl,
        a.TwitterUrl,
        a.WebsiteUrl,
        a.Slug,
        a.IsApproved,
        a.IsActive,
        a.LastLoginAt,
        a.CreatedAt,
        a.UpdatedAt
    FROM dbo.Tbl_Author a
    LEFT JOIN dbo.Tbl_Reader r ON r.ReaderId = a.ReaderId AND r.IsDeleted = 0
    WHERE a.IsDeleted = 0
      AND (@p_search_keyword IS NULL OR a.FirstName LIKE N'%' + @p_search_keyword + N'%' OR a.LastName LIKE N'%' + @p_search_keyword + N'%' OR a.Email LIKE N'%' + @p_search_keyword + N'%')
      AND (@p_is_approved IS NULL OR a.IsApproved = @p_is_approved)
      AND (@p_is_active IS NULL OR a.IsActive = @p_is_active)
    ORDER BY a.CreatedAt DESC, a.AuthorId DESC
    OFFSET @v_offset ROWS
    FETCH NEXT @p_page_size ROWS ONLY;
END;
GO

-- 5. Update fn_get_author_by_id (ReaderId + WritingOpen)
CREATE OR ALTER PROCEDURE dbo.fn_get_author_by_id
    @p_author_id VARCHAR(26)
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        a.AuthorId,
        a.ReaderId,
        CAST(
            CASE
                WHEN a.ReaderId IS NOT NULL
                 AND a.IsApproved = 1
                 AND a.IsActive = 1
                 AND r.ReaderId IS NOT NULL
                 AND r.IsActive = 1
                THEN 1
                ELSE 0
            END AS BIT
        ) AS WritingOpen,
        a.FirstName,
        a.LastName,
        a.Email,
        a.Title,
        a.Bio,
        a.PhotoUrl,
        a.InstagramUrl,
        a.TwitterUrl,
        a.WebsiteUrl,
        a.Slug,
        a.IsApproved,
        a.IsActive,
        a.LastLoginAt,
        a.CreatedAt,
        a.UpdatedAt
    FROM dbo.Tbl_Author a
    LEFT JOIN dbo.Tbl_Reader r ON r.ReaderId = a.ReaderId AND r.IsDeleted = 0
    WHERE a.AuthorId = @p_author_id
      AND a.IsDeleted = 0;
END;
GO

-- 6. Update fn_get_request_article_list (2 result sets + lightweight summary without Body + unique tie-breaker)
CREATE OR ALTER PROCEDURE dbo.fn_get_request_article_list
    @p_search_keyword NVARCHAR(200) = NULL,
    @p_category_id    VARCHAR(26)   = NULL,
    @p_author_id      VARCHAR(26)   = NULL,
    @p_status         NVARCHAR(20)  = NULL,
    @p_exclude_draft  BIT           = 0,
    @p_page           INT           = 1,
    @p_page_size      INT           = 10
AS
BEGIN
    SET NOCOUNT ON;

    SET @p_page = CASE WHEN @p_page IS NULL OR @p_page < 1 THEN 1 WHEN @p_page > 10000 THEN 10000 ELSE @p_page END;
    SET @p_page_size = CASE WHEN @p_page_size IS NULL OR @p_page_size < 1 THEN 10 WHEN @p_page_size > 100 THEN 100 ELSE @p_page_size END;

    DECLARE @v_offset BIGINT = CAST(@p_page - 1 AS BIGINT) * CAST(@p_page_size AS BIGINT);
    DECLARE @v_total BIGINT;

    SELECT @v_total = COUNT(1)
    FROM dbo.Tbl_RequestArticle r
    INNER JOIN dbo.Tbl_ArticleCategory c ON r.ArticleCategoryId = c.ArticleCategoryId AND c.IsDeleted = 0
    INNER JOIN dbo.Tbl_Author a ON r.AuthorId = a.AuthorId AND a.IsDeleted = 0
    WHERE r.IsDeleted = 0
      AND (@p_exclude_draft = 0 OR r.[Status] NOT IN (N'Draft', N'Pitched', N'Kept', N'Declined'))
      AND (@p_search_keyword IS NULL OR r.Title LIKE N'%' + @p_search_keyword + N'%' OR r.SubTitle LIKE N'%' + @p_search_keyword + N'%')
      AND (@p_category_id IS NULL OR @p_category_id = '' OR r.ArticleCategoryId = @p_category_id)
      AND (@p_author_id IS NULL OR @p_author_id = '' OR r.AuthorId = @p_author_id)
      AND (@p_status IS NULL OR @p_status = N'' OR r.[Status] = @p_status);

    SELECT @v_total AS TotalCount;

    SELECT
        r.RequestArticleId,
        r.Title,
        r.SubTitle,
        r.Slug,
        r.PhotoUrl,
        r.ArticleCategoryId,
        c.[Name] AS CategoryName,
        r.AuthorId,
        CONCAT(a.FirstName, N' ', a.LastName) AS AuthorName,
        r.[Status],
        r.SubmittedAt,
        r.ReviewedAt,
        r.ReviewedByAdminId,
        r.AdminNotes,
        r.PublishedArticleId,
        r.CreatedAt,
        r.UpdatedAt
    FROM dbo.Tbl_RequestArticle r
    INNER JOIN dbo.Tbl_ArticleCategory c ON r.ArticleCategoryId = c.ArticleCategoryId AND c.IsDeleted = 0
    INNER JOIN dbo.Tbl_Author a ON r.AuthorId = a.AuthorId AND a.IsDeleted = 0
    WHERE r.IsDeleted = 0
      AND (@p_exclude_draft = 0 OR r.[Status] NOT IN (N'Draft', N'Pitched', N'Kept', N'Declined'))
      AND (@p_search_keyword IS NULL OR r.Title LIKE N'%' + @p_search_keyword + N'%' OR r.SubTitle LIKE N'%' + @p_search_keyword + N'%')
      AND (@p_category_id IS NULL OR @p_category_id = '' OR r.ArticleCategoryId = @p_category_id)
      AND (@p_author_id IS NULL OR @p_author_id = '' OR r.AuthorId = @p_author_id)
      AND (@p_status IS NULL OR @p_status = N'' OR r.[Status] = @p_status)
    ORDER BY COALESCE(r.SubmittedAt, r.CreatedAt) DESC, r.RequestArticleId DESC
    OFFSET @v_offset ROWS
    FETCH NEXT @p_page_size ROWS ONLY;
END;
GO

-- 7. Update fn_get_request_article_by_id (include ReviewVersion)
CREATE OR ALTER PROCEDURE dbo.fn_get_request_article_by_id
    @p_request_id    VARCHAR(26),
    @p_author_id     VARCHAR(26) = NULL,
    @p_exclude_draft BIT         = 0
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        r.RequestArticleId,
        r.Title,
        r.SubTitle,
        r.Slug,
        r.Body,
        r.PhotoUrl,
        r.PhotoCaption,
        r.PhotoCredit,
        r.ArticleCategoryId,
        c.[Name] AS CategoryName,
        r.AuthorId,
        CONCAT(a.FirstName, N' ', a.LastName) AS AuthorName,
        r.[Status],
        r.SubmittedAt,
        r.ReviewedAt,
        r.ReviewedByAdminId,
        r.AdminNotes,
        r.PublishedArticleId,
        r.CreatedAt,
        r.UpdatedAt,
        r.ReviewVersion
    FROM dbo.Tbl_RequestArticle r
    INNER JOIN dbo.Tbl_ArticleCategory c ON r.ArticleCategoryId = c.ArticleCategoryId AND c.IsDeleted = 0
    INNER JOIN dbo.Tbl_Author a ON r.AuthorId = a.AuthorId AND a.IsDeleted = 0
    WHERE r.RequestArticleId = @p_request_id
      AND r.IsDeleted = 0
      AND (@p_exclude_draft = 0 OR r.[Status] NOT IN (N'Draft', N'Pitched', N'Kept', N'Declined'))
      AND (@p_author_id IS NULL OR @p_author_id = '' OR r.AuthorId = @p_author_id);
END;
GO
