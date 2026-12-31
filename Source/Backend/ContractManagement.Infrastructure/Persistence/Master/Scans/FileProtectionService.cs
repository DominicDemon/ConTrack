using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Application.Features.Internal.Scans;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal.Scans;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ContractManagement.Infrastructure.Persistence.Master.Scans;

public sealed class FileEncryptionOptions
{
    public const string SectionName = "FileEncryption";

    /// <summary>Encrypt new scans. Files stored before stay readable as they are.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>PEM file of the company recovery PUBLIC key.</summary>
    public string RecoveryPublicKeyPath { get; set; } = "";

    /// <summary>
    /// Optional PEM file of the recovery PRIVATE key. When set, reissuing an employee's key reopens their old files for
    /// the new key at once. The trade-off: whoever takes over this server can open every file. Left empty, an
    /// administrator gives the private key per request instead.
    /// </summary>
    public string RecoveryPrivateKeyPath { get; set; } = "";

    /// <summary>
    /// Key (32 bytes, base64) that seals the per-file keys of online-contract files (ContractFileCipher). Set it from the
    /// environment or user-secrets, never next to the files. Empty: <see cref="ContractFileKeyPath"/> is read instead.
    /// </summary>
    public string ContractFileKey { get; set; } = "";

    /// <summary>File holding the contract-file key (base64). Empty in Development: private-storage/dev-keys/contract-file-key.txt.</summary>
    public string ContractFileKeyPath { get; set; } = "";
}

/// <summary>The recovery public key, read once from <see cref="FileEncryptionOptions.RecoveryPublicKeyPath"/>.</summary>
public interface IRecoveryPublicKey
{
    /// <summary>SubjectPublicKeyInfo bytes.</summary>
    byte[] PublicKey { get; }

    string KeyId { get; }

    /// <summary>The matching private key when the server keeps it (RecoveryPrivateKeyPath), otherwise null. Dispose it after use.</summary>
    RSA? CreatePrivateKey();
}

/// <summary>
/// An employee on the administrator's key page. <see cref="MayHoldKey"/>: they can see scans, so they may set a key.
/// <see cref="SetAt"/>: when the current key was set or last changed (by the employee themselves).
/// </summary>
public sealed record EmployeeKeyStatusDto(
    long EmployeeId,
    string Username,
    string DisplayName,
    bool MayHoldKey,
    bool HasKey,
    DateTime? SetAt,
    int FilesToRecover
);

/// <summary>
/// Result of reopening an employee's old files for their current key. <see cref="NotRecoverable"/> files were
/// stored without the given recovery key (e.g. before it was made) and stay closed to the new key.
/// </summary>
public sealed record RecoveredFilesDto(long EmployeeId, int Granted, int AlreadyOpen, int NotRecoverable);

