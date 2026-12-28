-- Ties a public pitch to the magazine account that sent it.
-- Pitched rows wait for the desk. Kept rows stay as history and are not published.

USE MagizineDB;
GO
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

IF COL_LENGTH('dbo.Tbl_RequestArticle', 'ReaderId') IS NULL
BEGIN
    ALTER TABLE dbo.Tbl_RequestArticle ADD ReaderId VARCHAR(26) NULL;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_RequestArticle_Reader'
)
BEGIN
    ALTER TABLE dbo.Tbl_RequestArticle
        ADD CONSTRAINT FK_RequestArticle_Reader
        FOREIGN KEY (ReaderId) REFERENCES dbo.Tbl_Reader(ReaderId);
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_Tbl_RequestArticle_ReaderId'
      AND object_id = OBJECT_ID('dbo.Tbl_RequestArticle')
)
BEGIN
    CREATE NONCLUSTERED INDEX IX_Tbl_RequestArticle_ReaderId
        ON dbo.Tbl_RequestArticle(ReaderId);
END
GO

-- Older pitches were filed under Letters Desk, with the sender in the subtitle.
UPDATE requestArticle
SET
    ReaderId = reader.ReaderId,
    Status = N'Pitched'
FROM dbo.Tbl_RequestArticle AS requestArticle
INNER JOIN dbo.Tbl_Author AS author
    ON author.AuthorId = requestArticle.AuthorId
   AND author.Slug = N'letters-desk'
INNER JOIN dbo.Tbl_Reader AS reader
    ON reader.IsDeleted = 0
   AND reader.Email = LOWER(LTRIM(RTRIM(
        SUBSTRING(
            requestArticle.SubTitle,
            NULLIF(CHARINDEX(N'·', requestArticle.SubTitle), 0) + 1,
            200))))
WHERE requestArticle.IsDeleted = 0
  AND requestArticle.ReaderId IS NULL
  AND requestArticle.Status = N'Submitted'
  AND requestArticle.SubTitle LIKE N'%·%';
GO
