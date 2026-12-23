/*
  033 - Bên A đầy đủ như khối thông tin trong hợp đồng: chức vụ người đại diện, fax, tài khoản số, tại ngân hàng.
  Thêm 4 cột (đều cho phép trống) vào CUSTOMER_BUSINESS. Chạy lại nhiều lần không sao.
  sqlcmd -S localhost -d ContractManagement_Master -E -C -I -b -f 65001 -i 033-customer-business-bank-details.sql
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH('dbo.CUSTOMER_BUSINESS', 'customer_business_representative_title') IS NULL
    ALTER TABLE dbo.CUSTOMER_BUSINESS ADD customer_business_representative_title nvarchar(200) NULL;
IF COL_LENGTH('dbo.CUSTOMER_BUSINESS', 'customer_business_fax') IS NULL
    ALTER TABLE dbo.CUSTOMER_BUSINESS ADD customer_business_fax nvarchar(50) NULL;
IF COL_LENGTH('dbo.CUSTOMER_BUSINESS', 'customer_business_bank_account_number') IS NULL
    ALTER TABLE dbo.CUSTOMER_BUSINESS ADD customer_business_bank_account_number nvarchar(50) NULL;
IF COL_LENGTH('dbo.CUSTOMER_BUSINESS', 'customer_business_bank_name') IS NULL
    ALTER TABLE dbo.CUSTOMER_BUSINESS ADD customer_business_bank_name nvarchar(500) NULL;

COMMIT TRANSACTION;
