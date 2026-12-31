using ContractManagement.Application.Features.Internal.Scans;
using ContractManagement.Domain.Internal.Scans;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Infrastructure.Persistence.Master.Scans;

/// <summary>Current employee permissions, loaded per operation. A previous key grant is never an authorization.</summary>
internal sealed class FileReaderScope
{
    private readonly HashSet<long> scanView = [];
    private readonly HashSet<long> paperView = [];
    private readonly HashSet<long> scanReview = [];
    private readonly HashSet<long> paperReview = [];

    internal bool CanHoldKey(long employee) => scanView.Contains(employee) || paperView.Contains(employee);

    internal HashSet<long> ScanReaders(long? uploader, long? owner) =>
        scanView.Where(id => id == uploader || id == owner || scanReview.Contains(id)).ToHashSet();

    internal HashSet<long> PaperReaders(IReadOnlySet<long> participants) =>
        paperView.Where(id => participants.Contains(id) || paperReview.Contains(id)).ToHashSet();

    internal static async Task<FileReaderScope> LoadAsync(MasterDbContext db, CancellationToken cancellationToken)
    {
        var codes = await db
            .SystemPermissions.AsNoTracking()
            .ToDictionaryAsync(p => p.SystemPermissionCode, p => p.SystemPermissionId, cancellationToken);
        var grants = await (
            from role in db.EmployeeRoles.AsNoTracking()
            join systemRole in db.SystemRoles on role.SystemRoleId equals systemRole.SystemRoleId
            join rolePermission in db.SystemRolePermissions on role.SystemRoleId equals rolePermission.SystemRoleId
            join employee in db.Employees on role.EmployeeId equals employee.EmployeeId
            where
                systemRole.SystemRoleStatus == FileProtectionService.ActiveStatus
                && employee.EmployeeStatus == FileProtectionService.ActiveStatus
            select new { role.EmployeeId, rolePermission.SystemPermissionId }
        ).ToListAsync(cancellationToken);
        var dependencies = (
            await db
                .SystemPermissionDependencies.AsNoTracking()
                .Select(dependency => new { dependency.SystemPermissionId, dependency.DependsOnSystemPermissionId })
                .ToListAsync(cancellationToken)
        )
            .Select(dependency => (dependency.SystemPermissionId, dependency.DependsOnSystemPermissionId))
            .ToList();
        var scope = new FileReaderScope();
        foreach (var group in grants.GroupBy(g => g.EmployeeId))
        {
            var permissions = PermissionClosure.Expand(group.Select(g => g.SystemPermissionId), dependencies);
            bool Has(string code) => codes.TryGetValue(code, out var id) && permissions.Contains(id);
            if (Has(ScannedContractPermissions.View))
                scope.scanView.Add(group.Key);
            if (Has(ScannedContractPermissions.Confirm))
                scope.scanReview.Add(group.Key);
            if (Has(SigningPermissions.View))
                scope.paperView.Add(group.Key);
            if (Has(SigningPermissions.Review))
                scope.paperReview.Add(group.Key);
        }
        return scope;
    }

    // Resolve file ownership in batches. Files outside both scan sources (e.g. the private vault) are excluded.
    internal async Task<List<(long EmployeeId, long FileId)>> FilterAsync(
        MasterDbContext db,
        List<(long EmployeeId, long FileId)> candidates,
        CancellationToken ct
    )
    {
        var ids = candidates.Select(c => c.FileId).Distinct().ToList();
        if (ids.Count == 0)
            return [];
        var scans = await (
            from job in db.OcrJobs.AsNoTracking()
            join file in db.FileStorages on job.FileStorageFileid equals file.FileStorageFileid
            join contract in db.Contracts.Where(c => c.SourceType == ScannedContractCodes.SourceScanned)
                on (long?)file.FileStorageFileid equals contract.FileStorageFileid
                into linked
            from contract in linked.DefaultIfEmpty()
            where job.ContractDocumentId == null && ids.Contains(job.FileStorageFileid)
            select new
            {
                Id = file.FileStorageFileid,
                Uploader = file.FileStorageUploadedbyemployeeid,
                Owner = contract == null ? null : contract.EmployeeId,
            }
        )
            .Distinct()
            .ToListAsync(ct);
        var papers = await (
            from file in db.ContractDocumentFiles.AsNoTracking()
            join doc in db.ContractDocuments on file.ContractDocumentId equals doc.ContractDocumentId
            where file.ContractDocumentFileRole == ContractDocumentFileRoles.SignedPaper && ids.Contains(file.FileStorageFileid)
            select new
            {
                Id = file.FileStorageFileid,
                doc.ContractDocumentId,
                doc.EmployeeId,
            }
        ).ToListAsync(ct);
        var documents = papers.Select(p => p.ContractDocumentId).Distinct().ToList();
        var uploads = await (
            from evidence in db.ContractSignedEvidences.AsNoTracking()
            join file in db.ContractDocumentFiles on evidence.ContractDocumentFileId equals file.ContractDocumentFileId
            where documents.Contains(file.ContractDocumentId)
            select new { file.ContractDocumentId, evidence.UploadedByEmployeeid }
        )
            .Distinct()
            .ToListAsync(ct);

        var byScan = scans.ToLookup(s => s.Id);
        var byPaper = papers.ToLookup(p => p.Id);
        var uploaded = uploads.Select(u => (u.ContractDocumentId, u.UploadedByEmployeeid)).ToHashSet();
        return candidates
            .Where(c =>
                (
                    scanView.Contains(c.EmployeeId)
                    && byScan[c.FileId].Any(s => scanReview.Contains(c.EmployeeId) || s.Uploader == c.EmployeeId || s.Owner == c.EmployeeId)
                )
                || (
                    paperView.Contains(c.EmployeeId)
                    && byPaper[c.FileId]
                        .Any(p =>
                            paperReview.Contains(c.EmployeeId)
                            || p.EmployeeId == c.EmployeeId
                            || uploaded.Contains((p.ContractDocumentId, c.EmployeeId))
                        )
                )
            )
            .ToList();
    }
}
