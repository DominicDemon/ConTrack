using System.Text.Json;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Infrastructure.Persistence.Master;

/// <param name="From">First day (Vietnam time) the contract was created, inclusive.</param>
/// <param name="To">Last day (Vietnam time) the contract was created, inclusive.</param>
public sealed record ProgressFilter(
    string? Search = null,
    long? OwnerId = null,
    string? Stage = null,
    int? WaitingDays = null,
    bool Mine = false,
    int Page = 1,
    DateOnly? From = null,
    DateOnly? To = null,
    bool Recent = false,
    string? Sort = null,
    bool Desc = false
);

/// <param name="CanDelete">A rejected or cancelled contract this employee may remove for good (ContractHardDelete).</param>
public sealed record ProgressRow(
    long Id,
    string Code,
    string Name,
    string Customer,
    long OwnerId,
    string Owner,
    string Stage,
    string Department,
    DateTime? EnteredAt,
    string? LastActor,
    bool NeedsMe,
    int Status = 0,
    bool CanDelete = false,
    DateTime? CreatedAt = null,
    int DocumentType = 1
);

public sealed record ProgressPage(
    List<ProgressRow> Items,
    int Total,
    int Page,
    int PageSize,
    Dictionary<string, int> Counts,
    DateTime ServerTime,
    int SentCount = 0
);

