-- Paper copies (028): days Hành chính expects to get the copies back after sending them, and the papers sent with the
-- contract (JSON list: name, sent, expectedReturn, returned). NULL days = 7. Run after 028. Safe to run again.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO
IF COL_LENGTH('dbo.CONTRACT_DOCUMENTS', 'contract_return_days') IS NULL
    ALTER TABLE dbo.CONTRACT_DOCUMENTS ADD
        contract_return_days INT NULL,
        contract_paper_items NVARCHAR(MAX) NULL;
GO
