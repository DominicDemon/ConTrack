-- Employee scans only. Keep existing employee, customer and recovery keys intact.
IF OBJECT_ID(N'dbo.SCAN_SERVER_KEY', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.SCAN_SERVER_KEY (
        file_storage_fileid BIGINT NOT NULL CONSTRAINT PK_SCAN_SERVER_KEY PRIMARY KEY,
        protected_key VARBINARY(MAX) NOT NULL,
        created_at DATETIME2 NOT NULL,
        CONSTRAINT FK_SCAN_SERVER_KEY_FILE FOREIGN KEY (file_storage_fileid)
            REFERENCES dbo.FILE_STORAGE(file_storage_fileid) ON DELETE CASCADE
    );
END;
