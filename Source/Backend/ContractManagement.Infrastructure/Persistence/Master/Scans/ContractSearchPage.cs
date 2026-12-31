using System.Globalization;
using ContractManagement.Application.Features.Internal.Scans;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal.Scans;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Infrastructure.Persistence.Master.Scans;

public sealed record ContractSearchQuery(
    string? Q,
    string? Type,
    string? From,
    string? To,
    string? Source,
    string? Status,
    string? Sort,
    int? Page,
    int? PageSize
);

public sealed record ContractSearchRow(
    bool Expired,
    OnlineContractSearchResultDto? Contract = null,
    ScannedSearchResultDto? Scan = null,
    ScanSearchResultDto? Evidence = null
);

public sealed record ContractSearchPage(string Query, int Page, int Total, IReadOnlyList<ContractSearchRow> Rows);

public sealed partial class ScanSearchService
{
    // Only lightweight, permission-scoped headers participate in the cross-source sort.
    // Load keywords for display, recipients and document details for the selected page only.
    private sealed record Header(string Source, long Id, long FileId, string Name, DateTime Date, string Status, bool Expired);

    public async Task<ContractSearchPage> BrowseAsync(ContractSearchQuery request, CancellationToken ct)
    {
        var text = request.Q?.Trim() ?? "";
        var from = Day(request.From, "Từ ngày");
        var to = Day(request.To, "Đến ngày");
        var source = request.Source ?? "All";
        var status = request.Status ?? "All";
        var size = request.PageSize ?? 10;
        if (from > to)
            throw new ArgumentException("Từ ngày phải trước hoặc bằng Đến ngày.");
        if (
            size is not (10 or 20 or 50)
            || request.Page is < 1
            || text.Length is 1 or 2 or > 150
            || source is not ("All" or "Online" or "Paper" or "Scan")
            || request.Sort is not (null or "Newest" or "Oldest" or "Name")
            || (status is not ("All" or "Expired" or "Linked" or "Unlinked") && !Enum.GetNames<ContractDocumentStatus>().Contains(status))
        )
            throw new ArgumentException("Kiểm tra lại bộ lọc. Từ khóa cần từ 3 đến 150 ký tự hoặc để trống.");
        ScanKeywordType? only = null;
        if (request.Type is not (null or "All"))
        {
            if (!Enum.GetNames<ScanKeywordType>().Contains(request.Type))
                throw new ArgumentException("Loại tìm kiếm không hợp lệ.");
            only = Enum.Parse<ScanKeywordType>(request.Type);
        }

        var today = DateTime.UtcNow.AddHours(7).Date;
        var headers = new List<Header>();
        void Add(Header row)
        {
            var day = DateOnly.FromDateTime(row.Date);
            if (
                (from == null || day >= from)
                && (to == null || day <= to)
                && (status == "All" || (status == "Expired" ? row.Expired : row.Status == status))
            )
                headers.Add(row);
        }
        bool Expired(int state, DateTime? expiry) =>
            expiry < today && state is (int)ContractDocumentStatus.Signed or (int)ContractDocumentStatus.Completed;

        List<OnlineContractSearch.Hit> hits = [];
        if (source is "All" or "Online")
        {
            var docs = online.VisibleDocuments();
            if (text.Length > 0)
            {
                hits = await online.MatchAsync(text, only, int.MaxValue, ct);
                var ids = hits.Select(h => h.DocumentId).Distinct().ToList();
                docs = docs.Where(d => ids.Contains(d.ContractDocumentId));
            }
            var entries = await (
                from d in docs
                join v in db.ContractVersions on d.ContractDocumentCurrentVersionId equals (long?)v.ContractVersionId into versions
                from v in versions.DefaultIfEmpty()
                select new
                {
                    d.ContractDocumentId,
                    d.ContractDocumentName,
                    d.CreatedDate,
                    d.ContractDocumentStatus,
                    Expiry = v == null ? null : v.ContractVersionExpireDate,
                }
            ).ToListAsync(ct);
            foreach (var d in entries)
                Add(
                    new(
                        "Online",
                        d.ContractDocumentId,
                        0,
                        d.ContractDocumentName,
                        d.CreatedDate.AddHours(7),
                        SignedEvidenceService.StatusKey(d.ContractDocumentStatus),
                        Expired(d.ContractDocumentStatus, d.Expiry)
                    )
                );
        }

        bool paper = (source is "Paper" or "All") && currentEmployee.HasPermission(SigningPermissions.View);
        bool scan = (source is "Scan" or "All") && currentEmployee.HasPermission(ScannedContractPermissions.View);
        List<ContractScanKeyword> matches = text.Length > 0 && (paper || scan) ? await MatchFiles(text, only, int.MaxValue, ct) : [];
        var files = matches.Select(k => k.FileStorageFileid).Distinct().ToList();
        bool allFields = only == null,
            codes = only is null or ScanKeywordType.ContractCode;
        var plain = ContractCodeText.Plain(text);
        if (paper)
        {
            var visible = evidence.VisibleDocumentIds();
            var entries = await (
                from e in db.ContractSignedEvidences.AsNoTracking()
                join f in db.ContractDocumentFiles on e.ContractDocumentFileId equals f.ContractDocumentFileId
                join original in db.FileStorages on f.FileStorageFileid equals original.FileStorageFileid
                join v in db.ContractVersions on f.ContractVersionId equals (long?)v.ContractVersionId
                join d in db.ContractDocuments on f.ContractDocumentId equals d.ContractDocumentId
                where
                    f.ContractDocumentFileRole == ContractDocumentFileRoles.SignedPaper
                    && visible.Contains(d.ContractDocumentId)
                    && (
                        e.ContractSignedEvidenceStatus == (int)SignedEvidenceStatus.Accepted
                        || e.ContractSignedEvidenceStatus == (int)SignedEvidenceStatus.PendingReview
                    )
                    && (
                        text == ""
                        || files.Contains(f.FileStorageFileid)
                        || (allFields && EF.Functions.Collate(d.ContractDocumentName, LooseCollation).Contains(text))
                        || (codes && d.ContractDocumentCode != null && d.ContractDocumentCode.Replace("Đ", "D").Contains(plain))
                    )
                select new
                {
                    e.ContractSignedEvidenceId,
                    e.ContractSignedEvidenceSigndate,
                    f.FileStorageFileid,
                    d.ContractDocumentName,
                    d.ContractDocumentStatus,
                    v.ContractVersionExpireDate,
                }
            ).ToListAsync(ct);
            foreach (var e in entries)
                Add(
                    new(
                        "Paper",
                        e.ContractSignedEvidenceId,
                        e.FileStorageFileid,
                        e.ContractDocumentName,
                        e.ContractSignedEvidenceSigndate.ToDateTime(TimeOnly.MinValue),
                        SignedEvidenceService.StatusKey(e.ContractDocumentStatus),
                        Expired(e.ContractDocumentStatus, e.ContractVersionExpireDate)
                    )
                );
        }
        if (scan)
        {
            var jobs =
                from j in db.OcrJobs.AsNoTracking()
                join b in scanned.ScopedBatches() on j.OcrBatchId equals b.OcrPatchId
                where j.ContractDocumentId == null
                group j by j.FileStorageFileid into g
                select new { FileId = g.Key, JobId = g.Max(x => x.OcrJobId) };
            var entries = await (
                from j in jobs
                join f in db.FileStorages on j.FileId equals f.FileStorageFileid
                join c in scanned.ScopedContracts() on (long?)j.FileId equals c.FileStorageFileid into linked
                from c in linked.DefaultIfEmpty()
                where
                    text == ""
                    || files.Contains(j.FileId)
                    || (allFields && EF.Functions.Collate(f.FileStorageFilename, LooseCollation).Contains(text))
                    || (
                        c != null
                        && (
                            (allFields && EF.Functions.Collate(c.ContractName, LooseCollation).Contains(text))
                            || (codes && c.ContractCode != null && c.ContractCode.Replace("Đ", "D").Contains(plain))
                        )
                    )
                select new
                {
                    j.JobId,
                    j.FileId,
                    Name = c == null ? f.FileStorageFilename : c.ContractName,
                    f.FileStorageUploadeddate,
                    Linked = c != null,
                    Expiry = c == null ? null : c.ExpirationDate,
                }
            ).ToListAsync(ct);
            foreach (var s in entries.DistinctBy(s => s.FileId))
                Add(
                    new(
                        "Scan",
                        s.JobId,
                        s.FileId,
                        s.Name,
                        s.FileStorageUploadeddate.AddHours(7),
                        s.Linked ? "Linked" : "Unlinked",
                        s.Expiry < today
                    )
                );
        }

        var sorted = request.Sort switch
        {
            "Name" => headers.OrderBy(h => h.Name, StringComparer.Create(CultureInfo.GetCultureInfo("vi-VN"), true)),
            "Oldest" => headers.OrderBy(h => h.Date),
            _ => headers.OrderByDescending(h => h.Date),
        };
        var page = Math.Min(request.Page ?? 1, Math.Max(1, (headers.Count + size - 1) / size));
        var selected = sorted
            .ThenBy(h => h.Source, StringComparer.Ordinal)
            .ThenByDescending(h => h.Id)
            .Skip((page - 1) * size)
            .Take(size)
            .ToList();
        var onlineIds = selected.Where(x => x.Source == "Online").Select(x => x.Id).ToList();
        var paperIds = selected.Where(x => x.Source == "Paper").Select(x => x.FileId).ToList();
        var scanIds = selected.Where(x => x.Source == "Scan").Select(x => x.FileId).ToList();
        var contracts = (await online.LoadAsync(onlineIds, hits, null, null, size, ct)).ToDictionary(x => x.DocumentId);
        var items =
            paperIds.Count == 0
                ? []
                : (await evidence.SearchResultsAsync(matches, int.MaxValue, ct, paperIds)).ToDictionary(x => x.EvidenceId);
        var scans = scanIds.Count == 0 ? [] : (await scanned.SearchResultsAsync(matches, size, ct, scanIds)).ToDictionary(x => x.JobId);
        var results = new List<ContractSearchRow>();
        foreach (var row in selected)
        {
            if (row.Source == "Online" && contracts.TryGetValue(row.Id, out var contract))
                results.Add(new(row.Expired, Contract: contract));
            if (row.Source == "Paper" && items.TryGetValue(row.Id, out var item))
                results.Add(new(row.Expired, Evidence: item));
            if (row.Source == "Scan" && scans.TryGetValue(row.Id, out var file))
                results.Add(new(row.Expired, Scan: file));
        }
        return new(text, page, headers.Count, results);
    }
}
