-- 035: BAN GIAM DOC XEM, PHAN CONG, XU LY VA XOA TICKET CUA KHACH. Chay sau 005 va 031 (sqlcmd -I -f 65001). Chay lai nhieu lan khong sao.
-- Them quyen ticket.oversee va gan cho INTERNAL_ADMIN. Khong them bang, khong them cot, khong sua ticket nao.
-- Khong gan ticket.handle / ticket.manage.all: hai quyen do chi danh cho phong ban (moi phong chi thay ticket cua minh).
-- Chay lai 005 se go quyen nay, khi do chay lai file nay.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @now DATETIME2 = SYSUTCDATETIME();

INSERT INTO SYSTEM_PERMISSION (system_permission_group_id, system_permission_code, system_permission_name, created_at)
SELECT g.system_permission_group_id, 'ticket.oversee', N'Xem và xóa mọi ticket của khách hàng', @now
FROM SYSTEM_PERMISSION_GROUP g
WHERE g.system_permission_group_code = 'INTERNAL_PAGES'
  AND NOT EXISTS (SELECT 1 FROM SYSTEM_PERMISSION p WHERE p.system_permission_code = 'ticket.oversee');

INSERT INTO SYSTEM_ROLE_PERMISSION (system_role_id, system_permission_id, created_at)
SELECT r.system_role_id, p.system_permission_id, @now
FROM SYSTEM_ROLE r
JOIN SYSTEM_PERMISSION p ON p.system_permission_code = 'ticket.oversee'
WHERE r.system_role_code = 'INTERNAL_ADMIN'
  AND NOT EXISTS (SELECT 1 FROM SYSTEM_ROLE_PERMISSION x
                  WHERE x.system_role_id = r.system_role_id AND x.system_permission_id = p.system_permission_id);

SELECT r.system_role_code AS role_code, p.system_permission_code AS permission_code
FROM SYSTEM_ROLE r
JOIN SYSTEM_ROLE_PERMISSION rp ON rp.system_role_id = r.system_role_id
JOIN SYSTEM_PERMISSION p ON p.system_permission_id = rp.system_permission_id
WHERE p.system_permission_code = 'ticket.oversee';
