-- Upgrade existing MASTER databases for configurable quotation tables.
-- Safe to rerun; existing quotation data is preserved.
SET NOCOUNT ON;

IF OBJECT_ID('dbo.QuotationVersion', 'U') IS NULL
    THROW 51000, 'QuotationVersion is missing. Apply 026-quotation-workflow.sql first.', 1;

IF OBJECT_ID('dbo.QuotationItemSnapshot', 'U') IS NULL
    THROW 51000, 'QuotationItemSnapshot is missing. Apply 026-quotation-workflow.sql first.', 1;

IF COL_LENGTH('dbo.QuotationVersion', 'TableColumnsJson') IS NULL
    ALTER TABLE dbo.QuotationVersion ADD TableColumnsJson NVARCHAR(MAX) NULL;

IF COL_LENGTH('dbo.QuotationItemSnapshot', 'ProductCode') IS NULL
    ALTER TABLE dbo.QuotationItemSnapshot ADD ProductCode NVARCHAR(50) NULL;

IF COL_LENGTH('dbo.QuotationItemSnapshot', 'GroupName') IS NULL
    ALTER TABLE dbo.QuotationItemSnapshot ADD GroupName NVARCHAR(200) NULL;

IF COL_LENGTH('dbo.QuotationItemSnapshot', 'ColumnValuesJson') IS NULL
    ALTER TABLE dbo.QuotationItemSnapshot ADD ColumnValuesJson NVARCHAR(MAX) NULL;
