/*
  034 - Khách cá nhân tách người liên hệ khỏi người đứng tên hợp đồng (Bên A), như doanh nghiệp.
  Tài khoản khách hàng (tên, SĐT đăng nhập, email) là người liên hệ: nhận link xem và OTP, không ghi vào hợp đồng.
  Các cột mới là người đứng tên Bên A. Địa chỉ và mã số thuế cá nhân dùng lại customer_address, customer_personal_tax_identifier.
  Khách cũ để trống các cột mới: người liên hệ cũng là người đứng tên. Chạy lại nhiều lần không sao.
  sqlcmd -S localhost -d ContractManagement_Master -E -C -I -b -f 65001 -i 034-customer-person-holder.sql
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH('dbo.CUSTOMER', 'customer_holder_name') IS NULL
    ALTER TABLE dbo.CUSTOMER ADD customer_holder_name nvarchar(200) NULL;
IF COL_LENGTH('dbo.CUSTOMER', 'customer_holder_phone') IS NULL
    ALTER TABLE dbo.CUSTOMER ADD customer_holder_phone varchar(20) NULL;
IF COL_LENGTH('dbo.CUSTOMER', 'customer_holder_email') IS NULL
    ALTER TABLE dbo.CUSTOMER ADD customer_holder_email nvarchar(255) NULL;
IF COL_LENGTH('dbo.CUSTOMER', 'customer_holder_bank_account_number') IS NULL
    ALTER TABLE dbo.CUSTOMER ADD customer_holder_bank_account_number nvarchar(50) NULL;
IF COL_LENGTH('dbo.CUSTOMER', 'customer_holder_bank_name') IS NULL
    ALTER TABLE dbo.CUSTOMER ADD customer_holder_bank_name nvarchar(500) NULL;

COMMIT TRANSACTION;
