-- Unassigned quotation drafts have no customer until Sales is ready to send them.
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF OBJECT_ID('dbo.DOCUMENT_CATEGORY', 'U') IS NULL
    THROW 50001, 'Run 020-document-categories.sql before this quotation migration.', 1;

IF EXISTS (SELECT 1 FROM dbo.DOCUMENT_CATEGORY
    WHERE document_category_id = 99 AND document_category_name <> N'Báo giá Excel nội bộ')
    THROW 50002, 'Document category ID 99 is already in use.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.DOCUMENT_CATEGORY WHERE document_category_id = 99)
BEGIN
    SET IDENTITY_INSERT dbo.DOCUMENT_CATEGORY ON;
    INSERT dbo.DOCUMENT_CATEGORY (
        document_category_id, document_category_name, is_active, effective_label, effective_required,
        expire_shown, expire_label, expire_required, items_label, items_required, item_prices,
        amount_required, milestones, milestones_required, parent_milestone
    )
    VALUES (99, N'Báo giá Excel nội bộ', 0, N'', 0, 0, N'', 0, N'', 0, 0, 0, 0, 0, 0);
    SET IDENTITY_INSERT dbo.DOCUMENT_CATEGORY OFF;
END;
ELSE
    UPDATE dbo.DOCUMENT_CATEGORY SET is_active = 0 WHERE document_category_id = 99;

IF COL_LENGTH('dbo.CONTRACT_DOCUMENTS', 'customer_id') IS NOT NULL
   AND EXISTS (
       SELECT 1
       FROM sys.columns
       WHERE object_id = OBJECT_ID('dbo.CONTRACT_DOCUMENTS')
         AND name = 'customer_id'
         AND is_nullable = 0
   )
    ALTER TABLE dbo.CONTRACT_DOCUMENTS ALTER COLUMN customer_id BIGINT NULL;

COMMIT TRANSACTION;
