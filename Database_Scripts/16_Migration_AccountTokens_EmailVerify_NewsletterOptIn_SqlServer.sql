-- ============================================================================
-- MIGRATION 16: ACCOUNT TOKENS, READER EMAIL VERIFICATION & NEWSLETTER OPT-IN
--               (Wave 3: B16 & B17)
-- Target Engine: Microsoft SQL Server 2017+ / Azure SQL Database
-- Safe to run multiple times (Idempotent)
-- ============================================================================

USE MagizineDB;
GO
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

-- ============================================================================
-- 1. ADD EmailVerifiedAt TO dbo.Tbl_Reader + BACKFILL EXISTING READERS
-- ============================================================================

IF COL_LENGTH('dbo.Tbl_Reader', 'EmailVerifiedAt') IS NULL
BEGIN
    ALTER TABLE dbo.Tbl_Reader
        ADD EmailVerifiedAt DATETIMEOFFSET NULL;
    PRINT 'Added EmailVerifiedAt column to dbo.Tbl_Reader.';
END;
GO

UPDATE dbo.Tbl_Reader
SET EmailVerifiedAt = CreatedAt
WHERE EmailVerifiedAt IS NULL;
GO

-- ============================================================================
-- 2. CREATE dbo.Tbl_AccountToken (VerifyEmail & ResetPassword One-Time Tokens)
-- ============================================================================

IF OBJECT_ID('dbo.Tbl_AccountToken', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Tbl_AccountToken (
        AccountTokenId VARCHAR(26)    NOT NULL PRIMARY KEY,
        AccountType    NVARCHAR(10)   NOT NULL, -- Reader or Admin
        AccountId      VARCHAR(26)    NOT NULL,
        Purpose        NVARCHAR(20)   NOT NULL, -- VerifyEmail or ResetPassword
        TokenHash      NVARCHAR(128)  NOT NULL,
        ExpiresAt      DATETIMEOFFSET NOT NULL,
        UsedAt         DATETIMEOFFSET NULL,
        CreatedAt      DATETIMEOFFSET NOT NULL CONSTRAINT DF_AccountToken_CreatedAt DEFAULT SYSDATETIMEOFFSET()
    );

    CREATE UNIQUE NONCLUSTERED INDEX UX_Tbl_AccountToken_TokenHash
        ON dbo.Tbl_AccountToken (TokenHash);

    CREATE NONCLUSTERED INDEX IX_Tbl_AccountToken_Account_Purpose
        ON dbo.Tbl_AccountToken (AccountType, AccountId, Purpose, CreatedAt DESC);

    PRINT 'Created dbo.Tbl_AccountToken.';
END;
GO

-- ============================================================================
-- 3. ADD DOUBLE OPT-IN COLUMNS TO dbo.Tbl_Newsletter + BACKFILL ACTIVE ROWS
-- ============================================================================

IF COL_LENGTH('dbo.Tbl_Newsletter', 'ConfirmedAt') IS NULL
BEGIN
    ALTER TABLE dbo.Tbl_Newsletter
        ADD ConfirmedAt DATETIMEOFFSET NULL;
    PRINT 'Added ConfirmedAt column to dbo.Tbl_Newsletter.';
END;
GO

IF COL_LENGTH('dbo.Tbl_Newsletter', 'ConfirmTokenHash') IS NULL
BEGIN
    ALTER TABLE dbo.Tbl_Newsletter
        ADD ConfirmTokenHash NVARCHAR(128) NULL;
    PRINT 'Added ConfirmTokenHash column to dbo.Tbl_Newsletter.';
END;
GO

IF COL_LENGTH('dbo.Tbl_Newsletter', 'UnsubscribeTokenHash') IS NULL
BEGIN
    ALTER TABLE dbo.Tbl_Newsletter
        ADD UnsubscribeTokenHash NVARCHAR(128) NULL;
    PRINT 'Added UnsubscribeTokenHash column to dbo.Tbl_Newsletter.';
END;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'UX_Tbl_Newsletter_ConfirmTokenHash'
      AND object_id = OBJECT_ID('dbo.Tbl_Newsletter')
)
BEGIN
    CREATE UNIQUE NONCLUSTERED INDEX UX_Tbl_Newsletter_ConfirmTokenHash
        ON dbo.Tbl_Newsletter (ConfirmTokenHash)
        WHERE ConfirmTokenHash IS NOT NULL AND IsDeleted = 0;
END;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'UX_Tbl_Newsletter_UnsubscribeTokenHash'
      AND object_id = OBJECT_ID('dbo.Tbl_Newsletter')
)
BEGIN
    CREATE UNIQUE NONCLUSTERED INDEX UX_Tbl_Newsletter_UnsubscribeTokenHash
        ON dbo.Tbl_Newsletter (UnsubscribeTokenHash)
        WHERE UnsubscribeTokenHash IS NOT NULL AND IsDeleted = 0;
END;
GO

UPDATE dbo.Tbl_Newsletter
SET ConfirmedAt = SubscribedAt
WHERE IsActive = 1
  AND ConfirmedAt IS NULL;
GO
