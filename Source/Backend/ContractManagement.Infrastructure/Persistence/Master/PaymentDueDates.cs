using ContractManagement.Domain.Entities.Master;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Infrastructure.Persistence.Master;

/// <summary>Where a payment stands today. Paid always wins, whatever the due date.</summary>
public static class PaymentState
{
    public const string Paid = "PAID",
        Overdue = "OVERDUE",
        DueSoon = "DUE_SOON",
        WaitingHandover = "WAITING_HANDOVER",
        NotDue = "NOT_DUE",
        NoDate = "NO_DATE";

    /// <summary>Contract level only: every installment is paid, or the contract has no payment schedule.</summary>
    public const string Collected = "COLLECTED",
        NoSchedule = "NO_SCHEDULE";

    /// <summary>What an unpaid contract shows first.</summary>
    public static readonly string[] Priority = [Overdue, DueSoon, WaitingHandover, NotDue, NoDate];
}

/// <summary>
/// Due dates of the payment schedule after signing. Days are calendar days, as the printed contract says ("ngày lịch"),
/// and every date is a Vietnam day (UTC+7).
/// </summary>
public static class PaymentDueDates
{
    public const int Signed = 1,
        Handover = 2,
        DueSoonDays = 7;

    public static DateOnly VietnamDay(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(7));

    public static void SetAnchor(ContractPaymentMilestone milestone, DateOnly anchor, DateTime now)
    {
        milestone.ContractPaymentMilestoneAnchordate = anchor;
        milestone.ContractPaymentMilestoneDuedate = anchor.AddDays(milestone.ContractPaymentMilestoneDueoffsetdays);
        milestone.UpdatedAt = now;
    }

    /// <summary>Both sides have signed: installments counted from the signing date get their due date. The caller saves, in its own transaction.</summary>
    public static async Task OnSigned(
        MasterDbContext db,
        long documentId,
        long versionId,
        DateTime signDate,
        DateTime now,
        CancellationToken ct
    )
    {
        var day = VietnamDay(signDate);
        foreach (
            var milestone in await db
                .ContractPaymentMilestones.Where(m =>
                    m.ContractDocumentId == documentId && m.ContractVersionId == versionId && m.ContractPaymentMilestoneDueanchor == Signed
                )
                .ToListAsync(ct)
        )
            SetAnchor(milestone, day, now);
    }

    public static string State(bool paid, int anchor, DateOnly? due, DateOnly today) =>
        paid ? PaymentState.Paid
        : due is null
            ? anchor == Handover ? PaymentState.WaitingHandover
                : PaymentState.NoDate
        : today > due ? PaymentState.Overdue
        : today >= due.Value.AddDays(-DueSoonDays) ? PaymentState.DueSoon
        : PaymentState.NotDue;

    public static int DaysOverdue(string state, DateOnly? due, DateOnly today) =>
        state == PaymentState.Overdue ? today.DayNumber - due!.Value.DayNumber : 0;

    /// <summary>The contract follows its most urgent unpaid installment.</summary>
    public static string ContractState(IReadOnlyCollection<string> installments) =>
        installments.Count == 0
            ? PaymentState.NoSchedule
            : PaymentState.Priority.FirstOrDefault(installments.Contains) ?? PaymentState.Collected;
}
