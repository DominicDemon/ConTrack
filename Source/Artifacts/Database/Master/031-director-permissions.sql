-- 031: BAN GIAM DOC CO THEM QUYEN CUA HANH CHINH. Chay sau 005 va 016 (sqlcmd -I -f 65001). Chay lai nhieu lan khong sao.
-- Giam doc (INTERNAL_ADMIN) xem, nop va xac nhan ban ky giay; xem, tai len va xac nhan hop dong giay scan, tim hop dong;
-- quan ly mau va loai van ban; xem lich su thao tac hop dong; quan ly san pham; xem moi ho so nhap.
-- Khong gan:
--   legal.manage   : code coi nguoi co quyen nay la Hanh chinh va doi sang menu Hanh chinh (mat Nhan vien, Phong ban).
--   contract.check : hop dong gia han Giam doc tao se khong con di luong "Sep tu soan, tu gui".
--   draft.write    : hop dong Giam doc tao se bi coi nhu Sale soan, phai trinh Hanh chinh duyet.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @now DATETIME2 = SYSUTCDATETIME();

INSERT INTO SYSTEM_ROLE_PERMISSION (system_role_id, system_permission_id, created_at)
SELECT r.system_role_id, p.system_permission_id, @now
FROM SYSTEM_ROLE r
JOIN SYSTEM_PERMISSION p ON p.system_permission_code IN (
    'contract.read',
    'contract.signed_evidence.view', 'contract.signed_evidence.upload', 'contract.signed_evidence.review',
    'contract.scanned.view', 'contract.scanned.upload', 'contract.scanned.confirm',
    'template.read', 'template.manage',
    'audit.contract',
    'product.read', 'product.manage',
    'draft.manage.all')
WHERE r.system_role_code = 'INTERNAL_ADMIN'
  AND NOT EXISTS (SELECT 1 FROM SYSTEM_ROLE_PERMISSION x
                  WHERE x.system_role_id = r.system_role_id AND x.system_permission_id = p.system_permission_id);

SELECT r.system_role_code AS role_code, p.system_permission_code AS permission_code
FROM SYSTEM_ROLE r
JOIN SYSTEM_ROLE_PERMISSION rp ON rp.system_role_id = r.system_role_id
JOIN SYSTEM_PERMISSION p ON p.system_permission_id = rp.system_permission_id
WHERE r.system_role_code = 'INTERNAL_ADMIN'
ORDER BY p.system_permission_code;
