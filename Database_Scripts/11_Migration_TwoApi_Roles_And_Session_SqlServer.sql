-- ============================================================================
-- Migration 11: 2-API Role Separation, Reader Session Revocation & SP Fixes
-- ============================================================================
-- 1. Consolidate Tbl_Admin.Role ('SuperAdmin' -> 'Admin') for 2-role RBAC (Admin, Editor)
-- 2. Add Tbl_Reader.ActiveSessionId for immediate revocation on logout/deactivation
-- 3. Ensure UX_Tbl_Author_ReaderId filters IsDeleted = 0
-- 4. Convert declined reader pitches from 'Rejected' -> 'Declined'
-- 5. Update Dapper stored procedures (exclude Pitched/Kept/Declined from Admin review queue,
--    project Author.LastLoginAt, filter IsDeleted = 0 on JOINs, guard OFFSET & default PageSize = 10)
-- ============================================================================

USE MagizineDB;
GO
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- 1. Consolidate SuperAdmin -> Admin
UPDATE dbo.Tbl_Admin
SET Role = N'Admin',
    UpdatedAt = SYSDATETIMEOFFSET()
WHERE Role = N'SuperAdmin';

-- 2. Add ActiveSessionId to Tbl_Reader for immediate access-token revocation
IF COL_LENGTH('dbo.Tbl_Reader', 'ActiveSessionId') IS NULL
BEGIN
    ALTER TABLE dbo.Tbl_Reader ADD ActiveSessionId VARCHAR(26) NULL;
END

-- 3. Ensure UX_Tbl_Author_ReaderId includes AND IsDeleted = 0
IF EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = 'UX_Tbl_Author_ReaderId'
      AND object_id = OBJECT_ID('dbo.Tbl_Author')
      AND (filter_definition IS NULL OR filter_definition NOT LIKE '%IsDeleted%')
)
BEGIN
    DROP INDEX UX_Tbl_Author_ReaderId ON dbo.Tbl_Author;
END

