using System.Globalization;
using System.Security.Cryptography;
using ContractManagement.Application.Features.Internal;
using Microsoft.AspNetCore.DataProtection;

namespace ContractManagement.Infrastructure.Persistence.Master.Scans;

/// <summary>Per-file wrapped data key. Only the API's dedicated scan key ring can unwrap it.</summary>
internal sealed class ScanServerKey
{
    public long FileId { get; set; }
    public byte[] ProtectedKey { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
}

public sealed class ScanKeyRing(IDataProtectionProvider provider)
{
    public static ScanKeyRing ForWindows(string path)
    {
        if (!OperatingSystem.IsWindows() || !Path.IsPathFullyQualified(path) || !Directory.Exists(path))
            throw new InvalidOperationException("ScanKeyRingPath requires a provisioned absolute directory on Windows.");
        var keys = DataProtectionProvider.Create(new DirectoryInfo(path), builder =>
        {
            builder.SetApplicationName("ConTrack.EmployeeScans");
            if (OperatingSystem.IsWindows())
                builder.ProtectKeysWithDpapi();
        });
        return new ScanKeyRing(keys);
    }

    private IDataProtector ForFile(long fileId) =>
        provider.CreateProtector("ConTrack.EmployeeScans.FileKey.v1", fileId.ToString(CultureInfo.InvariantCulture));

    internal ScanServerKey Protect(long fileId, byte[] fileKey) =>
        new()
        {
            FileId = fileId,
            ProtectedKey = ForFile(fileId).Protect(fileKey),
            CreatedAt = DateTime.UtcNow,
        };

    internal byte[] Open(ScanServerKey row)
    {
        try
        {
            return ForFile(row.FileId).Unprotect(row.ProtectedKey);
        }
        catch (CryptographicException)
        {
            throw new InternalAppException(503, "Máy chủ chưa mở được tệp. Vui lòng liên hệ quản trị viên.", "ScanKeyUnavailable");
        }
    }
}
