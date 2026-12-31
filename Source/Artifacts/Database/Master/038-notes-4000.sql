/*
  038 - Mọi ghi chú, lý do, lời nhắn dài tối đa 4000 ký tự (trước đây 500, 1000 hoặc 2000 tùy chỗ).
  Chỉ nới cột, không đổi dữ liệu đang có. Chạy lại nhiều lần không sao. Chạy TRƯỚC khi chạy backend bản mới.
  sqlcmd -S localhost -d ContractManagement_Master -E -C -I -b -f 65001 -i 038-notes-4000.sql

  COL_LENGTH tính bằng byte: 4000 ký tự = 8000, còn MAX = -1.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- Lịch sử ticket
IF COL_LENGTH(N'dbo.TICKET_HISTORY', N'notes') BETWEEN 1 AND 7999
    ALTER TABLE dbo.TICKET_HISTORY ALTER COLUMN notes NVARCHAR(4000) NULL;

-- Duyệt bản chốt: ghi chú duyệt / lý do từ chối
IF COL_LENGTH(N'dbo.CONTRACT_APPROVAL_REQUEST', N'contract_approval_request_decisioncomment') BETWEEN 1 AND 7999
    ALTER TABLE dbo.CONTRACT_APPROVAL_REQUEST ALTER COLUMN contract_approval_request_decisioncomment NVARCHAR(4000) NULL;

-- Gửi khách xem: lời nhắn cho khách và ghi chú sau phản hồi
IF COL_LENGTH(N'dbo.CONTRACT_REVIEW_REQUEST', N'contract_review_request_message') BETWEEN 1 AND 7999
    ALTER TABLE dbo.CONTRACT_REVIEW_REQUEST ALTER COLUMN contract_review_request_message NVARCHAR(4000) NULL;
IF COL_LENGTH(N'dbo.CONTRACT_REVIEW_REQUEST', N'contract_review_request_followup_note') BETWEEN 1 AND 7999
    ALTER TABLE dbo.CONTRACT_REVIEW_REQUEST ALTER COLUMN contract_review_request_followup_note NVARCHAR(4000) NULL;

-- Ghi chú thay đổi của phiên bản: MAX vì backend thêm tiền tố [WORKING] vào trước ghi chú 4000 ký tự
IF COL_LENGTH(N'dbo.CONTRACT_VERSION', N'contract_version_changenote') <> -1
    ALTER TABLE dbo.CONTRACT_VERSION ALTER COLUMN contract_version_changenote NVARCHAR(MAX) NULL;

-- Kho giấy tờ của khách
IF COL_LENGTH(N'dbo.CUSTOMER_VAULT_FILE', N'customer_vault_file_note') BETWEEN 1 AND 7999
    ALTER TABLE dbo.CUSTOMER_VAULT_FILE ALTER COLUMN customer_vault_file_note NVARCHAR(4000) NULL;

-- Lý do thay bản ký
IF COL_LENGTH(N'dbo.CONTRACT_SIGNED_EVIDENCE', N'contract_signed_evidence_supersedereason') BETWEEN 1 AND 7999
    ALTER TABLE dbo.CONTRACT_SIGNED_EVIDENCE ALTER COLUMN contract_signed_evidence_supersedereason NVARCHAR(4000) NULL;

-- Ghi chú của hợp đồng giấy cũ
IF COL_LENGTH(N'dbo.CONTRACTS', N'contract_description') BETWEEN 1 AND 7999
    ALTER TABLE dbo.CONTRACTS ALTER COLUMN contract_description NVARCHAR(4000) NULL;

COMMIT TRANSACTION;

-- Kết quả mong đợi: 8 dòng, max_length = 4000, riêng contract_version_changenote = -1 (MAX)
SELECT TABLE_NAME, COLUMN_NAME, CHARACTER_MAXIMUM_LENGTH AS max_length
FROM INFORMATION_SCHEMA.COLUMNS
WHERE TABLE_SCHEMA = N'dbo' AND (
       (TABLE_NAME = N'TICKET_HISTORY' AND COLUMN_NAME = N'notes')
    OR (TABLE_NAME = N'CONTRACTS' AND COLUMN_NAME = N'contract_description')
    OR COLUMN_NAME IN (N'contract_approval_request_decisioncomment', N'contract_review_request_message',
        N'contract_review_request_followup_note', N'contract_version_changenote', N'customer_vault_file_note',
        N'contract_signed_evidence_supersedereason'))
ORDER BY TABLE_NAME, COLUMN_NAME;