/// <summary>
/// Encrypts stored scans and opens them again (Artifacts/Database/Master/008-file-encryption.sql, FileCrypto).
/// Who may open a file is decided by the feature that owns it; this service only holds the keys.
/// </summary>
public sealed class FileProtectionService(
    MasterDbContext db,
    ICurrentEmployee currentEmployee,
    IOptions<FileEncryptionOptions> options,
    IRecoveryPublicKey recovery,
    FileKeyAttemptTracker attempts,
    ILogger<FileProtectionService> logger,
    ScanKeyRing? scanKeys = null
)
{
    public const string ActiveStatus = "ACTIVE";
    public const string RevokedStatus = "REVOKED";
    public const string KeyEntity = "EMPLOYEE_ENCRYPTION_KEY";
    public const string FileEntity = "FILE_STORAGE";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool Enabled => options.Value.Enabled || CentralScans;
    public bool CentralScans => scanKeys is not null;

    /// <summary>The server keeps the recovery private key, so old files come back without an administrator giving it.</summary>
    public bool ServerKeepsRecoveryKey =>
        !string.IsNullOrWhiteSpace(options.Value.RecoveryPrivateKeyPath) || recovery is PemRecoveryPublicKey { UsesDevelopmentKey: true };

    // ---------------------------------------------------------------------------------------------
    // Keys of employees
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Makes <paramref name="pair"/> the employee's key; an older key of theirs stops working. Each employee sets their
    /// own key (FileKeyOwnerService); nobody else ever knows it. When the server keeps the recovery private key, the
    /// files the older key opened are granted to the new key at once; otherwise they are granted when someone who can
    /// open them does so (see OpenAsync) or by RecoverFilesAsync. Returns those files, null without a server key.
    /// </summary>
    public async Task<int?> InstallKeyAsync(long employeeId, FileCrypto.UserKeyPair pair, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var installed = new EmployeeEncryptionKey
        {
            EmployeeId = employeeId,
            EmployeeEncryptionKeyPublickey = pair.PublicKey,
            EmployeeEncryptionKeyPrivatekey = pair.EncryptedPrivateKey,
            EmployeeEncryptionKeySalt = pair.Salt,
            EmployeeEncryptionKeyIterations = pair.Iterations,
            EmployeeEncryptionKeyStatus = ActiveStatus,
            IssuedByEmployeeId = currentEmployee.EmployeeId,
            IssuedAt = now,
        };
        await db.ExecuteInTransactionAsync(
            async () =>
            {
                var revoked = await db
                    .EmployeeEncryptionKeys.Where(key => key.EmployeeId == employeeId && key.EmployeeEncryptionKeyStatus == ActiveStatus)
                    .ExecuteUpdateAsync(
                        setters =>
                            setters
                                .SetProperty(key => key.EmployeeEncryptionKeyStatus, RevokedStatus)
                                .SetProperty(key => key.RevokedAt, now),
                        cancellationToken
                    );
                db.EmployeeEncryptionKeys.Add(installed);
                db.AuditLogs.Add(
                    Audit(revoked > 0 ? "EncryptionKeyResetByOwner" : "EncryptionKeyCreatedByOwner", KeyEntity, employeeId, null)
                );
                await db.SaveChangesAsync(cancellationToken);
            },
            cancellationToken
        );
        attempts.Reset(employeeId);

        // The key is set: a recovery key the server cannot use now only delays the old files (RecoverFilesAsync later).
        try
        {
            using var recoveryKey = recovery.CreatePrivateKey();
            return recoveryKey is null ? null : (await RegrantAsync(employeeId, recoveryKey, cancellationToken)).Granted;
        }
        catch (InternalAppException exception) when (exception.Status == 503)
        {
            logger.LogWarning(
                "Old files of employee {EmployeeId} were not reopened for their new key: {Reason}",
                employeeId,
                exception.Message
            );
            return null;
        }
    }

    /// <summary>
    /// Stops the employee's key from opening anything, e.g. when they leave or their key may be known to someone else.
    /// Files stay readable for everyone else and through the recovery key; the employee can set a new key later.
    /// </summary>
    public async Task RevokeKeyAsync(long employeeId, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        await db.ExecuteInTransactionAsync(
            async () =>
            {
                var revoked = await db
                    .EmployeeEncryptionKeys.Where(key => key.EmployeeId == employeeId && key.EmployeeEncryptionKeyStatus == ActiveStatus)
                    .ExecuteUpdateAsync(
                        setters =>
                            setters
                                .SetProperty(key => key.EmployeeEncryptionKeyStatus, RevokedStatus)
                                .SetProperty(key => key.RevokedAt, now),
                        cancellationToken
                    );
                if (revoked == 0)
                {
                    throw new InternalAppException(409, "Nhân viên này chưa có key.");
                }

                db.AuditLogs.Add(Audit("EncryptionKeyRevoked", KeyEntity, employeeId, null));
                await db.SaveChangesAsync(cancellationToken);
            },
            cancellationToken
        );
        attempts.Reset(employeeId);
    }

    /// <summary>The employees who hold a key or may set one (they can see scans).</summary>
    public async Task<IReadOnlyList<EmployeeKeyStatusDto>> ListKeysAsync(CancellationToken cancellationToken)
    {
        var scope = await FileReaderScope.LoadAsync(db, cancellationToken);
        var rows = await (
            from employee in db.Employees.AsNoTracking()
            join key in db.EmployeeEncryptionKeys.Where(key => key.EmployeeEncryptionKeyStatus == ActiveStatus)
                on employee.EmployeeId equals key.EmployeeId
                into keys
            from key in keys.DefaultIfEmpty()
            where employee.EmployeeStatus == ActiveStatus
            orderby employee.EmployeeDisplayName
            select new
            {
                employee.EmployeeId,
                employee.EmployeeUsername,
                employee.EmployeeDisplayName,
                key,
            }
        ).ToListAsync(cancellationToken);
        var lost = await LostFilesAsync(null, await CandidateFilesAsync(null, scope, cancellationToken), cancellationToken);
        return rows.Where(row => row.key != null || scope.CanHoldKey(row.EmployeeId))
            .Select(row => new EmployeeKeyStatusDto(
                row.EmployeeId,
                row.EmployeeUsername,
                row.EmployeeDisplayName,
                scope.CanHoldKey(row.EmployeeId),
                row.key != null,
                row.key is null ? null : DateTime.SpecifyKind(row.key.IssuedAt, DateTimeKind.Utc),
                row.key is null ? 0 : lost.GetValueOrDefault(row.EmployeeId)?.Count ?? 0
            ))
            .ToList();
    }

    /// <summary>
    /// Lets the employee's current key open again the files an older key of theirs opened. The recovery private key is
    /// the one the administrator gives with the request (never kept), or, when none is given, the one the server keeps.
    /// Only files the employee could already open are granted, so this never widens who sees what. Every grant is
    /// written to AUDIT_LOG.
    /// </summary>
    public async Task<RecoveredFilesDto> RecoverFilesAsync(
        long employeeId,
        string? recoveryPrivateKeyPem,
        CancellationToken cancellationToken
    )
    {
        if (recoveryPrivateKeyPem is null)
        {
            using var serverKey = recovery.CreatePrivateKey() ?? throw new ArgumentException("Hãy chọn tệp recovery-private.pem.");
            return await RegrantAsync(employeeId, serverKey, cancellationToken);
        }

        using var recoveryKey = RSA.Create();
        try
        {
            recoveryKey.ImportFromPem(recoveryPrivateKeyPem);
            // A public key also imports; it cannot unwrap anything.
            recoveryKey.ExportParameters(includePrivateParameters: true);
        }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException)
        {
            throw new ArgumentException("Tệp tải lên không phải khóa dự phòng riêng (recovery-private.pem).");
        }

        if (FileCrypto.KeyId(recoveryKey.ExportSubjectPublicKeyInfo()) != recovery.KeyId)
        {
            throw new ArgumentException("Khóa dự phòng này không khớp với khóa hệ thống đang dùng.");
        }

        return await RegrantAsync(employeeId, recoveryKey, cancellationToken);
    }

    private async Task<RecoveredFilesDto> RegrantAsync(long employeeId, RSA recoveryKey, CancellationToken cancellationToken)
    {
        var employeeKey = await db
            .EmployeeEncryptionKeys.AsNoTracking()
            .SingleOrDefaultAsync(key => key.EmployeeId == employeeId && key.EmployeeEncryptionKeyStatus == ActiveStatus, cancellationToken)
            ?? throw new InternalAppException(409, "Nhân viên này chưa tạo key.");

        var scope = await FileReaderScope.LoadAsync(db, cancellationToken);
        var candidates = await CandidateFilesAsync(employeeId, scope, cancellationToken);
        var lostFiles = (await LostFilesAsync(employeeId, candidates, cancellationToken)).GetValueOrDefault(employeeId) ?? [];
        var recoveryRows = await db
            .FileEncryptionKeys.AsNoTracking()
            .Where(row =>
                row.EmployeeEncryptionKeyId == null
                && row.FileEncryptionKeyRecoverykeyid == recovery.KeyId
                && lostFiles.Contains(row.FileStorageFileid)
            )
            .Select(row => new { row.FileStorageFileid, row.FileEncryptionKeyWrappedkey })
            .ToListAsync(cancellationToken);

        var now = DateTime.UtcNow;
        foreach (var row in recoveryRows)
        {
            var fileKey = FileCrypto.Unwrap(row.FileEncryptionKeyWrappedkey, recoveryKey);
            try
            {
                db.FileEncryptionKeys.Add(
                    new FileEncryptionKey
                    {
                        FileStorageFileid = row.FileStorageFileid,
                        EmployeeEncryptionKeyId = employeeKey.EmployeeEncryptionKeyId,
                        FileEncryptionKeyWrappedkey = FileCrypto.Wrap(fileKey, employeeKey.EmployeeEncryptionKeyPublickey),
                        GrantedByEmployeeId = currentEmployee.EmployeeId,
                        GrantedAt = now,
                    }
                );
            }
            finally
            {
                CryptographicOperations.ZeroMemory(fileKey);
            }
            db.AuditLogs.Add(Audit("EncryptedFileGrantedWithRecoveryKey", FileEntity, row.FileStorageFileid, new { employeeId }));
        }

        await db.SaveChangesAsync(cancellationToken);
        return new RecoveredFilesDto(
            employeeId,
            recoveryRows.Count,
            candidates.Count - lostFiles.Count,
            lostFiles.Count - recoveryRows.Count
        );
    }

    /// <summary>
    /// Per employee with an active key: files they could open that their current key cannot yet. These are the files
    /// an older (revoked) key of theirs opened, and the encrypted files they uploaded themselves (e.g. before they had
    /// any key). <paramref name="employeeId"/> null means every employee.
    /// </summary>
    private async Task<Dictionary<long, List<long>>> LostFilesAsync(
        long? employeeId,
        List<(long EmployeeId, long FileId)> candidates,
        CancellationToken cancellationToken
    )
    {
        var currentGrants = (
            await (
                from held in db.FileEncryptionKeys.AsNoTracking()
                join current in db.EmployeeEncryptionKeys on held.EmployeeEncryptionKeyId equals current.EmployeeEncryptionKeyId
                where current.EmployeeEncryptionKeyStatus == ActiveStatus && (employeeId == null || current.EmployeeId == employeeId)
                select new { current.EmployeeId, held.FileStorageFileid }
            ).ToListAsync(cancellationToken)
        )
            .Select(grant => (grant.EmployeeId, grant.FileStorageFileid))
            .ToHashSet();
        return candidates
            .Where(file => !currentGrants.Contains(file))
            .GroupBy(file => file.EmployeeId)
            .ToDictionary(group => group.Key, group => group.Select(file => file.FileId).ToList());
    }

    /// <summary>
    /// The files each employee may get back for their current key: those an older key of theirs opened and the
    /// encrypted files they uploaded. <paramref name="employeeId"/> null means every employee.
    /// </summary>
    private async Task<List<(long EmployeeId, long FileId)>> CandidateFilesAsync(
        long? employeeId,
        FileReaderScope scope,
        CancellationToken cancellationToken
    )
    {
        var oldGrants = await (
            from held in db.FileEncryptionKeys.AsNoTracking()
            join old in db.EmployeeEncryptionKeys on held.EmployeeEncryptionKeyId equals old.EmployeeEncryptionKeyId
            where old.EmployeeEncryptionKeyStatus != ActiveStatus && (employeeId == null || old.EmployeeId == employeeId)
            select new { old.EmployeeId, held.FileStorageFileid }
        )
            .Distinct()
            .ToListAsync(cancellationToken);
        // Include uploads made before the employee created a key, subject to the same current scope.
        var ownUploads = await (
            from file in db.FileStorages.AsNoTracking()
            join kept in db.FileEncryptionKeys.AsNoTracking() on file.FileStorageFileid equals kept.FileStorageFileid
            where
                kept.EmployeeEncryptionKeyId == null
                && file.FileStorageUploadedbyemployeeid != null
                && (employeeId == null || file.FileStorageUploadedbyemployeeid == employeeId)
            select new { EmployeeId = file.FileStorageUploadedbyemployeeid!.Value, file.FileStorageFileid }
        )
            .Distinct()
            .ToListAsync(cancellationToken);
        var candidates = oldGrants
            .Select(grant => (grant.EmployeeId, grant.FileStorageFileid))
            .Concat(ownUploads.Select(upload => (upload.EmployeeId, upload.FileStorageFileid)))
            .Distinct()
            .ToList();
        if (scanKeys is not null && candidates.Count > 0)
        {
            var ids = candidates.Select(c => c.FileStorageFileid).Distinct().ToList();
            var managed = (
                await db.Set<ScanServerKey>()
                    .AsNoTracking()
                    .Where(k => ids.Contains(k.FileId))
                    .Select(k => k.FileId)
                    .ToListAsync(cancellationToken)
            ).ToHashSet();
            candidates.RemoveAll(c => managed.Contains(c.FileStorageFileid));
        }
        return await scope.FilterAsync(db, candidates, cancellationToken);
    }

    // ---------------------------------------------------------------------------------------------
    // Files
    // ---------------------------------------------------------------------------------------------

    /// <summary>The bytes to store: encrypted when encryption is on. The file key is null when it is off.</summary>
    public (byte[] Stored, byte[]? FileKey) Protect(byte[] content, bool privateVault = false)
    {
        if (!(privateVault ? options.Value.Enabled : Enabled))
        {
            return (content, null);
        }

        // Without a recovery key the file would be lost with its readers' keys: refuse before anything is stored.
        _ = recovery.KeyId;
        var (stored, fileKey) = FileCrypto.EncryptFile(content);
        return (stored, fileKey);
    }

    /// <summary>
    /// Always keep the offline recovery wrapper. For employee scans use a server wrapper when configured,
    /// otherwise use legacy employee grants. The caller saves these records with the upload.
    /// </summary>
    public async Task GrantAsync(long fileId, byte[]? fileKey, IEnumerable<long> employeeIds, CancellationToken cancellationToken) =>
        await GrantCoreAsync(fileId, fileKey, employeeIds, currentEmployee.EmployeeId, true, cancellationToken);

    /// <summary>Shared contract scans uploaded from the customer portal.</summary>
    public Task GrantForCustomerContractAsync(
        long fileId,
        byte[]? fileKey,
        IEnumerable<long> employeeIds,
        CancellationToken cancellationToken
    ) => GrantCoreAsync(fileId, fileKey, employeeIds, null, true, cancellationToken);

    /// <summary>Customer private vault. Never enroll a vault file in the employee server key ring.</summary>
    public Task GrantForCustomerUploadAsync(
        long fileId,
        byte[]? fileKey,
        IEnumerable<long> employeeIds,
        CancellationToken cancellationToken
    ) => GrantCoreAsync(fileId, fileKey, employeeIds, null, false, cancellationToken);

    private async Task GrantCoreAsync(
        long fileId,
        byte[]? fileKey,
        IEnumerable<long> employeeIds,
        long? grantorEmployeeId,
        bool employeeScan,
        CancellationToken cancellationToken
    )
    {
        if (fileKey is null)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (
            !await db.FileEncryptionKeys.AnyAsync(
                row => row.FileStorageFileid == fileId && row.EmployeeEncryptionKeyId == null,
                cancellationToken
            ) && !db.FileEncryptionKeys.Local.Any(row => row.FileStorageFileid == fileId && row.EmployeeEncryptionKeyId == null)
        )
        {
            db.FileEncryptionKeys.Add(
                new FileEncryptionKey
                {
                    FileStorageFileid = fileId,
                    EmployeeEncryptionKeyId = null,
                    FileEncryptionKeyWrappedkey = FileCrypto.Wrap(fileKey, recovery.PublicKey),
                    FileEncryptionKeyRecoverykeyid = recovery.KeyId,
                    GrantedAt = now,
                }
            );
        }

        if (employeeScan && scanKeys is not null)
        {
            db.Set<ScanServerKey>().Add(scanKeys.Protect(fileId, fileKey));
            return;
        }

        var wanted = employeeIds.Distinct().ToList();
        var keys = await db
            .EmployeeEncryptionKeys.AsNoTracking()
            .Where(key => wanted.Contains(key.EmployeeId) && key.EmployeeEncryptionKeyStatus == ActiveStatus)
            .Select(key => new { key.EmployeeEncryptionKeyId, key.EmployeeEncryptionKeyPublickey })
            .ToListAsync(cancellationToken);
        var keyIds = keys.Select(key => (long?)key.EmployeeEncryptionKeyId).ToList();
        var already = (
            await db
                .FileEncryptionKeys.AsNoTracking()
                .Where(row => row.FileStorageFileid == fileId && keyIds.Contains(row.EmployeeEncryptionKeyId))
                .Select(row => row.EmployeeEncryptionKeyId)
                .ToListAsync(cancellationToken)
        ).ToHashSet();
        foreach (var key in keys.Where(key => !already.Contains(key.EmployeeEncryptionKeyId)))
        {
            db.FileEncryptionKeys.Add(
                new FileEncryptionKey
                {
                    FileStorageFileid = fileId,
                    EmployeeEncryptionKeyId = key.EmployeeEncryptionKeyId,
                    FileEncryptionKeyWrappedkey = FileCrypto.Wrap(fileKey, key.EmployeeEncryptionKeyPublickey),
                    GrantedByEmployeeId = grantorEmployeeId,
                    GrantedAt = now,
                }
            );
        }
    }

    /// <summary>
    /// Check current business scope, then authenticate the employee. Only enroll legacy encrypted files
    /// after a successful open. Previously unencrypted files are left in their original format.
    /// </summary>
    public async Task<byte[]> OpenAsync(
        long fileId,
        byte[] stored,
        string? userKey,
        IReadOnlyCollection<long> eligible,
        CancellationToken cancellationToken
    )
    {
        var me = currentEmployee.EmployeeId;
        if (!eligible.Contains(me))
            throw new InternalAppException(403, "Bạn không có quyền xem tài liệu này.", "FileAccessDenied");

        var encrypted = FileCrypto.IsEncrypted(stored);
        if (!encrypted && !CentralScans)
        {
            return stored;
        }

        if (string.IsNullOrWhiteSpace(userKey))
        {
            throw new InternalAppException(400, "Nhập key cá nhân để mở tệp.", FileKeyCodes.KeyRequired);
        }

        if (attempts.RemainingLock(me) is { } remaining)
        {
            throw new InternalAppException(
                429,
                $"Nhập sai key quá {FileKeyAttemptTracker.MaxFailures} lần. Thử lại sau {Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes))} phút.",
                FileKeyCodes.KeyLocked
            );
        }

        var key = await db
            .EmployeeEncryptionKeys.AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.EmployeeId == me && candidate.EmployeeEncryptionKeyStatus == ActiveStatus,
                cancellationToken
            )
            ?? throw new InternalAppException(403, "Bạn chưa tạo key mở tệp. Vào mục \"Key của tôi\" để tạo.", FileKeyCodes.NoKeyIssued);

        using var privateKey = FileCrypto.UnlockPrivateKey(
            key.EmployeeEncryptionKeyPrivatekey,
            key.EmployeeEncryptionKeySalt,
            key.EmployeeEncryptionKeyIterations,
            userKey.Trim()
        );
        if (privateKey is null)
        {
            attempts.RecordFailure(me);
            throw new InternalAppException(400, "Key không đúng.", FileKeyCodes.KeyWrong);
        }

        attempts.Reset(me);
        if (!encrypted)
        {
            db.AuditLogs.Add(Audit("LegacyScanOpened", FileEntity, fileId, null));
            await db.SaveChangesAsync(cancellationToken);
            return stored;
        }
        // Only use the server ring after both current scope and the personal key were verified.
        var managed = scanKeys is null
            ? null
            : await db.Set<ScanServerKey>().AsNoTracking().SingleOrDefaultAsync(k => k.FileId == fileId, cancellationToken);
        byte[] fileKey;
        var recovered = false;
        if (managed is not null)
        {
            fileKey = scanKeys!.Open(managed);
        }
        else
        {
            var wrapped = await db
                .FileEncryptionKeys.AsNoTracking()
                .Where(row => row.FileStorageFileid == fileId && row.EmployeeEncryptionKeyId == key.EmployeeEncryptionKeyId)
                .Select(row => row.FileEncryptionKeyWrappedkey)
                .SingleOrDefaultAsync(cancellationToken);
            fileKey = wrapped is not null
                ? FileCrypto.Unwrap(wrapped, privateKey)
                : await RecoverFileKeyAsync(fileId, cancellationToken)
                    ?? throw new InternalAppException(
                        403,
                        CentralScans
                            ? "Bản scan cũ cần được người tải mở lại một lần. Sau đó, hãy thử lại."
                            : "Không mở được tệp. Vui lòng liên hệ quản trị viên.",
                        FileKeyCodes.NotGranted
                    );
            recovered = wrapped is null;
        }
        try
        {
            var plain = FileCrypto.DecryptFile(stored, fileKey);
            if (recovered)
                db.AuditLogs.Add(Audit("EncryptedFileGrantedWithRecoveryKey", FileEntity, fileId, new { employeeId = me }));
            if (managed is null)
            {
                // Enroll an old file only after authenticated decryption. Preserve every existing wrapper.
                await GrantAsync(fileId, fileKey, eligible, cancellationToken);
                if (scanKeys is not null)
                    db.AuditLogs.Add(Audit("ScanServerKeyEnrolled", FileEntity, fileId, null));
            }
            await CustomerScans.GrantToCustomersAsync(db, fileId, fileKey, cancellationToken);
            db.AuditLogs.Add(Audit("EncryptedFileOpened", FileEntity, fileId, null));
            await db.SaveChangesAsync(cancellationToken);
            return plain;
        }
        catch (AuthenticationTagMismatchException)
        {
            throw new InternalAppException(409, "Tệp không khớp với bản đã lưu. Vui lòng báo quản trị viên.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(fileKey);
        }
    }

    private async Task<byte[]?> RecoverFileKeyAsync(long fileId, CancellationToken cancellationToken)
    {
        try
        {
            using var recoveryKey = recovery.CreatePrivateKey();
            if (recoveryKey is null)
                return null;
            var wrapped = await db
                .FileEncryptionKeys.AsNoTracking()
                .Where(row =>
                    row.FileStorageFileid == fileId
                    && row.EmployeeEncryptionKeyId == null
                    && row.FileEncryptionKeyRecoverykeyid == recovery.KeyId
                )
                .Select(row => row.FileEncryptionKeyWrappedkey)
                .FirstOrDefaultAsync(cancellationToken);
            return wrapped is null ? null : FileCrypto.Unwrap(wrapped, recoveryKey);
        }
        catch (Exception e) when (e is CryptographicException or InternalAppException { Status: 503 })
        {
            logger.LogWarning("Recovery unavailable for scan {FileId}: {Reason}", fileId, e.GetType().Name);
            return null;
        }
    }

    private AuditLog Audit(string action, string entity, long entityId, object? newData) =>
        new()
        {
            ActionType = action,
            EntityName = entity,
            EntityId = entityId.ToString(),
            ActorType = "Employee",
            ActorId = currentEmployee.EmployeeId,
            NewData = newData is null ? null : JsonSerializer.Serialize(newData, Json),
            CreatedAt = DateTime.UtcNow,
        };
}

