using System.Text.Json;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Infrastructure.Persistence.Master;

/// <param name="Method">PAPER: printed and stamped; ELECTRONIC: signed online; null: both.</param>
public sealed record AfterSigningFilter(
    string? Search = null,
    string? State = null,
    long? OwnerId = null,
    int Page = 1,
    long? DocumentId = null,
    string? Method = null
);

public sealed record AfterSigningInstallment(
    long Id,
    string Title,
    decimal Amount,
    DateOnly? DueDate,
    string State,
    int DaysOverdue,
    DateTime? PaidAt
);

public sealed record HandoverChange(DateTime At, string By, DateOnly? OldDate, DateOnly NewDate, string? Note, string? Reason);

/// <param name="Next">The most urgent unpaid installment, or null.</param>
/// <param name="NeedsHandover">At least one installment is counted from the handover date.</param>
public sealed record AfterSigningRow(
    long DocumentId,
    long VersionId,
    string Code,
    string Name,
    string Customer,
    string Owner,
    decimal Total,
    string Currency,
    decimal Paid,
    decimal Remaining,
    string State,
    AfterSigningInstallment? Next,
    DateOnly? SignedOn,
    DateOnly? EffectiveOn,
    bool NeedsHandover,
    DateOnly? HandoverOn,
    DateOnly? ExpireOn,
    List<AfterSigningInstallment> Installments
)
{
    public List<HandoverChange> HandoverChanges { get; init; } = [];
    public long VersionNo { get; init; }
    public bool PaperSigned { get; init; }

    /// <summary>This employee may open the signed PDF: a Sale manager lists every contract but opens only their own.</summary>
    public bool CanOpenSigned { get; init; }

    /// <summary>Signed by OTP: its printed copy with the red seal is filed, or may still be added.</summary>
    public bool HasPaperCopy { get; init; }
    public bool CanAddPaperCopy { get; init; }
}

public sealed record AfterSigningPage(List<AfterSigningRow> Items, int Total, int Page, int PageSize, Dictionary<string, int> Counts);

/// <param name="Previous">The handover date the employee saw, so two people do not overwrite each other.</param>
/// <param name="Reason">Required when a recorded date is changed.</param>
public sealed record HandoverInput(DateOnly? Date, string? Note = null, string? Reason = null, DateOnly? Previous = null);

/// <summary>Signed contracts over time: handover, payments due and received, expiry. Reading never writes.</summary>
public sealed class ContractAfterSigningService(MasterDbContext db)
{
    private const int Size = 10;
    private const string Entity = "CONTRACT_VERSION",
        Recorded = "HANDOVER_RECORDED",
        Changed = "HANDOVER_CHANGED";

    private sealed record HandoverAudit(DateOnly? Date, string? Note = null, string? Reason = null);

