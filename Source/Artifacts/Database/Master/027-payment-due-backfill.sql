-- Contracts signed before due dates were calculated: installments counted from the signing date (due_anchor 1) get
-- anchor_date = the Vietnam day (UTC+7) of the signed version's sign date, and due_date = anchor_date + N calendar days.
-- Only updates rows that have no anchor date yet, of contracts signed by both sides. No new table or column. Safe to run again.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO
UPDATE m SET
    contract_payment_milestone_anchordate = s.sign_day,
    contract_payment_milestone_duedate = DATEADD(DAY, m.contract_payment_milestone_dueoffsetdays, s.sign_day),
    updated_at = SYSUTCDATETIME()
FROM dbo.CONTRACT_PAYMENT_MILESTONE m
JOIN dbo.CONTRACT_VERSION v ON v.contract_version_id = m.contract_version_id AND v.contract_document_id = m.contract_document_id
CROSS APPLY (SELECT CONVERT(date, DATEADD(HOUR, 7, v.contract_version_signdate)) AS sign_day) s
WHERE m.contract_payment_milestone_dueanchor = 1
  AND m.contract_payment_milestone_anchordate IS NULL
  AND v.contract_version_signdate IS NOT NULL
  -- The company signs first and already sets the sign date: only versions both sides signed count.
  AND ((EXISTS (SELECT 1 FROM dbo.CONTRACT_ELECTRONIC_SIGNATURE e WHERE e.contract_document_id = v.contract_document_id AND e.contract_version_id = v.contract_version_id
            AND e.contract_electronic_partytype = 1 AND e.contract_electronic_status = 1)
        AND EXISTS (SELECT 1 FROM dbo.CONTRACT_ELECTRONIC_SIGNATURE e WHERE e.contract_document_id = v.contract_document_id AND e.contract_version_id = v.contract_version_id
            AND e.contract_electronic_partytype = 2 AND e.contract_electronic_status = 1))
    OR EXISTS (SELECT 1 FROM dbo.CONTRACT_DOCUMENT_FILES f JOIN dbo.CONTRACT_SIGNED_EVIDENCE p ON p.contract_document_file_id = f.contract_document_file_id
            WHERE f.contract_document_id = v.contract_document_id AND f.contract_version_id = v.contract_version_id
              AND f.contract_document_file_role = 5 AND p.contract_signed_evidence_status = 2));
GO
