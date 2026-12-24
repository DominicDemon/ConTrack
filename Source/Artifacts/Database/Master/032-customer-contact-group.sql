/*
  032 - Người liên hệ và loại khách Tổng công ty.
  - CUSTOMER là tài khoản của người liên hệ (đăng nhập cổng khách hàng, nhận link xem và OTP).
  - customer_party_type: PERSON (cá nhân), BUSINESS (doanh nghiệp), GROUP (tổng công ty; các công ty con là CUSTOMER_BUSINESS).
  - customer_group_name: tên tổng công ty. customer_contact_title: chức vụ người liên hệ.
  Chạy lại nhiều lần không sao.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH('dbo.CUSTOMER', 'customer_party_type') IS NULL
    ALTER TABLE dbo.CUSTOMER ADD customer_party_type varchar(20) NULL;
IF COL_LENGTH('dbo.CUSTOMER', 'customer_group_name') IS NULL
    ALTER TABLE dbo.CUSTOMER ADD customer_group_name nvarchar(500) NULL;
IF COL_LENGTH('dbo.CUSTOMER', 'customer_contact_title') IS NULL
    ALTER TABLE dbo.CUSTOMER ADD customer_contact_title nvarchar(200) NULL;

COMMIT TRANSACTION;
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_CUSTOMER_PARTY_TYPE')
    ALTER TABLE dbo.CUSTOMER ADD CONSTRAINT CK_CUSTOMER_PARTY_TYPE CHECK (customer_party_type IS NULL OR customer_party_type IN ('PERSON', 'BUSINESS', 'GROUP'));
GO

-- Khách cũ: có pháp nhân là doanh nghiệp, không có là cá nhân.
UPDATE c SET customer_party_type = CASE WHEN EXISTS (SELECT 1 FROM dbo.CUSTOMER_BUSINESS b WHERE b.customer_id = c.customer_id) THEN 'BUSINESS' ELSE 'PERSON' END
FROM dbo.CUSTOMER c WHERE c.customer_party_type IS NULL;
GO