/// <summary>Locks file opening for an employee for a while after repeated wrong keys, so a key cannot be guessed.</summary>
public sealed class FileKeyAttemptTracker
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    private readonly ConcurrentDictionary<long, (int Failures, DateTimeOffset? LockedUntil)> _counters = new();

    public bool IsLocked(long employeeId) =>
        _counters.TryGetValue(employeeId, out var counter) && counter.LockedUntil > DateTimeOffset.UtcNow;

    /// <summary>How long the employee stays locked; null when not locked.</summary>
    public TimeSpan? RemainingLock(long employeeId) =>
        _counters.TryGetValue(employeeId, out var counter)
        && counter.LockedUntil - DateTimeOffset.UtcNow is { } left
        && left > TimeSpan.Zero
            ? left
            : null;

    public void RecordFailure(long employeeId) =>
        _counters.AddOrUpdate(
            employeeId,
            _ => (1, null),
            (_, counter) =>
            {
                var failures = counter.LockedUntil <= DateTimeOffset.UtcNow ? 1 : counter.Failures + 1;
                return (failures, failures >= MaxFailures ? DateTimeOffset.UtcNow + LockDuration : counter.LockedUntil);
            }
        );

    public void Reset(long employeeId) => _counters.TryRemove(employeeId, out _);
}
