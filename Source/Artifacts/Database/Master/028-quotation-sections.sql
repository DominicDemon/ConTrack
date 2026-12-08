-- Add independent titled tables and per-table column layouts to quotation versions.
-- Safe to rerun; existing quotations and items are preserved.
SET NOCOUNT ON;

IF OBJECT_ID('dbo.QuotationVersion', 'U') IS NULL
    THROW 51000, 'QuotationVersion is missing. Apply 026-quotation-workflow.sql first.', 1;

IF OBJECT_ID('dbo.QuotationItemSnapshot', 'U') IS NULL
    THROW 51000, 'QuotationItemSnapshot is missing. Apply 026-quotation-workflow.sql first.', 1;

IF COL_LENGTH('dbo.QuotationVersion', 'SectionsJson') IS NULL
    ALTER TABLE dbo.QuotationVersion ADD SectionsJson NVARCHAR(MAX) NULL;

IF COL_LENGTH('dbo.QuotationItemSnapshot', 'SectionKey') IS NULL
    ALTER TABLE dbo.QuotationItemSnapshot ADD SectionKey NVARCHAR(36) NULL;