    public async Task<AfterSigningPage> List(AfterSigningFilter filter, InternalUser actor, DateOnly today, CancellationToken ct)
    {
        InternalDraftService.RequireAccess(actor, actor.Id);
        if (filter.Page is < 1 or > 1000000 || filter.Method is not (null or "" or "PAPER" or "ELECTRONIC"))
            throw new ArgumentException("Bộ lọc không hợp lệ.");
        var query =
            from v in CustomerSigningService.CompletedVersions(db)
            join d in db.ContractDocuments on v.ContractDocumentId equals d.ContractDocumentId
            join c in db.Customers on d.CustomerId equals c.CustomerId
            join e in db.Employees on d.EmployeeId equals e.EmployeeId
            where
                d.TenantId == null
                && (actor.CanManageContractWorkflow || d.EmployeeId == actor.Id)
                && d.ContractDocumentStatus != ContractDocumentStatus.Cancelled
                && d.ContractDocumentStatus != ContractDocumentStatus.Rejected
            select new
            {
                v,
                d,
                Customer = c.CustomerDisplayName,
                Owner = e.EmployeeDisplayName,
            };
        if (filter.DocumentId is { } document)
            query = query.Where(x => x.d.ContractDocumentId == document);
        if (filter.OwnerId is { } owner)
            query = query.Where(x => x.d.EmployeeId == owner);
        if (filter.Search?.Trim() is { Length: > 0 } term)
            query = query.Where(x =>
                x.d.ContractDocumentName.Contains(term)
                || x.d.ContractDocumentCode!.Replace("Đ", "D").Replace("đ", "d").Contains(ContractCodeText.Plain(term))
                || x.Customer.Contains(term)
            );
        // One row per contract: its last signed version.
        var source = (await query.ToListAsync(ct))
            .GroupBy(x => x.d.ContractDocumentId)
            .Select(g => g.MaxBy(x => x.v.ContractVersionVersionNo)!)
            .ToList();
        var all = source.Select(x => x.v.ContractVersionId).ToArray();
        var paper = (
            await CustomerSigningService
                .AcceptedPaperFiles(db)
                .Where(f => f.ContractVersionId != null && all.Contains(f.ContractVersionId.Value))
                .Select(f => f.ContractVersionId!.Value)
                .ToListAsync(ct)
        ).ToHashSet();
        // Both parties signed by OTP: a stamped copy filed afterwards does not make it a paper signing.
        var online = (
            await db
                .ContractElectronicSignatures.AsNoTracking()
                .Where(s => all.Contains(s.ContractVersionId) && s.ContractElectronicStatus == 1)
                .GroupBy(s => s.ContractVersionId)
                .Where(g => g.Any(s => s.ContractElectronicPartytype == 1) && g.Any(s => s.ContractElectronicPartytype == 2))
                .Select(g => g.Key)
                .ToListAsync(ct)
        ).ToHashSet();
        bool IsPaper(long version) => paper.Contains(version) && !online.Contains(version);
        if (!string.IsNullOrEmpty(filter.Method))
            source = source.Where(x => IsPaper(x.v.ContractVersionId) == (filter.Method == "PAPER")).ToList();
        var versions = source.Select(x => x.v.ContractVersionId).ToArray();
        var schedule = (
            await db
                .ContractPaymentMilestones.AsNoTracking()
                .Where(m => versions.Contains(m.ContractVersionId))
                .OrderBy(m => m.ContractPaymentMilestoneDisplayorder)
                .ThenBy(m => m.ContractPaymentMilestoneId)
                .ToListAsync(ct)
        ).ToLookup(m => (m.ContractDocumentId, m.ContractVersionId));
        // Old contracts may have no signing date on the version; the last signature then tells it.
        var signedAt = await db
            .ContractElectronicSignatures.AsNoTracking()
            .Where(s => versions.Contains(s.ContractVersionId) && s.ContractElectronicStatus == 1)
            .GroupBy(s => s.ContractVersionId)
            .Select(g => new { g.Key, At = g.Max(s => s.ContractElectronicSignedat) })
            .ToDictionaryAsync(x => x.Key, x => x.At, ct);

        var rows = source
            .Select(x =>
            {
                var milestones = schedule[(x.d.ContractDocumentId, x.v.ContractVersionId)].ToList();
                var items = milestones.Select((m, i) => Installment(m, i, today)).ToList();
                var state = PaymentDueDates.ContractState(items.Select(i => i.State).ToList());
                var handover = milestones.Where(m => m.ContractPaymentMilestoneDueanchor == PaymentDueDates.Handover).ToList();
                var paid = items.Where(i => i.State == PaymentState.Paid).Sum(i => i.Amount);
                return new AfterSigningRow(
                    x.d.ContractDocumentId,
                    x.v.ContractVersionId,
                    x.d.ContractDocumentCode ?? "",
                    x.d.ContractDocumentName,
                    x.Customer,
                    x.Owner,
                    x.v.ContractVersionTotalamount,
                    x.v.ContractVersionCurrencycode,
                    paid,
                    items.Sum(i => i.Amount) - paid,
                    state,
                    items.Where(i => i.State == state).OrderBy(i => i.DueDate).FirstOrDefault(),
                    Day(x.v.ContractVersionSigndate ?? signedAt.GetValueOrDefault(x.v.ContractVersionId)),
                    PlainDay(x.v.ContractVersionEffectiveDate),
                    handover.Count > 0,
                    handover.Select(m => m.ContractPaymentMilestoneAnchordate).FirstOrDefault(d => d != null),
                    PlainDay(x.v.ContractVersionExpireDate),
                    items
                )
                {
                    VersionNo = x.v.ContractVersionVersionNo,
                    PaperSigned = IsPaper(x.v.ContractVersionId),
                    HasPaperCopy = online.Contains(x.v.ContractVersionId) && paper.Contains(x.v.ContractVersionId),
                    CanAddPaperCopy = online.Contains(x.v.ContractVersionId) && !paper.Contains(x.v.ContractVersionId),
                    CanOpenSigned = actor.CanCheck || actor.CanApprove || x.d.EmployeeId == actor.Id,
                };
            })
            .ToList();
        var counts = rows.GroupBy(r => r.State).ToDictionary(g => g.Key, g => g.Count());
        if (!string.IsNullOrEmpty(filter.State))
            rows = rows.Where(r => r.State == filter.State).ToList();
        // Most urgent first, then the nearest due date, then the latest signed.
        var page = rows.OrderBy(r => Array.IndexOf(PaymentState.Priority, r.State) is var rank and >= 0 ? rank : int.MaxValue)
            .ThenBy(r => r.Next?.DueDate ?? DateOnly.MaxValue)
            .ThenByDescending(r => r.SignedOn)
            .ThenByDescending(r => r.DocumentId)
            .Skip((filter.Page - 1) * Size)
            .Take(Size)
            .ToList();
        var changes = await Changes(page.Where(r => r.HandoverOn != null).Select(r => r.VersionId.ToString()).ToArray(), ct);
        return new(
            page.Select(r => r with { HandoverChanges = changes[r.VersionId.ToString()].ToList() }).ToList(),
            rows.Count,
            filter.Page,
            Size,
            counts
        );
    }

