/*
   Retires the standalone quotation tables. Quotations are now Excel documents
   stored in CONTRACT_DOCUMENTS / CONTRACT_VERSIONS / FILE_STORAGE and reviewed
   through the shared contract review/comment tables.
   Safe to run repeatedly. It removes only the six tables introduced by the
   retired quotation workflow; legacy tbl_Quotation tables are untouched.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.QuotationRecord', 'U') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_QuotationRecord_QuotationVersion_CurrentVersionId')
    ALTER TABLE dbo.QuotationRecord DROP CONSTRAINT FK_QuotationRecord_QuotationVersion_CurrentVersionId;

IF OBJECT_ID('dbo.QuotationContractOrigin', 'U') IS NOT NULL DROP TABLE dbo.QuotationContractOrigin;
IF OBJECT_ID('dbo.QuotationCustomerResponse', 'U') IS NOT NULL DROP TABLE dbo.QuotationCustomerResponse;
IF OBJECT_ID('dbo.QuotationAccessLink', 'U') IS NOT NULL DROP TABLE dbo.QuotationAccessLink;
IF OBJECT_ID('dbo.QuotationItemSnapshot', 'U') IS NOT NULL DROP TABLE dbo.QuotationItemSnapshot;
IF OBJECT_ID('dbo.QuotationVersion', 'U') IS NOT NULL DROP TABLE dbo.QuotationVersion;
IF OBJECT_ID('dbo.QuotationRecord', 'U') IS NOT NULL DROP TABLE dbo.QuotationRecord;

COMMIT TRANSACTION;
