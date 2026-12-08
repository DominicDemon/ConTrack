-- Single shared quotation workflow for the Internal application.
-- Run after 024-scan-labels.sql; safe to rerun.
SET NOCOUNT ON;
DECLARE @now DATETIME2 = SYSUTCDATETIME();

IF NOT EXISTS (SELECT 1 FROM SYSTEM_PERMISSION WHERE system_permission_code = 'quotation.manage')
BEGIN
    INSERT INTO SYSTEM_PERMISSION_GROUP (system_permission_group_code, system_permission_group_name, system_permission_group_description)
    SELECT 'QUOTATIONS', N'Báo giá', N'Tạo, gửi và theo dõi báo giá khách hàng'
    WHERE NOT EXISTS (SELECT 1 FROM SYSTEM_PERMISSION_GROUP WHERE system_permission_group_code = 'QUOTATIONS');

    INSERT INTO SYSTEM_PERMISSION (system_permission_group_id, system_permission_code, system_permission_name, created_at)
    SELECT system_permission_group_id, 'quotation.manage', N'Quản lý báo giá', @now
    FROM SYSTEM_PERMISSION_GROUP WHERE system_permission_group_code = 'QUOTATIONS';
END;

INSERT INTO SYSTEM_ROLE_PERMISSION (system_role_id, system_permission_id, created_at)
SELECT r.system_role_id, p.system_permission_id, @now
FROM SYSTEM_ROLE r CROSS JOIN SYSTEM_PERMISSION p
WHERE r.system_role_code IN ('INTERNAL_SALE', 'INTERNAL_SALE_MANAGER', 'INTERNAL_ADMIN')
  AND p.system_permission_code = 'quotation.manage'
  AND NOT EXISTS (SELECT 1 FROM SYSTEM_ROLE_PERMISSION rp WHERE rp.system_role_id = r.system_role_id AND rp.system_permission_id = p.system_permission_id);

