-- 025: BO PHONG KE TOAN - TAI CHINH (KTTC). Chay sau 005/015; chay lai nhieu lan khong sao.
-- He thong khong con nghiep vu ke toan: xoa phong KTTC, hai vai tro INTERNAL_FINANCE / INTERNAL_FINANCE_MANAGER,
-- hai quyen chi ke toan co (finance.manage, payment.approve) va cac tai khoan ke toan.
-- Ticket ho tro cua phong Ke toan chuyen sang phong Hanh chinh - Phap che (HCNS); tin nhan va lich su ticket giu nguyen
-- de con dau vet (giong AUDIT_LOG). Theo doi thu tien (ghi nhan thanh toan, bao cao thu tien) khong thuoc phan nay, giu nguyen.

SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @finance BIGINT = (SELECT department_id FROM DEPARTMENT WHERE department_code = 'KTTC');
DECLARE @office BIGINT = (SELECT department_id FROM DEPARTMENT WHERE department_code = 'HCNS');
DECLARE @accountants TABLE (employee_id BIGINT PRIMARY KEY);
INSERT INTO @accountants
SELECT DISTINCT e.employee_id FROM EMPLOYEE e
WHERE e.employee_username IN ('test.accountant', 'head.accountant')
   OR e.employee_id IN (SELECT employee_id FROM EMPLOYEE_DEPARTMENT WHERE department_id = @finance)
   OR e.employee_id IN (SELECT er.employee_id FROM EMPLOYEE_ROLE er JOIN SYSTEM_ROLE r ON r.system_role_id = er.system_role_id
                        WHERE r.system_role_code IN ('INTERNAL_FINANCE', 'INTERNAL_FINANCE_MANAGER'));

-- Tickets of the accounting department go to Hành chính - Pháp chế.
IF @finance IS NOT NULL AND @office IS NOT NULL
    UPDATE TICKET_SUPPORT SET department_id = @office WHERE department_id = @finance;
DELETE FROM TICKET_SUPPORT_EMPLOYEE WHERE employee_id IN (SELECT employee_id FROM @accountants);

-- The accounts themselves.
DELETE FROM EMPLOYEE_ROLE WHERE employee_id IN (SELECT employee_id FROM @accountants);
DELETE FROM EMPLOYEE_DEPARTMENT WHERE employee_id IN (SELECT employee_id FROM @accountants);
UPDATE DEPARTMENT SET department_manager_employee_id = NULL WHERE department_manager_employee_id IN (SELECT employee_id FROM @accountants);
DELETE FROM EMPLOYEE WHERE employee_id IN (SELECT employee_id FROM @accountants);

-- The accounting roles and the permissions only they had.
DELETE rp FROM SYSTEM_ROLE_PERMISSION rp JOIN SYSTEM_ROLE r ON r.system_role_id = rp.system_role_id
WHERE r.system_role_code IN ('INTERNAL_FINANCE', 'INTERNAL_FINANCE_MANAGER');
DELETE rp FROM SYSTEM_ROLE_PERMISSION rp JOIN SYSTEM_PERMISSION p ON p.system_permission_id = rp.system_permission_id
WHERE p.system_permission_code IN ('finance.manage', 'payment.approve');
UPDATE DEPARTMENT SET department_staff_role_id = NULL, department_manager_role_id = NULL WHERE department_id = @finance;
DELETE FROM EMPLOYEE_ROLE WHERE system_role_id IN (SELECT system_role_id FROM SYSTEM_ROLE WHERE system_role_code IN ('INTERNAL_FINANCE', 'INTERNAL_FINANCE_MANAGER'));
DELETE FROM SYSTEM_ROLE WHERE system_role_code IN ('INTERNAL_FINANCE', 'INTERNAL_FINANCE_MANAGER');
DELETE FROM SYSTEM_PERMISSION WHERE system_permission_code IN ('finance.manage', 'payment.approve');

-- The department.
IF @finance IS NOT NULL
BEGIN
    DELETE FROM EMPLOYEE_DEPARTMENT WHERE department_id = @finance;
    DELETE FROM DEPARTMENT WHERE department_id = @finance;
END

COMMIT TRANSACTION;