IF NOT EXISTS (
    SELECT 1
    FROM sys.indexes
    WHERE name = 'UX_Tbl_Author_ReaderId'
      AND object_id = OBJECT_ID('dbo.Tbl_Author')
)
BEGIN
    EXEC(N'CREATE UNIQUE NONCLUSTERED INDEX UX_Tbl_Author_ReaderId
           ON dbo.Tbl_Author(ReaderId) WHERE ReaderId IS NOT NULL AND IsDeleted = 0');
END

-- 4. Separate declined reader pitches from rejected manuscripts
IF COL_LENGTH('dbo.Tbl_RequestArticle', 'ReaderId') IS NOT NULL
BEGIN
    EXEC(N'UPDATE dbo.Tbl_RequestArticle
           SET Status = N''Declined'',
               UpdatedAt = SYSDATETIMEOFFSET()
           WHERE IsDeleted = 0
             AND ReaderId IS NOT NULL
             AND Status = N''Rejected''
             AND AdminNotes = N''The desk declined this request to write.''');
END

COMMIT TRANSACTION;
GO

-- ============================================================================
-- 5. UPDATED STORED PROCEDURES
-- ============================================================================

-- Procedure: fn_get_article_category_list
CREATE OR ALTER PROCEDURE dbo.fn_get_article_category_list
    @p_search_keyword NVARCHAR(100) = NULL,
    @p_is_active      BIT           = NULL,
    @p_page           INT           = 1,
    @p_page_size      INT           = 10
AS
BEGIN
    SET NOCOUNT ON;

    SET @p_page = CASE WHEN @p_page IS NULL OR @p_page < 1 THEN 1 WHEN @p_page > 10000 THEN 10000 ELSE @p_page END;
    SET @p_page_size = CASE WHEN @p_page_size IS NULL OR @p_page_size < 1 THEN 10 WHEN @p_page_size > 1000 THEN 1000 ELSE @p_page_size END;

    DECLARE @v_offset BIGINT = CAST(@p_page - 1 AS BIGINT) * CAST(@p_page_size AS BIGINT);
    DECLARE @v_total BIGINT;

    SELECT @v_total = COUNT(1)
    FROM dbo.Tbl_ArticleCategory c
    WHERE c.IsDeleted = 0
      AND (@p_search_keyword IS NULL OR c.[Name] LIKE N'%' + @p_search_keyword + N'%');

    SELECT
        @v_total AS TotalCount,
        c.ArticleCategoryId,
        c.[Name],
        c.Slug,
        c.[Description],
        c.SortOrder,
        c.CreatedAt,
        c.UpdatedAt
    FROM dbo.Tbl_ArticleCategory c
    WHERE c.IsDeleted = 0
      AND (@p_search_keyword IS NULL OR c.[Name] LIKE N'%' + @p_search_keyword + N'%')
    ORDER BY c.SortOrder ASC, c.CreatedAt ASC
    OFFSET @v_offset ROWS
    FETCH NEXT @p_page_size ROWS ONLY;
END;
GO

-- Procedure: fn_get_author_list (now includes LastLoginAt)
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

    SELECT
        @v_total AS TotalCount,
        a.AuthorId,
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
    WHERE a.IsDeleted = 0
      AND (@p_search_keyword IS NULL OR a.FirstName LIKE N'%' + @p_search_keyword + N'%' OR a.LastName LIKE N'%' + @p_search_keyword + N'%' OR a.Email LIKE N'%' + @p_search_keyword + N'%')
      AND (@p_is_approved IS NULL OR a.IsApproved = @p_is_approved)
      AND (@p_is_active IS NULL OR a.IsActive = @p_is_active)
    ORDER BY a.CreatedAt DESC
    OFFSET @v_offset ROWS
    FETCH NEXT @p_page_size ROWS ONLY;
END;
GO

-- Procedure: fn_get_author_by_id (now includes LastLoginAt)
CREATE OR ALTER PROCEDURE dbo.fn_get_author_by_id
    @p_author_id VARCHAR(26)
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        a.AuthorId,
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
    WHERE a.AuthorId = @p_author_id
      AND a.IsDeleted = 0;
END;
GO

-- Procedure: fn_get_article_list (consistent IsDeleted JOINs & OFFSET guard)
CREATE OR ALTER PROCEDURE dbo.fn_get_article_list
    @p_search_keyword NVARCHAR(200) = NULL,
    @p_category_id    VARCHAR(26)   = NULL,
    @p_author_id      VARCHAR(26)   = NULL,
    @p_status         NVARCHAR(20)  = NULL,
    @p_is_featured    BIT           = NULL,
    @p_is_spotlight   BIT           = NULL,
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
    FROM dbo.Tbl_Article ar
    INNER JOIN dbo.Tbl_ArticleCategory c ON ar.ArticleCategoryId = c.ArticleCategoryId AND c.IsDeleted = 0
    INNER JOIN dbo.Tbl_Author a ON ar.AuthorId = a.AuthorId AND a.IsDeleted = 0
    WHERE ar.IsDeleted = 0
      AND (@p_search_keyword IS NULL OR ar.Title LIKE N'%' + @p_search_keyword + N'%' OR ar.SubTitle LIKE N'%' + @p_search_keyword + N'%')
      AND (@p_category_id IS NULL OR @p_category_id = '' OR ar.ArticleCategoryId = @p_category_id)
      AND (@p_author_id IS NULL OR @p_author_id = '' OR ar.AuthorId = @p_author_id)
      AND (@p_status IS NULL OR @p_status = N'' OR ar.[Status] = @p_status)
      AND (@p_is_featured IS NULL OR ar.IsFeatured = @p_is_featured)
      AND (@p_is_spotlight IS NULL OR ar.IsSpotlight = @p_is_spotlight);

    SELECT
        @v_total AS TotalCount,
        ar.ArticleId,
        ar.Title,
        ar.SubTitle,
        ar.Slug,
        ar.Body,
        ar.PhotoUrl,
        ar.PhotoCaption,
        ar.PhotoCredit,
        ar.ArticleCategoryId,
        c.[Name] AS CategoryName,
        ar.AuthorId,
        CONCAT(a.FirstName, N' ', a.LastName) AS AuthorName,
        ar.[Status],
        ar.PublishedAt,
        ar.IsFeatured,
        ar.IsSpotlight,
        ar.CreatedAt,
        ar.UpdatedAt
    FROM dbo.Tbl_Article ar
    INNER JOIN dbo.Tbl_ArticleCategory c ON ar.ArticleCategoryId = c.ArticleCategoryId AND c.IsDeleted = 0
    INNER JOIN dbo.Tbl_Author a ON ar.AuthorId = a.AuthorId AND a.IsDeleted = 0
    WHERE ar.IsDeleted = 0
      AND (@p_search_keyword IS NULL OR ar.Title LIKE N'%' + @p_search_keyword + N'%' OR ar.SubTitle LIKE N'%' + @p_search_keyword + N'%')
      AND (@p_category_id IS NULL OR @p_category_id = '' OR ar.ArticleCategoryId = @p_category_id)
      AND (@p_author_id IS NULL OR @p_author_id = '' OR ar.AuthorId = @p_author_id)
      AND (@p_status IS NULL OR @p_status = N'' OR ar.[Status] = @p_status)
      AND (@p_is_featured IS NULL OR ar.IsFeatured = @p_is_featured)
      AND (@p_is_spotlight IS NULL OR ar.IsSpotlight = @p_is_spotlight)
    ORDER BY COALESCE(ar.PublishedAt, ar.CreatedAt) DESC
    OFFSET @v_offset ROWS
    FETCH NEXT @p_page_size ROWS ONLY;
END;
GO

-- Procedure: fn_get_article_by_id
CREATE OR ALTER PROCEDURE dbo.fn_get_article_by_id
    @p_article_id VARCHAR(26),
    @p_author_id  VARCHAR(26) = NULL
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        ar.ArticleId,
        ar.Title,
        ar.SubTitle,
        ar.Slug,
        ar.Body,
        ar.PhotoUrl,
        ar.PhotoCaption,
        ar.PhotoCredit,
        ar.ArticleCategoryId,
        c.[Name] AS CategoryName,
        ar.AuthorId,
        CONCAT(a.FirstName, N' ', a.LastName) AS AuthorName,
        ar.[Status],
        ar.PublishedAt,
        ar.IsFeatured,
        ar.IsSpotlight,
        ar.CreatedAt,
        ar.UpdatedAt
    FROM dbo.Tbl_Article ar
    INNER JOIN dbo.Tbl_ArticleCategory c ON ar.ArticleCategoryId = c.ArticleCategoryId AND c.IsDeleted = 0
    INNER JOIN dbo.Tbl_Author a ON ar.AuthorId = a.AuthorId AND a.IsDeleted = 0
    WHERE ar.ArticleId = @p_article_id
      AND ar.IsDeleted = 0
      AND (@p_author_id IS NULL OR @p_author_id = '' OR ar.AuthorId = @p_author_id);
END;
GO

-- Procedure: fn_get_article_by_slug
CREATE OR ALTER PROCEDURE dbo.fn_get_article_by_slug
    @p_slug NVARCHAR(200)
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        ar.ArticleId,
        ar.Title,
        ar.SubTitle,
        ar.Slug,
        ar.Body,
        ar.PhotoUrl,
        ar.PhotoCaption,
        ar.PhotoCredit,
        ar.ArticleCategoryId,
        c.[Name] AS CategoryName,
        ar.AuthorId,
        CONCAT(a.FirstName, N' ', a.LastName) AS AuthorName,
        ar.[Status],
        ar.PublishedAt,
        ar.IsFeatured,
        ar.IsSpotlight,
        ar.CreatedAt,
        ar.UpdatedAt
    FROM dbo.Tbl_Article ar
    INNER JOIN dbo.Tbl_ArticleCategory c ON ar.ArticleCategoryId = c.ArticleCategoryId AND c.IsDeleted = 0
    INNER JOIN dbo.Tbl_Author a ON ar.AuthorId = a.AuthorId AND a.IsDeleted = 0
    WHERE ar.Slug = @p_slug
      AND ar.IsDeleted = 0;
END;
GO

-- Procedure: fn_get_request_article_list (excludes Draft, Pitched, Kept, Declined when @p_exclude_draft = 1)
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

    SELECT
        @v_total AS TotalCount,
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
    ORDER BY COALESCE(r.SubmittedAt, r.CreatedAt) DESC
    OFFSET @v_offset ROWS
    FETCH NEXT @p_page_size ROWS ONLY;
END;
GO

-- Procedure: fn_get_request_article_by_id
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
        r.UpdatedAt
    FROM dbo.Tbl_RequestArticle r
    INNER JOIN dbo.Tbl_ArticleCategory c ON r.ArticleCategoryId = c.ArticleCategoryId AND c.IsDeleted = 0
    INNER JOIN dbo.Tbl_Author a ON r.AuthorId = a.AuthorId AND a.IsDeleted = 0
    WHERE r.RequestArticleId = @p_request_id
      AND r.IsDeleted = 0
      AND (@p_exclude_draft = 0 OR r.[Status] NOT IN (N'Draft', N'Pitched', N'Kept', N'Declined'))
      AND (@p_author_id IS NULL OR @p_author_id = '' OR r.AuthorId = @p_author_id);
END;
GO
