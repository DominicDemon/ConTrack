-- Paper copies of a contract signed on paper: printed, to be returned by the customer, sent, returned (totals only, no history).
-- contract_printed_copies NULL = not tracked (contracts made before this script). Run after 027. Safe to run again.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO
IF COL_LENGTH('dbo.CONTRACT_DOCUMENTS', 'contract_printed_copies') IS NULL
    ALTER TABLE dbo.CONTRACT_DOCUMENTS ADD
        contract_printed_copies INT NULL,
        contract_expected_return_copies INT NULL,
        contract_sent_copies INT NOT NULL CONSTRAINT DF_ContractDocuments_SentCopies DEFAULT 0,
        contract_sent_date DATE NULL,
        contract_returned_copies INT NOT NULL CONSTRAINT DF_ContractDocuments_ReturnedCopies DEFAULT 0,
        contract_returned_date DATE NULL;
GO
