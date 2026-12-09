-- Company contract numbers carry the document type: DTC-{type code}-{yyyyMMdd}-{n}, e.g. DTC-KD-20261209-01, DTC-PL-20261209-01.
-- Each type has its own counter per year. For the company and customer (Bên A) rules alike the number has at least two digits (01, 02… 10, 100).
-- Run after 018 and 020 (sqlcmd -f 65001). Safe to run again.
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON; -- needed by the filtered unique index
SET ANSI_NULLS ON;
GO
IF COL_LENGTH('dbo.DOCUMENT_CATEGORY','number_code') IS NULL
    ALTER TABLE dbo.DOCUMENT_CATEGORY ADD number_code varchar(10) NULL;
GO
UPDATE dbo.DOCUMENT_CATEGORY SET number_code = CASE document_category_id
    WHEN 1 THEN 'KD' WHEN 2 THEN 'PL' WHEN 3 THEN 'BB' WHEN 4 THEN 'BL' WHEN 5 THEN 'DN' END
    WHERE number_code IS NULL AND document_category_id BETWEEN 1 AND 5;
UPDATE dbo.DOCUMENT_CATEGORY SET number_code = 'CV'
    WHERE number_code IS NULL AND document_category_name = N'Công văn xử phạt hành chính'
      AND NOT EXISTS (SELECT 1 FROM dbo.DOCUMENT_CATEGORY WHERE number_code = 'CV');
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_DOCUMENT_CATEGORY_NUMBER_CODE' AND object_id = OBJECT_ID('dbo.DOCUMENT_CATEGORY'))
    CREATE UNIQUE INDEX UQ_DOCUMENT_CATEGORY_NUMBER_CODE ON dbo.DOCUMENT_CATEGORY(number_code) WHERE number_code IS NOT NULL;
GO
-- The company counter (008) counts per year and document type. Rows already there are the old shared
-- counter (DTC-yyyyMMdd-n): they stay as document_type 0, so every type starts again at 01.
IF COL_LENGTH('dbo.CONTRACT_NUMBER_COUNTER','document_type') IS NULL
    ALTER TABLE dbo.CONTRACT_NUMBER_COUNTER ADD document_type int NOT NULL CONSTRAINT DF_CONTRACT_NUMBER_COUNTER_TYPE DEFAULT 0;
GO
IF NOT EXISTS (SELECT 1 FROM sys.key_constraints k JOIN sys.index_columns ic ON ic.object_id = k.parent_object_id AND ic.index_id = k.unique_index_id
        JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        WHERE k.parent_object_id = OBJECT_ID('dbo.CONTRACT_NUMBER_COUNTER') AND k.type = 'PK' AND c.name = 'document_type')
BEGIN
    DECLARE @pk sysname = (SELECT name FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID('dbo.CONTRACT_NUMBER_COUNTER') AND type = 'PK');
    DECLARE @drop nvarchar(300) = N'ALTER TABLE dbo.CONTRACT_NUMBER_COUNTER DROP CONSTRAINT ' + QUOTENAME(@pk);
    IF @pk IS NOT NULL EXEC sys.sp_executesql @drop;
    ALTER TABLE dbo.CONTRACT_NUMBER_COUNTER ADD CONSTRAINT PK_CONTRACT_NUMBER_COUNTER PRIMARY KEY (contract_year, document_type);
END
GO
-- The first version of this script kept the per-type counters in their own table: move them here and drop it.
IF OBJECT_ID('dbo.COMPANY_TYPE_NUMBER_COUNTER','U') IS NOT NULL
BEGIN
    MERGE dbo.CONTRACT_NUMBER_COUNTER t USING dbo.COMPANY_TYPE_NUMBER_COUNTER s
        ON t.contract_year = s.contract_year AND t.document_type = s.document_type
        WHEN MATCHED AND s.last_number > t.last_number THEN UPDATE SET last_number = s.last_number
        WHEN NOT MATCHED THEN INSERT (contract_year, document_type, last_number) VALUES (s.contract_year, s.document_type, s.last_number);
    DROP TABLE dbo.COMPANY_TYPE_NUMBER_COUNTER;
END
GO
-- Kept for anything still calling it: the old shared counter is document_type 0.
CREATE OR ALTER PROCEDURE dbo.AllocateContractNumber @contract_year int, @document_type int = 0
AS
BEGIN
    SET NOCOUNT ON;
    IF @@TRANCOUNT = 0 THROW 50000, 'A contract transaction is required.', 1;
    UPDATE dbo.CONTRACT_NUMBER_COUNTER WITH (UPDLOCK, HOLDLOCK) SET last_number = last_number + 1
        WHERE contract_year = @contract_year AND document_type = @document_type;
    IF @@ROWCOUNT = 0
        INSERT dbo.CONTRACT_NUMBER_COUNTER (contract_year, document_type, last_number) VALUES (@contract_year, @document_type, 1);
    SELECT last_number AS [Value] FROM dbo.CONTRACT_NUMBER_COUNTER WHERE contract_year = @contract_year AND document_type = @document_type;
END;
GO
CREATE OR ALTER PROCEDURE dbo.AllocateFormattedContractNumber @owner bigint, @day date, @type int = 1
AS
BEGIN
    SET NOCOUNT ON;
    IF @@TRANCOUNT=0 THROW 50000,'Allocation requires transaction',1;
    DECLARE @year int=YEAR(@day), @prefix varchar(40), @n bigint, @code varchar(50);
    IF @owner=0
    BEGIN
        -- The company's own rule (if any) gives the company code and the date part; the type code comes from the document type.
        DECLARE @company varchar(16)='DTC', @includeDay bit=1, @typeCode varchar(10);
        SELECT @company=CompanyCode, @includeDay=IncludeDay FROM dbo.CONTRACT_NUMBER_RULE WITH (HOLDLOCK) WHERE owner_id=0;
        SELECT @typeCode=NULLIF(number_code,'') FROM dbo.DOCUMENT_CATEGORY WHERE document_category_id=@type;
        SET @prefix=@company+'-'+COALESCE(@typeCode,'VB')+'-'+LEFT(CONVERT(char(8),@day,112),CASE WHEN @includeDay=1 THEN 8 ELSE 6 END)+'-';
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
        DECLARE @digits varchar(20)=CONVERT(varchar(20),@n);
        -- At least two digits for every owner: 01…09, then 10, 100…
        IF LEN(@digits)<2 SET @digits='0'+@digits;
        IF LEN(@prefix)+LEN(@digits)>50 THROW 50000,'Contract number too long',1;
        SET @code=@prefix+@digits;
        IF NOT EXISTS(SELECT 1 FROM dbo.CONTRACT_DOCUMENTS WHERE contract_document_code=@code) BREAK;
    END
    SELECT @code AS Value;
END;
GO