IF OBJECT_ID('dbo.QuotationRecord', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.QuotationRecord (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_QuotationRecord PRIMARY KEY,
        CustomerId BIGINT NOT NULL,
        Number VARCHAR(50) NOT NULL,
        CreatedByEmployeeId BIGINT NOT NULL,
        CreatedAtUtc DATETIME2 NOT NULL,
        UpdatedAtUtc DATETIME2 NOT NULL,
        CurrentVersionId INT NULL,
        CONSTRAINT CK_QuotationRecord_CustomerId CHECK (CustomerId > 0)
    );
    CREATE UNIQUE INDEX UX_QuotationRecord_Number ON dbo.QuotationRecord(Number);

    CREATE TABLE dbo.QuotationVersion (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_QuotationVersion PRIMARY KEY,
        QuotationId INT NOT NULL,
        VersionNumber INT NOT NULL,
        Title NVARCHAR(300) NOT NULL,
        Description NVARCHAR(4000) NULL,
        IssueDate DATE NOT NULL,
        ExpirationDate DATE NOT NULL,
        CurrencyCode VARCHAR(3) NOT NULL CONSTRAINT DF_QuotationVersion_Currency DEFAULT 'VND',
        TableColumnsJson NVARCHAR(MAX) NULL,
        SectionsJson NVARCHAR(MAX) NULL,
        Subtotal DECIMAL(18,2) NOT NULL,
        DiscountAmount DECIMAL(18,2) NOT NULL,
        TaxAmount DECIMAL(18,2) NOT NULL,
        GrandTotal DECIMAL(18,2) NOT NULL,
        TermsAndConditions NVARCHAR(4000) NULL,
        InternalNotes NVARCHAR(4000) NULL,
        Status VARCHAR(20) NOT NULL CONSTRAINT DF_QuotationVersion_Status DEFAULT 'Draft',
        CreatedAtUtc DATETIME2 NOT NULL,
        SentAtUtc DATETIME2 NULL,
        ViewedAtUtc DATETIME2 NULL,
        RowVersion ROWVERSION NOT NULL,
        CONSTRAINT FK_QuotationVersion_Quotation FOREIGN KEY (QuotationId) REFERENCES dbo.QuotationRecord(Id) ON DELETE CASCADE,
        CONSTRAINT CK_QuotationVersion_Status CHECK (Status IN ('Draft','Sent','Viewed','Accepted','Rejected','Expired')),
        CONSTRAINT CK_QuotationVersion_Amounts CHECK (Subtotal >= 0 AND DiscountAmount >= 0 AND TaxAmount >= 0 AND GrandTotal >= 0)
    );
    CREATE UNIQUE INDEX UX_QuotationVersion_Quotation_Version ON dbo.QuotationVersion(QuotationId, VersionNumber);
    ALTER TABLE dbo.QuotationRecord ADD CONSTRAINT FK_QuotationRecord_CurrentVersion FOREIGN KEY (CurrentVersionId) REFERENCES dbo.QuotationVersion(Id);

    CREATE TABLE dbo.QuotationItemSnapshot (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_QuotationItemSnapshot PRIMARY KEY,
        QuotationVersionId INT NOT NULL,
        ProductId BIGINT NULL,
        ServiceId BIGINT NULL,
        ProductCode NVARCHAR(50) NULL,
        SectionKey NVARCHAR(36) NULL,
        Name NVARCHAR(300) NOT NULL,
        GroupName NVARCHAR(200) NULL,
        Description NVARCHAR(2000) NULL,
        ColumnValuesJson NVARCHAR(MAX) NULL,
        Quantity DECIMAL(18,3) NOT NULL,
        Unit NVARCHAR(50) NULL,
        UnitPrice DECIMAL(18,2) NOT NULL,
        DiscountAmount DECIMAL(18,2) NOT NULL,
        TaxRate DECIMAL(9,4) NOT NULL,
        LineTotal DECIMAL(18,2) NOT NULL,
        CONSTRAINT FK_QuotationItemSnapshot_Version FOREIGN KEY (QuotationVersionId) REFERENCES dbo.QuotationVersion(Id) ON DELETE CASCADE,
        CONSTRAINT CK_QuotationItemSnapshot_Quantity CHECK (Quantity > 0)
    );
    CREATE INDEX IX_QuotationItemSnapshot_ProductId ON dbo.QuotationItemSnapshot(ProductId);
    CREATE INDEX IX_QuotationItemSnapshot_ServiceId ON dbo.QuotationItemSnapshot(ServiceId);

    CREATE TABLE dbo.QuotationAccessLink (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_QuotationAccessLink PRIMARY KEY,
        QuotationVersionId INT NOT NULL,
        TokenHash VARCHAR(64) NOT NULL,
        CreatedAtUtc DATETIME2 NOT NULL,
        ExpiresAtUtc DATETIME2 NOT NULL,
        RevokedAtUtc DATETIME2 NULL,
        DeliveryStatus VARCHAR(20) NOT NULL CONSTRAINT DF_QuotationAccessLink_Delivery DEFAULT 'Pending',
        DeliveryError NVARCHAR(1000) NULL,
        CONSTRAINT FK_QuotationAccessLink_Version FOREIGN KEY (QuotationVersionId) REFERENCES dbo.QuotationVersion(Id) ON DELETE CASCADE
    );
    CREATE UNIQUE INDEX UX_QuotationAccessLink_TokenHash ON dbo.QuotationAccessLink(TokenHash);

    CREATE TABLE dbo.QuotationCustomerResponse (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_QuotationCustomerResponse PRIMARY KEY,
        QuotationVersionId INT NOT NULL,
        Response VARCHAR(20) NOT NULL,
        Reason NVARCHAR(1000) NULL,
        RespondedAtUtc DATETIME2 NOT NULL,
        CONSTRAINT FK_QuotationCustomerResponse_Version FOREIGN KEY (QuotationVersionId) REFERENCES dbo.QuotationVersion(Id),
        CONSTRAINT CK_QuotationCustomerResponse_Response CHECK (Response IN ('Accepted','Rejected'))
    );
    CREATE UNIQUE INDEX UX_QuotationCustomerResponse_Version ON dbo.QuotationCustomerResponse(QuotationVersionId);

    CREATE TABLE dbo.QuotationContractOrigin (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_QuotationContractOrigin PRIMARY KEY,
        QuotationVersionId INT NOT NULL,
        ContractId BIGINT NOT NULL,
        CreatedAtUtc DATETIME2 NOT NULL,
        TermsSnapshot NVARCHAR(4000) NULL,
        CONSTRAINT FK_QuotationContractOrigin_Version FOREIGN KEY (QuotationVersionId) REFERENCES dbo.QuotationVersion(Id)
    );
    CREATE UNIQUE INDEX UX_QuotationContractOrigin_Version ON dbo.QuotationContractOrigin(QuotationVersionId);
    CREATE UNIQUE INDEX UX_QuotationContractOrigin_Contract ON dbo.QuotationContractOrigin(ContractId);
END;

-- Keep this script safe to rerun on databases where the quotation workflow
-- tables were created before configurable quotation columns were introduced.
IF OBJECT_ID('dbo.QuotationVersion', 'U') IS NOT NULL
   AND COL_LENGTH('dbo.QuotationVersion', 'TableColumnsJson') IS NULL
    ALTER TABLE dbo.QuotationVersion ADD TableColumnsJson NVARCHAR(MAX) NULL;

IF OBJECT_ID('dbo.QuotationItemSnapshot', 'U') IS NOT NULL
BEGIN
    IF COL_LENGTH('dbo.QuotationItemSnapshot', 'ProductCode') IS NULL
        ALTER TABLE dbo.QuotationItemSnapshot ADD ProductCode NVARCHAR(50) NULL;
    IF COL_LENGTH('dbo.QuotationItemSnapshot', 'GroupName') IS NULL
        ALTER TABLE dbo.QuotationItemSnapshot ADD GroupName NVARCHAR(200) NULL;
    IF COL_LENGTH('dbo.QuotationItemSnapshot', 'ColumnValuesJson') IS NULL
        ALTER TABLE dbo.QuotationItemSnapshot ADD ColumnValuesJson NVARCHAR(MAX) NULL;
END;
