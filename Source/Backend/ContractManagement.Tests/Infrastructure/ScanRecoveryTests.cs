using System.Security.Cryptography;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Application.Features.Internal.Scans;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal.Scans;
using ContractManagement.Infrastructure.Persistence.Master;
using ContractManagement.Infrastructure.Persistence.Master.Scans;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ContractManagement.Tests.Infrastructure;

public sealed class ScanRecoveryTests
{
    private sealed class Actor(long id = 7) : ICurrentEmployee
    {
        public long EmployeeId => id;

        public bool HasPermission(string code) => true;
    }

    private sealed class Recovery : IRecoveryPublicKey, IDisposable
    {
        private readonly RSA key = RSA.Create(2048);
        public bool Available { get; set; } = true;
        public byte[] PublicKey => key.ExportSubjectPublicKeyInfo();
        public string KeyId => FileCrypto.KeyId(PublicKey);

        public RSA? CreatePrivateKey()
        {
            if (!Available)
                return null;
            var copy = RSA.Create();
            copy.ImportParameters(key.ExportParameters(true));
            return copy;
        }

        public void Dispose() => key.Dispose();
    }

    private static MasterDbContext Database() =>
        new(
            new DbContextOptionsBuilder<MasterDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString(), o => o.EnableNullChecks(false))
                .Options
        );

    private static FileProtectionService Create(MasterDbContext db, Recovery recovery, string password, long employeeId = 7)
    {
        var pair = FileCrypto.CreateUserKeyPair(password);
        db.EmployeeEncryptionKeys.Add(
            new EmployeeEncryptionKey
            {
                EmployeeEncryptionKeyId = employeeId == 7 ? 1 : 3,
                EmployeeId = employeeId,
                EmployeeEncryptionKeyStatus = "ACTIVE",
                EmployeeEncryptionKeyPublickey = pair.PublicKey,
                EmployeeEncryptionKeyPrivatekey = pair.EncryptedPrivateKey,
                EmployeeEncryptionKeySalt = pair.Salt,
                EmployeeEncryptionKeyIterations = pair.Iterations,
            }
        );
        db.SaveChanges();
        return new(
            db,
            new Actor(employeeId),
            Options.Create(new FileEncryptionOptions()),
            recovery,
            new FileKeyAttemptTracker(),
            NullLogger<FileProtectionService>.Instance
        );
    }

    private static FileProtectionService Central(MasterDbContext db, Recovery recovery, ScanKeyRing ring, long id = 7) =>
        new(
            db,
            new Actor(id),
            Options.Create(new FileEncryptionOptions()),
            recovery,
            new FileKeyAttemptTracker(),
            NullLogger<FileProtectionService>.Instance,
            ring
        );

    [Fact]
    public async Task Server_key_survives_personal_key_reset_and_still_requires_current_authorization()
    {
        using var db = Database();
        using var recovery = new Recovery { Available = false };
        var ring = new ScanKeyRing(new EphemeralDataProtectionProvider());
        var first = FileCrypto.GenerateUserKey();
        Create(db, recovery, first);
        var service = Central(db, recovery, ring);
        byte[] original = [5, 10, 15];
        Assert.Equal(
            FileKeyCodes.KeyRequired,
            (await Assert.ThrowsAsync<InternalAppException>(() => service.OpenAsync(30, original, null, [7], default))).Code
        );
        Assert.Equal(original, await service.OpenAsync(30, original, first, [7], default));
        var (stored, secret) = service.Protect(original);
        await service.GrantAsync(31, secret, [7], default);
        await db.SaveChangesAsync();
        Assert.False(db.FileEncryptionKeys.Any(k => k.EmployeeEncryptionKeyId != null));
        Assert.Equal(original, await service.OpenAsync(31, stored, first, [7], default));
        var next = FileCrypto.GenerateUserKey();
        var pair = FileCrypto.CreateUserKeyPair(next);
        db.EmployeeEncryptionKeys.Single().EmployeeEncryptionKeyStatus = "REVOKED";
        db.EmployeeEncryptionKeys.Add(
            new EmployeeEncryptionKey
            {
                EmployeeEncryptionKeyId = 2,
                EmployeeId = 7,
                EmployeeEncryptionKeyStatus = "ACTIVE",
                EmployeeEncryptionKeyPublickey = pair.PublicKey,
                EmployeeEncryptionKeyPrivatekey = pair.EncryptedPrivateKey,
                EmployeeEncryptionKeySalt = pair.Salt,
                EmployeeEncryptionKeyIterations = pair.Iterations,
            }
        );
        await db.SaveChangesAsync();
        var fresh = Central(db, recovery, ring);
        var wrong = await Assert.ThrowsAsync<InternalAppException>(() => fresh.OpenAsync(31, stored, first, [7], default));
        Assert.Equal(FileKeyCodes.KeyWrong, wrong.Code);
        Assert.Equal(
            "FileAccessDenied",
            (await Assert.ThrowsAsync<InternalAppException>(() => fresh.OpenAsync(31, stored, next, [], default))).Code
        );
        Assert.Equal(original, await fresh.OpenAsync(31, stored, next, [7], default));
        Assert.False(db.FileEncryptionKeys.Any(k => k.EmployeeEncryptionKeyId != null));
        var differentServer = Central(db, recovery, new ScanKeyRing(new EphemeralDataProtectionProvider()));
        Assert.Equal(
            "ScanKeyUnavailable",
            (await Assert.ThrowsAsync<InternalAppException>(() => differentServer.OpenAsync(31, stored, next, [7], default))).Code
        );
    }

    [Fact]
    public async Task Legacy_enrollment_needs_a_valid_open_and_preserves_older_grants()
    {
        using var db = Database();
        using var recovery = new Recovery { Available = false };
        var first = FileCrypto.GenerateUserKey();
        var second = FileCrypto.GenerateUserKey();
        var originalService = Create(db, recovery, first, 9);
        Create(db, recovery, second);
        var ring = new ScanKeyRing(new EphemeralDataProtectionProvider());
        var uploader = Central(db, recovery, ring, 9);
        var viewer = Central(db, recovery, ring);
        byte[] original = [3, 6, 9];
        var (stored, secret) = originalService.Protect(original);
        await originalService.GrantAsync(42, secret, [9], default);
        await db.SaveChangesAsync();
        var bad = stored.ToArray();
        bad[^1] ^= 1;
        await Assert.ThrowsAsync<InternalAppException>(() => uploader.OpenAsync(42, bad, first, [9], default));
        var missing = await Assert.ThrowsAsync<InternalAppException>(() => viewer.OpenAsync(42, stored, second, [7], default));
        Assert.Equal(FileKeyCodes.NotGranted, missing.Code);
        Assert.Equal(original, await uploader.OpenAsync(42, stored, first, [9], default));
        Assert.Equal(original, await viewer.OpenAsync(42, stored, second, [7], default));
        Assert.Single(db.AuditLogs.Where(a => a.ActionType == "ScanServerKeyEnrolled"));
        Assert.True(db.FileEncryptionKeys.Any(k => k.EmployeeEncryptionKeyId == 3));
        Assert.False(db.FileEncryptionKeys.Any(k => k.EmployeeEncryptionKeyId == 1));
    }

    [Fact]
    public async Task Customer_vault_is_excluded_but_shared_contract_is_managed()
    {
        using var db = Database();
        using var recovery = new Recovery { Available = false };
        var password = FileCrypto.GenerateUserKey();
        Create(db, recovery, password);
        var service = Central(db, recovery, new ScanKeyRing(new EphemeralDataProtectionProvider()));
        byte[] original = [1, 2, 3];
        var (stored, secret) = service.Protect(original);
        await service.GrantForCustomerUploadAsync(50, secret, [], default);
        await service.GrantForCustomerContractAsync(51, secret, [], default);
        await db.SaveChangesAsync();
        var vault = await Assert.ThrowsAsync<InternalAppException>(() => service.OpenAsync(50, stored, password, [7], default));
        Assert.Equal(FileKeyCodes.NotGranted, vault.Code);
        Assert.Equal(original, await service.OpenAsync(51, stored, password, [7], default));
    }

    [Fact]
    public async Task Opening_requires_current_scope_even_with_a_valid_grant()
    {
        using var db = Database();
        using var recovery = new Recovery();
        var password = FileCrypto.GenerateUserKey();
        var service = Create(db, recovery, password);
        byte[] original = [1, 2, 3];
        var (stored, secret) = service.Protect(original);
        await service.GrantAsync(8, secret, [], default);
        await db.SaveChangesAsync();

        recovery.Available = false;
        var missing = await Assert.ThrowsAsync<InternalAppException>(() => service.OpenAsync(8, stored, password, [7], default));
        Assert.Equal(FileKeyCodes.NotGranted, missing.Code);
        recovery.Available = true;
        var wrong = await Assert.ThrowsAsync<InternalAppException>(() => service.OpenAsync(8, stored, "invalid", [7], default));
        Assert.Equal(FileKeyCodes.KeyWrong, wrong.Code);
        var broken = stored.ToArray();
        broken[^1] ^= 1;
        var error = await Assert.ThrowsAsync<InternalAppException>(() => service.OpenAsync(8, broken, password, [7], default));
        Assert.Equal(409, error.Status);
        Assert.False(db.FileEncryptionKeys.Any(k => k.EmployeeEncryptionKeyId == 1));
        Assert.Equal(original, await service.OpenAsync(8, stored, password, [7], default));
        recovery.Available = false;
        Assert.Equal(original, await service.OpenAsync(8, stored, password, [7], default));
        Assert.Single(db.AuditLogs.Where(a => a.ActionType == "EncryptedFileGrantedWithRecoveryKey"));
        foreach (var bytes in new[] { stored, original })
        {
            var denied = await Assert.ThrowsAsync<InternalAppException>(() => service.OpenAsync(8, bytes, password, [], default));
            Assert.Equal("FileAccessDenied", denied.Code);
        }
    }

    [Fact]
    public async Task Authorized_uploader_can_share_with_an_eligible_new_key_without_server_recovery()
    {
        using var db = Database();
        using var recovery = new Recovery { Available = false };
        var uploaderKey = FileCrypto.GenerateUserKey();
        var readerKey = FileCrypto.GenerateUserKey();
        var uploader = Create(db, recovery, uploaderKey, 9);
        var reader = Create(db, recovery, readerKey);
        byte[] original = [8, 9];
        var (stored, secret) = uploader.Protect(original);
        await uploader.GrantAsync(11, secret, [9], default);
        await db.SaveChangesAsync();
        var missing = await Assert.ThrowsAsync<InternalAppException>(() => reader.OpenAsync(11, stored, readerKey, [7, 9], default));
        Assert.Equal(FileKeyCodes.NotGranted, missing.Code);
        Assert.Equal(original, await uploader.OpenAsync(11, stored, uploaderKey, [7, 9], default));
        Assert.Equal(original, await reader.OpenAsync(11, stored, readerKey, [7, 9], default));
    }

    [Fact]
    public async Task Bulk_recovery_excludes_other_owners_private_files_and_disabled_employees()
    {
        using var db = Database();
        using var recovery = new Recovery();
        var service = Create(db, recovery, FileCrypto.GenerateUserKey());
        var employee = new Employee { EmployeeId = 7, EmployeeStatus = "ACTIVE" };
        db.AddRange(
            employee,
            new SystemRole { SystemRoleId = 5, SystemRoleStatus = "ACTIVE" },
            new EmployeeRole { EmployeeId = 7, SystemRoleId = 5 }
        );
        foreach (var (id, code) in new[] { (1, ScannedContractPermissions.View), (2, SigningPermissions.View) })
        {
            db.Add(new SystemPermission { SystemPermissionId = id, SystemPermissionCode = code });
            db.Add(new SystemRolePermission { SystemRoleId = 5, SystemPermissionId = id });
        }
        db.Add(
            new EmployeeEncryptionKey
            {
                EmployeeId = 7,
                EmployeeEncryptionKeyId = 2,
                EmployeeEncryptionKeyStatus = "REVOKED",
            }
        );
        foreach (var id in new long[] { 10, 11, 12, 13, 14 })
        {
            db.Add(new FileStorage { FileStorageFileid = id, FileStorageUploadedbyemployeeid = id == 10 ? 7 : 9 });
            db.Add(new FileEncryptionKey { FileStorageFileid = id, EmployeeEncryptionKeyId = 2 });
            if (id <= 11)
                db.Add(new OcrJob { OcrJobId = id, FileStorageFileid = id });
            if (id is 12 or 13)
            {
                db.Add(new ContractDocument { ContractDocumentId = id, EmployeeId = id == 12 ? 7 : 9 });
                db.Add(
                    new ContractDocumentFile
                    {
                        ContractDocumentId = id,
                        FileStorageFileid = id,
                        ContractDocumentFileRole = ContractDocumentFileRoles.SignedPaper,
                    }
                );
            }
            await service.GrantAsync(id, RandomNumberGenerator.GetBytes(32), [], default);
        }
        await db.SaveChangesAsync();
        employee.EmployeeStatus = "INACTIVE";
        await db.SaveChangesAsync();
        Assert.Equal(0, (await service.RecoverFilesAsync(7, null, default)).Granted);
        employee.EmployeeStatus = "ACTIVE";
        await db.SaveChangesAsync();
        Assert.Equal(2, (await service.RecoverFilesAsync(7, null, default)).Granted);
        Assert.Equal(
            new long[] { 10, 12 },
            db.FileEncryptionKeys.Where(k => k.EmployeeEncryptionKeyId == 1).Select(k => k.FileStorageFileid).Order().ToArray()
        );
        Assert.Equal(0, (await service.RecoverFilesAsync(7, null, default)).Granted);
    }
}
