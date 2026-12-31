using ContractManagement.Application.Features.Internal.Scans;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Infrastructure.Persistence.Master;

/// <summary>Tells Hành chính (who records paper copies) once when a customer has not sent the paper copies back in time.</summary>
public sealed class PaperReturnReminders(MasterDbContext db)
{
    public const string OverdueEvent = "PAPER_RETURN_OVERDUE";

    /// <summary>Sends each overdue notice not sent yet; the event key (document + deadline) makes a rerun send nothing twice.</summary>
    public async Task<int> SendDue(DateOnly today, CancellationToken ct)
    {
        var candidates = await db
            .ContractDocuments.AsNoTracking()
            .Where(d =>
                d.TenantId == null
                && d.PrintedCopies != null
                && d.SentCopies > 0
                && d.SentDate != null
                && (
                    d.ContractDocumentStatus == ContractDocumentStatus.PendingSignature
                    || d.ContractDocumentStatus == ContractDocumentStatus.Signed
                    || d.ContractDocumentStatus == ContractDocumentStatus.Completed
                )
            )
            .ToListAsync(ct);
        var overdue = candidates
            .Select(d => (Document: d, Days: d.ReturnDays ?? PaperCopyPolicy.DefaultReturnDays))
            .Where(c =>
                PaperCopyPolicy.DaysLeft(
                    c.Document.SentCopies,
                    c.Document.SentDate,
                    c.Days,
                    c.Document.ExpectedReturnCopies ?? 0,
                    c.Document.ReturnedCopies,
                    c.Document.PaperItems,
                    today
                ) < 0
            )
            .ToList();
        if (overdue.Count == 0)
            return 0;

        var recipients = await (
            from er in db.EmployeeRoles
            join r in db.SystemRoles on er.SystemRoleId equals r.SystemRoleId
            join rp in db.SystemRolePermissions on r.SystemRoleId equals rp.SystemRoleId
            join p in db.SystemPermissions on rp.SystemPermissionId equals p.SystemPermissionId
            join e in db.Employees on er.EmployeeId equals e.EmployeeId
            where p.SystemPermissionCode == SigningPermissions.Upload && r.SystemRoleStatus == "ACTIVE" && e.EmployeeStatus == "ACTIVE"
            select er.EmployeeId
        )
            .Distinct()
            .ToListAsync(ct);
        var sent = 0;
        foreach (var (document, days) in overdue)
        {
            var due = document.SentDate!.Value.AddDays(days);
            var key = $"paper-return:{document.ContractDocumentId}:{due:yyyyMMdd}";
            if (await db.Notifications.AnyAsync(n => n.NotificationEventkey == key, ct))
                continue;

            var code = document.ContractDocumentCode ?? $"HD-{document.ContractDocumentId}";
            var missing = new List<string>();
            var contractMissing = (document.ExpectedReturnCopies ?? 0) - document.ReturnedCopies;
            if (contractMissing > 0)
                missing.Add($"{contractMissing} bản hợp đồng");
            missing.AddRange(
                (document.PaperItems ?? [])
                    .Where(i => i.Returned < i.ExpectedReturn)
                    .Select(i => $"{i.ExpectedReturn - i.Returned} {i.Name}")
            );
            var body =
                $"{document.ContractDocumentName} — gửi khách ngày {document.SentDate:dd/MM/yyyy}, hạn nhận lại {due:dd/MM/yyyy}. Còn thiếu: {string.Join(", ", missing)}.";
            var now = DateTime.UtcNow;
            var notification = new Notification
            {
                NotificationEventkey = key,
                NotificationModulecode = "CONTRACT",
                NotificationEventcode = OverdueEvent,
                NotificationSubjecttype = ContractExpiryReminders.DocumentKind,
                NotificationSubjectid = document.ContractDocumentId,
                NotificationTitle = $"Quá hạn nhận lại bản giấy {code}",
                NotificationBody = body.Length > 1000 ? body[..1000] : body,
                NotificationCreatedatutc = now,
            };
            db.Notifications.Add(notification);
            await db.SaveChangesAsync(ct);
            foreach (var employee in recipients)
                db.NotificationRecipients.Add(
                    new NotificationRecipient
                    {
                        NotificationId = notification.NotificationId,
                        EmployeeId = employee,
                        NotificationRecipientCreatedatutc = now,
                    }
                );
            await db.SaveChangesAsync(ct);
            sent++;
        }
        return sent;
    }
}