public sealed class ContractProgressService(MasterDbContext db)
{
    public async Task<ProgressPage> List(ProgressFilter filter, InternalUser actor, CancellationToken ct)
    {
        InternalDraftService.RequireAccess(actor, actor.Id);
        if (filter.Page < 1 || filter.Page > 1000000 || filter.WaitingDays < 0 || filter.WaitingDays > 36500)
            throw new ArgumentException("Bộ lọc không hợp lệ.");
        if (filter.From > filter.To)
            throw new ArgumentException("“Từ ngày” phải trước hoặc bằng “Đến ngày”.");
        var query =
            from doc in db.ContractDocuments.AsNoTracking()
            join version in db.ContractVersions on doc.ContractDocumentCurrentVersionId equals version.ContractVersionId
            join employee in db.Employees on doc.EmployeeId equals employee.EmployeeId
            join customer in db.Customers on doc.CustomerId equals (long?)customer.CustomerId
            where
                doc.TenantId == null
                && doc.ContractDocumentType != QuotationDocumentService.DocumentType
                && (actor.CanManageContractWorkflow || doc.EmployeeId == actor.Id)
                && db.ContractDynamicValues.Any(v =>
                    v.ContractDocumentId == doc.ContractDocumentId
                    && v.ContractVersionId == doc.ContractDocumentCurrentVersionId
                    && v.FieldKey == InternalRepository.SnapshotKey
                )
            select new
            {
                doc,
                version,
                employee.EmployeeDisplayName,
                customer.CustomerDisplayName,
                customer.CustomerPersonalPhone,
                customer.CustomerEmail,
            };
        if (filter.OwnerId.HasValue)
            query = query.Where(x => x.doc.EmployeeId == filter.OwnerId);
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = filter.Search.Trim();
            // Also the customer's legal entities: their names and tax codes.
            query = query.Where(x =>
                x.doc.ContractDocumentName.Contains(search)
                || x.doc.ContractDocumentCode!.Replace("Đ", "D").Replace("đ", "d").Contains(ContractCodeText.Plain(search))
                || x.CustomerDisplayName.Contains(search)
                || db.CustomerBusinesses.Any(b =>
                    b.CustomerId == x.doc.CustomerId
                    && (b.CustomerBusinessCompanyTaxIdentifier.Contains(search) || b.CustomerBusinessLegalName.Contains(search))
                )
            );
        }
        // Dates are stored in UTC; the filter is in Vietnam days (UTC+7).
        if (filter.From is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue).AddHours(-7);
            query = query.Where(x => x.doc.CreatedDate >= start);
        }
        if (filter.To is { } to)
        {
            var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(-7);
            query = query.Where(x => x.doc.CreatedDate < end);
        }
        var source = await query.ToListAsync(ct);
        var ids = source.Select(x => x.doc.ContractDocumentId).ToArray();
        // A finished contract (4 to 7) is at its last step whatever its content and approvals say: these are read for the open ones
        // only, so the list does not slow down as signed contracts pile up.
        var open = source.Where(x => !Finished(x.doc.ContractDocumentStatus)).ToList();
        var openIds = open.Select(x => x.doc.ContractDocumentId).ToArray();
        var openVersions = open.Select(x => x.version.ContractVersionId).ToArray();
        var snapshots = await db
            .ContractDynamicValues.AsNoTracking()
            .Where(x => openVersions.Contains(x.ContractVersionId) && x.FieldKey == InternalRepository.SnapshotKey)
            .ToDictionaryAsync(x => x.ContractVersionId, x => x.FieldValue, ct);
        var approvals = await db
            .ContractApprovalRequests.AsNoTracking()
            .Where(x => openIds.Contains(x.ContractDocumentId) && x.InternalStage != null)
            .ToListAsync(ct);
        var sent = (
            await db
                .ContractReviewRequests.AsNoTracking()
                .Where(r => ids.Contains(r.ContractDocumentId))
                .Select(r => r.ContractDocumentId)
                .Distinct()
                .ToListAsync(ct)
        ).ToHashSet();
        var reviews = await db.ContractReviewRequests.AsNoTracking().Where(x => openVersions.Contains(x.ContractVersionId)).ToListAsync(ct);
        var pendingPaper = await (
            from file in db.ContractDocumentFiles
            join evidence in db.ContractSignedEvidences on file.ContractDocumentFileId equals evidence.ContractDocumentFileId
            where
                file.ContractVersionId.HasValue
                && openVersions.Contains(file.ContractVersionId.Value)
                && file.ContractDocumentFileRole == Domain.Internal.Scans.ContractDocumentFileRoles.SignedPaper
                && evidence.ContractSignedEvidenceStatus == (int)Domain.Internal.Scans.SignedEvidenceStatus.PendingReview
            group evidence by (file.ContractVersionId ?? 0L) into files
            select new { Version = files.Key, Uploaded = files.Max(e => e.UploadedAt) }
        ).ToDictionaryAsync(x => x.Version, x => x.Uploaded, ct);
        var stringIds = openIds.Select(x => x.ToString()).ToArray();
        var creationAudits = (
            await db
                .AuditLogs.AsNoTracking()
                .Where(a => a.EntityName == "CONTRACT_DOCUMENTS" && a.ActionType == "CREATE" && stringIds.Contains(a.EntityId!))
                .OrderBy(a => a.AuditLogId)
                .Select(a => new { a.EntityId, a.NewData })
                .ToListAsync(ct)
        )
            .GroupBy(a => a.EntityId!)
            .ToDictionary(g => g.Key, g => g.First().NewData);
        var steps = await LastSteps(openIds, ct);
        var now = DateTime.UtcNow;
        var rows = new List<ProgressRow>();
        foreach (var item in source)
        {
            var doc = item.doc;
            var version = item.version;
            var approval = approvals
                .Where(x => x.ContractDocumentId == doc.ContractDocumentId && x.ContractVersionId == version.ContractVersionId)
                .MaxBy(x => x.ContractApprovalRequestId);
            var review = reviews.Where(x => x.ContractVersionId == version.ContractVersionId).MaxBy(x => x.ContractReviewRequestId);
            // The former Sếp turn before sending no longer exists: a request left there counts as approved.
            var stage = approval?.InternalStage is "DIRECTOR" ? "APPROVED" : approval?.InternalStage ?? "DRAFT";
            var step = steps.GetValueOrDefault((doc.ContractDocumentId, version.ContractVersionVersionNo));
            DateTime? entered = step?.At;
            string? lastActor = step?.Actor;
            if (stage == "DRAFT")
            {
                var hasIssuedNumber =
                    doc.ContractDocumentCode?.StartsWith("HD-") == true
                    || snapshots.GetValueOrDefault(version.ContractVersionId)?.Contains("\"contractNumber\":", StringComparison.Ordinal)
                        == true;
                entered = version.ContractVersionVersionNo > 1 || hasIssuedNumber ? version.ContractVersionCreatedDate : null;
            }
            if (review is not null && version.ContractVersionIslocked)
            {
                stage = review.ContractReviewRequestStatus switch
                {
                    "SENT" or "VIEWED" => "CUSTOMER",
                    "CHANGES_REQUESTED" or "REJECTED" => "CHANGES",
                    "APPROVED" => doc.ContractDocumentStatus == ContractDocumentStatus.PendingApproval ? "FINAL_CHECK" : "SIGNATURE",
                    _ => stage,
                };
                entered = stage == "CUSTOMER" ? review.SentAt : review.RespondedAt;
            }
            // Finished contracts: signed ones, and failed ones (cancelled, rejected) that can be deleted for good.
            if (Finished(doc.ContractDocumentStatus))
            {
                stage = doc.ContractDocumentStatus switch
                {
                    6 => "CANCELLED",
                    7 => "REJECTED",
                    _ => "SIGNED",
                };
                entered = null;
            }
            if (
                stage == "SIGNATURE"
                && snapshots
                    .GetValueOrDefault(version.ContractVersionId)
                    ?.Contains(InternalDraftPolicy.PartyTypeMarker("BUSINESS")!, StringComparison.Ordinal) == true
            )
            {
                stage = "PAPER_SIGNATURE";
                if (pendingPaper.TryGetValue(version.ContractVersionId, out var uploaded))
                {
                    stage = "PAPER_REVIEW";
                    entered = uploaded;
                }
            }
            var content = snapshots.TryGetValue(version.ContractVersionId, out var snapshot)
                ? JsonSerializer.Deserialize<DraftContent>(snapshot, InternalRepository.Json)
                : null;
            var directorOrigin = content?.DirectorOrigin == true;
            var officeOrigin =
                content is not null
                && !directorOrigin
                && InternalRepository.ResolveOfficeOrigin(
                    content.OfficeOrigin,
                    creationAudits.GetValueOrDefault(doc.ContractDocumentId.ToString())
                );
            var officeReady =
                officeOrigin
                && stage == "DRAFT"
                && InternalRepository.OfficeSendBlockedReason(
                    content!,
                    doc.ContractDocumentStatus,
                    review?.ContractReviewRequestStatus,
                    version.ContractVersionIslocked,
                    item.CustomerPersonalPhone,
                    item.CustomerEmail
                )
                    is null;
            if (officeReady)
                stage = "OFFICE_SEND";
            var owner = doc.EmployeeId == actor.Id;
            var department = stage switch
            {
                "OFFICE" or "RETURNED" or "OFFICE_SEND" or "PAPER_REVIEW" or "FINAL_CHECK" => "Hành chính",
                "DIRECTOR" => "Sếp",
                "CUSTOMER" => "Khách hàng",
                "SIGNATURE" => "Các bên ký",
                "PAPER_SIGNATURE" => "Hai bên ký giấy",
                "SIGNED" => "Đã ký",
                "CANCELLED" or "REJECTED" => "Đã đóng",
                _ => directorOrigin ? "Sếp"
                : officeOrigin ? "Hành chính"
                : "Sale",
            };
            var mine = stage switch
            {
                "OFFICE" or "RETURNED" or "PAPER_REVIEW" or "FINAL_CHECK" => actor.CanReviewLegal,
                "DIRECTOR" => actor.CanApprove,
                "OFFICE_SEND" => actor.CanReviewLegal && owner,
                "DRAFT" or "CHANGES" when directorOrigin => actor.CanApprove && owner,
                "DRAFT" or "CHANGES" when officeOrigin => actor.CanReviewLegal && owner,
                "DRAFT" or "APPROVED" or "CHANGES" => !officeOrigin && !directorOrigin && actor.CanWrite && owner,
                "PAPER_SIGNATURE" => actor.CanReviewLegal || actor.CanApprove || (actor.CanWrite && owner),
                _ => false,
            };
            if (
                filter.Mine && !mine
                || filter.WaitingDays.HasValue && (entered is null || now - entered < TimeSpan.FromDays(filter.WaitingDays.Value))
            )
                continue;
            rows.Add(
                new(
                    doc.ContractDocumentId,
                    doc.ContractDocumentCode ?? "",
                    doc.ContractDocumentName,
                    item.CustomerDisplayName,
                    doc.EmployeeId,
                    item.EmployeeDisplayName,
                    stage,
                    department,
                    entered,
                    lastActor,
                    mine,
                    doc.ContractDocumentStatus,
                    ContractHardDelete.CanDelete(doc.ContractDocumentStatus)
                        && (actor.CanManageContractWorkflow || (actor.CanWrite && owner)),
                    doc.CreatedDate,
                    doc.ContractDocumentType
                )
            );
        }
        var counts = rows.GroupBy(x => x.Stage).ToDictionary(x => x.Key, x => x.Count());
        var sentCount = rows.Count(r => sent.Contains(r.Id));
        if (filter.Stage == "SENT")
            rows = rows.Where(r => sent.Contains(r.Id)).ToList();
        else if (!string.IsNullOrEmpty(filter.Stage))
            rows = rows.Where(x => x.Stage == filter.Stage).ToList();
        // Sort by a column of the list (Quản lý hợp đồng); without one, the oldest waiting step first.
        Func<ProgressRow, object?>? key = filter.Sort switch
        {
            "name" => x => x.Name,
            "customer" => x => x.Customer,
            "owner" => x => x.Owner,
            "stage" => x => x.Stage,
            "department" => x => x.Department,
            "updated" => x => x.EnteredAt ?? x.CreatedAt,
            "created" => x => x.CreatedAt,
            _ => null,
        };
        var vi = StringComparer.Create(new System.Globalization.CultureInfo("vi-VN"), true);
        var byValue = Comparer<object?>.Create(
            (a, b) => a is string x && b is string y ? vi.Compare(x, y) : Comparer<object?>.Default.Compare(a, b)
        );
        var ordered =
            filter.Recent ? rows.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            : key is null ? rows.OrderBy(x => x.EnteredAt == null).ThenBy(x => x.EnteredAt).ThenBy(x => x.Id)
            : filter.Desc ? rows.OrderByDescending(key, byValue).ThenByDescending(x => x.Id)
            : rows.OrderBy(key, byValue).ThenBy(x => x.Id);
        var pageSize = filter.Recent ? 5 : 10;
        var items = ordered.Skip((filter.Page - 1) * pageSize).Take(pageSize).ToList();
        var finished = items.Where(x => Finished(x.Status)).Select(x => x.Id).ToHashSet();
        if (finished.Count > 0)
        {
            var closing = await LastSteps([.. finished], ct);
            var numbers = source
                .Where(x => finished.Contains(x.doc.ContractDocumentId))
                .ToDictionary(x => x.doc.ContractDocumentId, x => x.version.ContractVersionVersionNo);
            items = items.ConvertAll(x =>
                finished.Contains(x.Id) ? x with { LastActor = closing.GetValueOrDefault((x.Id, numbers[x.Id]))?.Actor } : x
            );
        }
        return new(items, rows.Count, filter.Page, pageSize, counts, now, sentCount);
    }

    /// <summary>Signed, completed, cancelled or rejected: nothing is waited for any more.</summary>
    private static bool Finished(int status) => status is 4 or 5 or 6 or 7;

    private sealed record InternalStep(DateTime At, string Actor);

    /// <summary>The last time each version of these contracts was sent, approved or returned inside the company, and by whom.</summary>
    private async Task<Dictionary<(long Document, long Version), InternalStep>> LastSteps(long[] ids, CancellationToken ct)
    {
        var entities = ids.Select(x => x.ToString()).ToArray();
        var events = await (
            from audit in db.AuditLogs.AsNoTracking()
            join employee in db.Employees on audit.ActorId equals (long?)employee.EmployeeId
            where
                audit.EntityName == "CONTRACT_INTERNAL_APPROVAL"
                && entities.Contains(audit.EntityId!)
                && audit.NewData != null
                && (audit.ActionType == "SUBMIT" || audit.ActionType == "APPROVE" || audit.ActionType == "RETURN")
            orderby audit.AuditLogId
            select new
            {
                audit.EntityId,
                audit.NewData,
                audit.CreatedAt,
                employee.EmployeeDisplayName,
            }
        ).ToListAsync(ct);
        var last = new Dictionary<(long, long), InternalStep>();
        foreach (var x in events)
        {
            using var data = JsonDocument.Parse(x.NewData!);
            if (data.RootElement.TryGetProperty("version", out var version))
                last[(long.Parse(x.EntityId!), version.GetInt64())] = new(x.CreatedAt, x.EmployeeDisplayName);
        }
        return last;
    }
}
