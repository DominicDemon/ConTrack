-- 030: SO HOP DONG CO CHU D (Đ). Chay sau 026 (sqlcmd -I -f 65001). Chay lai nhieu lan khong sao.
-- Ma loai trong so hop dong cong ty doi sang ma tieng Viet: Hop dong HĐKT, Phu luc PLHĐ, Bien ban ban giao BBBG,
-- Bien lai BLTT, De nghi thanh toan ĐNTT, Cong van xu phat CVXP (VD: DTC-HĐKT-20261223-01).
-- So hop dong va ma loai chuyen sang nvarchar de giu chu Đ. So da cap giu nguyen (DTC-KD-...); bo dem moi loai dem tiep.
-- Ma loai da duoc doi tay tren man Loai van ban thi giu nguyen.
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON; -- needed by the filtered unique index
SET ANSI_NULLS ON;
GO
IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'CONTRACT_DOCUMENTS' AND COLUMN_NAME = 'contract_document_code' AND DATA_TYPE = 'varchar')
    ALTER TABLE dbo.CONTRACT_DOCUMENTS ALTER COLUMN contract_document_code nvarchar(50) NULL;
GO
IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'DOCUMENT_CATEGORY' AND COLUMN_NAME = 'number_code' AND DATA_TYPE = 'varchar')
BEGIN
    IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_DOCUMENT_CATEGORY_NUMBER_CODE' AND object_id = OBJECT_ID('dbo.DOCUMENT_CATEGORY'))
        DROP INDEX UQ_DOCUMENT_CATEGORY_NUMBER_CODE ON dbo.DOCUMENT_CATEGORY;
    ALTER TABLE dbo.DOCUMENT_CATEGORY ALTER COLUMN number_code nvarchar(10) NULL;
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_DOCUMENT_CATEGORY_NUMBER_CODE' AND object_id = OBJECT_ID('dbo.DOCUMENT_CATEGORY'))
    CREATE UNIQUE INDEX UQ_DOCUMENT_CATEGORY_NUMBER_CODE ON dbo.DOCUMENT_CATEGORY(number_code) WHERE number_code IS NOT NULL;
GO
-- Only the codes 026 put there; a code someone changed by hand stays.
UPDATE c SET number_code = v.new_code
FROM dbo.DOCUMENT_CATEGORY c
JOIN (VALUES (1, 'KD', N'HĐKT'), (2, 'PL', N'PLHĐ'), (3, 'BB', N'BBBG'), (4, 'BL', N'BLTT'), (5, 'DN', N'ĐNTT')) v(id, old_code, new_code)
    ON c.document_category_id = v.id AND c.number_code = v.old_code
WHERE NOT EXISTS (SELECT 1 FROM dbo.DOCUMENT_CATEGORY x WHERE x.number_code = v.new_code);
UPDATE dbo.DOCUMENT_CATEGORY SET number_code = N'CVXP'
WHERE number_code = 'CV' AND document_category_name = N'Công văn xử phạt hành chính'
  AND NOT EXISTS (SELECT 1 FROM dbo.DOCUMENT_CATEGORY x WHERE x.number_code = N'CVXP');
GO
-- 026's procedure, with Unicode codes (a varchar prefix would turn Đ into ?).
CREATE OR ALTER PROCEDURE dbo.AllocateFormattedContractNumber @owner bigint, @day date, @type int = 1
AS
BEGIN
    SET NOCOUNT ON;
    IF @@TRANCOUNT=0 THROW 50000,'Allocation requires transaction',1;
    DECLARE @year int=YEAR(@day), @prefix nvarchar(40), @n bigint, @code nvarchar(50);
    IF @owner=0
    BEGIN
        -- The company's own rule (if any) gives the company code and the date part; the type code comes from the document type.
        DECLARE @company nvarchar(16)=N'DTC', @includeDay bit=1, @typeCode nvarchar(10);
        SELECT @company=CompanyCode, @includeDay=IncludeDay FROM dbo.CONTRACT_NUMBER_RULE WITH (HOLDLOCK) WHERE owner_id=0;
        SELECT @typeCode=NULLIF(number_code,N'') FROM dbo.DOCUMENT_CATEGORY WHERE document_category_id=@type;
        SET @prefix=@company+N'-'+COALESCE(@typeCode,N'VB')+N'-'+LEFT(CONVERT(char(8),@day,112),CASE WHEN @includeDay=1 THEN 8 ELSE 6 END)+N'-';
    END
    ELSE
    BEGIN
        SELECT @prefix=CompanyCode+'-'+TypeCode+'-'+LEFT(CONVERT(char(8),@day,112),CASE WHEN IncludeDay=1 THEN 8 ELSE 6 END)+'-'
            FROM dbo.CONTRACT_NUMBER_RULE WITH (HOLDLOCK) WHERE owner_id=@owner;
        IF @prefix IS NULL THROW 50000,'Missing company rule',1;
    END
    WHILE 1=1
    BEGIN
        IF @owner=0
        BEGIN
            UPDATE dbo.CONTRACT_NUMBER_COUNTER WITH (UPDLOCK,HOLDLOCK)
              SET @n=last_number=last_number+1 WHERE contract_year=@year AND document_type=@type;
            IF @@ROWCOUNT=0
            BEGIN
                SET @n=1;
                INSERT dbo.CONTRACT_NUMBER_COUNTER (contract_year, document_type, last_number) VALUES (@year,@type,@n);
            END
        END
        ELSE
        BEGIN
            UPDATE dbo.BUSINESS_NUMBER_COUNTER WITH (UPDLOCK,HOLDLOCK)
              SET @n=last_number=last_number+1 WHERE owner_id=@owner AND contract_year=@year;
            IF @@ROWCOUNT=0
            BEGIN
                SET @n=1;
                INSERT dbo.BUSINESS_NUMBER_COUNTER VALUES (@owner,@year,@n);
            END
        END
        DECLARE @digits nvarchar(20)=CONVERT(nvarchar(20),@n);
        -- At least two digits for every owner: 01…09, then 10, 100…
        IF LEN(@digits)<2 SET @digits=N'0'+@digits;
        IF LEN(@prefix)+LEN(@digits)>50 THROW 50000,'Contract number too long',1;
        SET @code=@prefix+@digits;
        IF NOT EXISTS(SELECT 1 FROM dbo.CONTRACT_DOCUMENTS WHERE contract_document_code=@code) BREAK;
    END
    SELECT @code AS Value;
END;
GO