    /// <summary>
    /// The one handover (acceptance) date of a signed contract: every installment counted from it gets its due date.
    /// What was already paid stays paid.
    /// </summary>
    public async Task RecordHandover(
        InternalUser actor,
        long documentId,
        long versionId,
        HandoverInput input,
        DateTime now,
        CancellationToken ct
    )
    {
        if (!actor.CanCheck)
            throw new InternalAppException(403, "Chỉ Hành chính được ghi nhận ngày bàn giao.");
        if (input.Date is not { } date)
            throw new ArgumentException("Nhập ngày bàn giao.");
        var note = Text(input.Note, "Ghi chú");
        var reason = Text(input.Reason, "Lý do");
        if (date > PaymentDueDates.VietnamDay(now))
            throw new ArgumentException("Ngày bàn giao không được sau hôm nay.");
        await ReviewData.InTransaction(
            db,
            async () =>
            {
                var version = await (
                    from v in CustomerSigningService.CompletedVersions(db)
                    join d in db.ContractDocuments on v.ContractDocumentId equals d.ContractDocumentId
                    where
                        d.TenantId == null
                        && d.ContractDocumentId == documentId
                        && v.ContractVersionId == versionId
                        && d.ContractDocumentStatus != ContractDocumentStatus.Cancelled
                        && d.ContractDocumentStatus != ContractDocumentStatus.Rejected
                    select v
                ).SingleOrDefaultAsync(ct) ?? throw new InternalAppException(404, "Không tìm thấy hợp đồng đã ký.");
                var signed = Day(
                    version.ContractVersionSigndate
                        ?? await db
                            .ContractElectronicSignatures.Where(s => s.ContractVersionId == versionId && s.ContractElectronicStatus == 1)
                            .MaxAsync(s => s.ContractElectronicSignedat, ct)
                );
                if (date < signed)
                    throw new ArgumentException($"Ngày bàn giao không được trước ngày ký {signed:dd/MM/yyyy}.");
                var milestones = await db
                    .ContractPaymentMilestones.Where(m =>
                        m.ContractDocumentId == documentId
                        && m.ContractVersionId == versionId
                        && m.ContractPaymentMilestoneDueanchor == PaymentDueDates.Handover
                    )
                    .ToListAsync(ct);
                if (milestones.Count == 0)
                    throw new InternalAppException(409, "Hợp đồng không có đợt thanh toán nào tính từ ngày bàn giao.");
                var current = milestones.Select(m => m.ContractPaymentMilestoneAnchordate).FirstOrDefault(d => d != null);
                if (current != input.Previous)
                    throw new InternalAppException(409, "Ngày bàn giao vừa được người khác cập nhật. Tải lại rồi thử lại.");
                if (current == date)
                    throw new ArgumentException("Ngày bàn giao không thay đổi.");
                if (current != null && reason is null)
                    throw new ArgumentException("Nhập lý do sửa ngày bàn giao.");
                // The row version of each installment is checked on save: a change made meanwhile gives 409.
                foreach (var milestone in milestones)
                    PaymentDueDates.SetAnchor(milestone, date, now);
                db.AuditLogs.Add(
                    new AuditLog
                    {
                        ActionType = current is null ? Recorded : Changed,
                        EntityName = Entity,
                        EntityId = versionId.ToString(),
                        ActorType = "EMPLOYEE",
                        ActorId = actor.Id,
                        CreatedAt = now,
                        OldData = current is null ? null : JsonSerializer.Serialize(new HandoverAudit(current), InternalRepository.Json),
                        NewData = JsonSerializer.Serialize(
                            new HandoverAudit(date, note, current is null ? null : reason),
                            InternalRepository.Json
                        ),
                    }
                );
                await db.SaveChangesAsync(ct);
                return true;
            },
            ct
        );
    }

