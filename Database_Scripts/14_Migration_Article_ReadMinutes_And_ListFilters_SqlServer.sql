-- ============================================================================
-- MIGRATION 14: ARTICLE READ MINUTES & SMALL ARTICLE LIST FILTERS (B11)
-- Target Engine: Microsoft SQL Server 2017+ / Azure SQL Database
-- Safe to run multiple times (Idempotent)
-- ============================================================================

USE MagizineDB;
GO
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

-- ============================================================================
-- 1. ADD ReadMinutes TO dbo.Tbl_Article IF NOT EXISTS + BACKFILL
-- ============================================================================

IF COL_LENGTH('dbo.Tbl_Article', 'ReadMinutes') IS NULL
BEGIN
    ALTER TABLE dbo.Tbl_Article
        ADD ReadMinutes INT NULL;
    PRINT 'Added ReadMinutes column to dbo.Tbl_Article.';
END;
GO

UPDATE dbo.Tbl_Article
SET ReadMinutes = CASE
    WHEN NULLIF(LTRIM(RTRIM(Body)), N'') IS NULL THEN NULL
    ELSE CASE
        WHEN ROUND(
            (LEN(LTRIM(RTRIM(Body))) - LEN(REPLACE(LTRIM(RTRIM(Body)), N' ', N'')) + 1) / 220.0,
            0
        ) < 1 THEN 1
        ELSE CAST(ROUND(
            (LEN(LTRIM(RTRIM(Body))) - LEN(REPLACE(LTRIM(RTRIM(Body)), N' ', N'')) + 1) / 220.0,
            0
        ) AS INT)
    END
END
WHERE ReadMinutes IS NULL
  AND NULLIF(LTRIM(RTRIM(Body)), N'') IS NOT NULL;
GO

-- ============================================================================
-- 2. UPDATE fn_get_article_list (HasCover, ExcludeArticleId, AuthorSlug,
--    ReadMinutes, NO Body, separate TotalCount result set for empty pages)
-- ============================================================================

CREATE OR ALTER PROCEDURE dbo.fn_get_article_list
    @p_search_keyword     NVARCHAR(200) = NULL,
    @p_category_id        VARCHAR(26)   = NULL,
    @p_author_id          VARCHAR(26)   = NULL,
    @p_status             NVARCHAR(20)  = NULL,
    @p_is_featured        BIT           = NULL,
    @p_is_spotlight       BIT           = NULL,
    @p_has_cover          BIT           = NULL,
    @p_exclude_article_id VARCHAR(26)   = NULL,
    @p_page               INT           = 1,
    @p_page_size          INT           = 10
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
      AND (@p_is_spotlight IS NULL OR ar.IsSpotlight = @p_is_spotlight)
      AND (@p_has_cover IS NULL
           OR (@p_has_cover = 1 AND NULLIF(LTRIM(RTRIM(ar.PhotoUrl)), N'') IS NOT NULL)
           OR (@p_has_cover = 0 AND NULLIF(LTRIM(RTRIM(ar.PhotoUrl)), N'') IS NULL))
      AND (@p_exclude_article_id IS NULL OR @p_exclude_article_id = '' OR ar.ArticleId <> @p_exclude_article_id);

    -- Result Set 1: exact total count (preserved even when requested page is past the end)
    SELECT @v_total AS TotalCount;

    -- Result Set 2: lightweight article cards (no Body HTML)
    SELECT
        ar.ArticleId,
        ar.Title,
        ar.SubTitle,
        ar.Slug,
        ar.PhotoUrl,
        ar.PhotoCaption,
        ar.PhotoCredit,
        ar.ArticleCategoryId,
        c.[Name] AS CategoryName,
        ar.AuthorId,
        CONCAT(a.FirstName, N' ', a.LastName) AS AuthorName,
        a.Slug AS AuthorSlug,
        ar.[Status],
        ar.PublishedAt,
        ar.ReadMinutes,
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
      AND (@p_has_cover IS NULL
           OR (@p_has_cover = 1 AND NULLIF(LTRIM(RTRIM(ar.PhotoUrl)), N'') IS NOT NULL)
           OR (@p_has_cover = 0 AND NULLIF(LTRIM(RTRIM(ar.PhotoUrl)), N'') IS NULL))
      AND (@p_exclude_article_id IS NULL OR @p_exclude_article_id = '' OR ar.ArticleId <> @p_exclude_article_id)
    ORDER BY COALESCE(ar.PublishedAt, ar.CreatedAt) DESC, ar.ArticleId DESC
    OFFSET @v_offset ROWS
    FETCH NEXT @p_page_size ROWS ONLY;
END;
GO

-- ============================================================================
-- 3. UPDATE fn_get_article_by_id & fn_get_article_by_slug (add AuthorSlug & ReadMinutes)
-- ============================================================================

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
        a.Slug AS AuthorSlug,
        ar.[Status],
        ar.PublishedAt,
        ar.ReadMinutes,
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
        a.Slug AS AuthorSlug,
        ar.[Status],
        ar.PublishedAt,
        ar.ReadMinutes,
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