    private async Task<ILookup<string, HandoverChange>> Changes(string[] versions, CancellationToken ct)
    {
        var logs =
            versions.Length == 0
                ? []
                : await (
                    from a in db.AuditLogs.AsNoTracking()
                    where a.EntityName == Entity && versions.Contains(a.EntityId) && (a.ActionType == Recorded || a.ActionType == Changed)
                    orderby a.AuditLogId
                    select new
                    {
                        a,
                        By = db.Employees.Where(e => e.EmployeeId == a.ActorId).Select(e => e.EmployeeDisplayName).FirstOrDefault(),
                    }
                ).ToListAsync(ct);
        return logs.ToLookup(
            x => x.a.EntityId,
            x =>
            {
                var data = JsonSerializer.Deserialize<HandoverAudit>(x.a.NewData!, InternalRepository.Json)!;
                var old = x.a.OldData is null
                    ? null
                    : JsonSerializer.Deserialize<HandoverAudit>(x.a.OldData, InternalRepository.Json)!.Date;
                return new HandoverChange(x.a.CreatedAt, x.By ?? "—", old, data.Date!.Value, data.Note, data.Reason);
            }
        );
    }

    private static AfterSigningInstallment Installment(ContractPaymentMilestone m, int index, DateOnly today)
    {
        var state = PaymentDueDates.State(
            m.ContractPaymentMilestonePaymentstatus == 1,
            m.ContractPaymentMilestoneDueanchor,
            m.ContractPaymentMilestoneDuedate,
            today
        );
        return new(
            m.ContractPaymentMilestoneId,
            string.IsNullOrWhiteSpace(m.ContractPaymentMilestoneTitlevi) ? $"Đợt {index + 1}" : m.ContractPaymentMilestoneTitlevi,
            m.ContractPaymentMilestoneAmount,
            m.ContractPaymentMilestoneDuedate,
            state,
            PaymentDueDates.DaysOverdue(state, m.ContractPaymentMilestoneDuedate, today),
            m.ContractPaymentMilestonePaidat
        );
    }

    private static string? Text(string? value, string label)
    {
        value = value?.Trim();
        if (value?.Length > NoteLimits.MaxLength)
            throw new ArgumentException($"{label} tối đa {NoteLimits.MaxLength} ký tự.");
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static DateOnly? Day(DateTime? utc) => utc is { } at ? PaymentDueDates.VietnamDay(at) : null;

    /// <summary>Effective and expiry dates are plain days, not instants.</summary>
    private static DateOnly? PlainDay(DateTime? value) => value is { } at ? DateOnly.FromDateTime(at) : null;
}
