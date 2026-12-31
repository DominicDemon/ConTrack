using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ContractManagement.Tests.Infrastructure;

public sealed class ContractAfterSigningTests
{
    private static readonly DateOnly Today = new(2026, 12, 15);
    private static readonly DateTime Now = new(2026, 12, 15, 3, 0, 0, DateTimeKind.Utc);
    private static readonly InternalUser Office = new(9, "Office", "office", ["contract.check"]);
    private static readonly InternalUser Director = new(8, "Director", "director", ["contract.approve"]);

    private static InternalUser Sale(long id) => new(id, "Sale", "sale", ["draft.write"]);

    [Theory]
    [InlineData(false, 1, 23, "NOT_DUE", 0)] // 8 days left
    [InlineData(false, 1, 22, "DUE_SOON", 0)] // exactly 7 days left
    [InlineData(false, 1, 15, "DUE_SOON", 0)] // due today
    [InlineData(false, 1, 14, "OVERDUE", 1)]
    [InlineData(false, 2, 14, "OVERDUE", 1)]
    [InlineData(false, 2, 0, "WAITING_HANDOVER", 0)]
    [InlineData(false, 3, 0, "NO_DATE", 0)]
    [InlineData(true, 1, 1, "PAID", 0)] // paid wins over a past due date
    [InlineData(true, 2, 0, "PAID", 0)]
    public void InstallmentStateFollowsTheGivenDay(bool paid, int anchor, int day, string state, int overdue)
    {
        DateOnly? due = day == 0 ? null : new DateOnly(2026, 12, day);
        Assert.Equal(state, PaymentDueDates.State(paid, anchor, due, Today));
        Assert.Equal(overdue, PaymentDueDates.DaysOverdue(state, due, Today));
    }

    [Theory]
    [InlineData("OVERDUE", "PAID", "WAITING_HANDOVER", "DUE_SOON", "OVERDUE")]
    [InlineData("DUE_SOON", "NOT_DUE", "WAITING_HANDOVER", "DUE_SOON")]
    [InlineData("WAITING_HANDOVER", "PAID", "NOT_DUE", "WAITING_HANDOVER")]
    [InlineData("NOT_DUE", "NO_DATE", "NOT_DUE")]
    [InlineData("COLLECTED", "PAID", "PAID")]
    [InlineData("NO_SCHEDULE")]
    public void ContractStateIsTheMostUrgentUnpaidInstallment(string expected, params string[] installments) =>
        Assert.Equal(expected, PaymentDueDates.ContractState(installments));

    [Fact]
    public async Task SigningSetsDueDatesFromTheVietnamDay()
    {
        await using var db = Database();
        Contract(db, 1, 1, (1, 10, false), (2, 5, false), (3, 0, false));
        Contract(db, 2, 1, (1, 10, false));
        await db.SaveChangesAsync();
        // 23:30 in Vietnam on the 14th is still the 14th; 17:30 UTC is already the 15th there.
        await PaymentDueDates.OnSigned(db, 1, 1, new DateTime(2026, 12, 14, 16, 30, 0), Now, default);
        await PaymentDueDates.OnSigned(db, 2, 2, new DateTime(2026, 12, 14, 17, 30, 0), Now, default);
        await db.SaveChangesAsync();
        Assert.Equal((new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 24)), Dates(db, 1, 1));
        Assert.Equal((null, null), Dates(db, 1, 2));
        Assert.Equal((null, null), Dates(db, 1, 3));
        Assert.Equal((new DateOnly(2026, 12, 15), new DateOnly(2026, 12, 25)), Dates(db, 2, 1));
        // A paper contract keeps the day written on it (midnight, no time zone).
        Assert.Equal(new DateOnly(2026, 12, 1), PaymentDueDates.VietnamDay(new DateOnly(2026, 12, 1).ToDateTime(TimeOnly.MinValue)));
    }

    [Fact]
    public async Task HandoverDateIsRecordedOnceAndChangedOnlyWithAReason()
    {
        await using var db = Database();
        Contract(db, 1, 1, (1, 0, true), (2, 5, true), (2, 10, false));
        Contract(db, 2, 1, (1, 0, false));
        Contract(db, 3, 1, (2, 0, false));
        db
            .ContractElectronicSignatures.Local.Single(s => s.ContractDocumentId == 3 && s.ContractElectronicPartytype == 2)
            .ContractElectronicStatus = 0;
        await db.SaveChangesAsync();
        var service = new ContractAfterSigningService(db);
        Task Record(InternalUser user, HandoverInput input, long id = 1) => service.RecordHandover(user, id, id, input, Now, default);
        async Task Fails(int status, Func<Task> act) => Assert.Equal(status, (await Assert.ThrowsAsync<InternalAppException>(act)).Status);
        DateOnly first = new(2026, 12, 12),
            second = new(2026, 12, 13);

        await Fails(403, () => Record(Sale(1), new(first)));
        await Fails(403, () => Record(Director, new(first)));
        await Fails(409, () => Record(Office, new(first), 2));
        await Fails(404, () => Record(Office, new(first), 3));
        await Assert.ThrowsAsync<ArgumentException>(() => Record(Office, new((DateOnly?)null)));
        await Assert.ThrowsAsync<ArgumentException>(() => Record(Office, new(new DateOnly(2026, 12, 9)))); // signed on the 10th
        await Assert.ThrowsAsync<ArgumentException>(() => Record(Office, new(new DateOnly(2026, 12, 16)))); // tomorrow
        Assert.Empty(db.AuditLogs);

        await Record(Office, new(first, "Biên bản số 1"));
        Assert.Equal((first, new DateOnly(2026, 12, 22)), Dates(db, 1, 3));
        await Assert.ThrowsAsync<ArgumentException>(() => Record(Office, new(second, Previous: first)));
        await Fails(409, () => Record(Office, new(second, Reason: "Nhập nhầm")));
        await Record(Office, new(second, Reason: "Nhập nhầm", Previous: first));
        Assert.Equal((second, new DateOnly(2026, 12, 18)), Dates(db, 1, 2));
        Assert.Equal((second, new DateOnly(2026, 12, 23)), Dates(db, 1, 3));
        Assert.Equal((null, null), Dates(db, 1, 1));
        Assert.Equal(
            [1, 1, 0],
            db.ContractPaymentMilestones.Where(m => m.ContractDocumentId == 1)
                .OrderBy(m => m.ContractPaymentMilestoneDisplayorder)
                .Select(m => m.ContractPaymentMilestonePaymentstatus)
                .ToArray()
        );

        Assert.Equal(
            ["HANDOVER_RECORDED", "HANDOVER_CHANGED"],
            db.AuditLogs.OrderBy(a => a.AuditLogId).Select(a => a.ActionType).ToArray()
        );
        var row = Assert.Single((await service.List(new("HD-1"), Office, Today, default)).Items);
        Assert.Equal(second, row.HandoverOn);
        Assert.Equal(
            [new(Now, "Nhân viên 9", null, first, "Biên bản số 1", null), new(Now, "Nhân viên 9", first, second, null, "Nhập nhầm")],
            row.HandoverChanges
        );
    }

    [Fact]
    public async Task ListShowsOwnContractsMostUrgentFirstAndNeverWrites()
    {
        await using var db = Database();
        Contract(db, 1, 1, (3, 0, true), (3, 0, false));
        Contract(db, 2, 1, (3, 0, true));
        Contract(db, 3, 2, (3, 0, false));
        Contract(db, 4, 2, (2, 0, false));
        Contract(db, 5, 2);
        Due(1, 2, new(2026, 12, 20));
        Due(3, 1, new(2026, 12, 10));
        Contract(db, 6, 2, (3, 0, false));
        db.ContractDocuments.Local.Single(d => d.ContractDocumentId == 6).ContractDocumentStatus = 6;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = new ContractAfterSigningService(db);

        var all = await service.List(new(), Office, Today, default);
        Assert.Equal([3L, 1, 4, 5, 2], all.Items.Select(r => r.DocumentId));
        Assert.Equal(["OVERDUE", "DUE_SOON", "WAITING_HANDOVER", "NO_SCHEDULE", "COLLECTED"], all.Items.Select(r => r.State));
        Assert.Equal(5, all.Items[0].Next!.DaysOverdue);
        Assert.Equal((100m, 100m, "Đợt 2"), (all.Items[1].Paid, all.Items[1].Remaining, all.Items[1].Next!.Title));
        Assert.True(all.Items[2].NeedsHandover);
        Assert.Null(all.Items[4].Next);
        Assert.Equal([1L, 2], (await service.List(new(), Sale(1), Today, default)).Items.Select(r => r.DocumentId));
        Assert.Empty((await service.List(new(OwnerId: 2), Sale(1), Today, default)).Items);
        var late = await service.List(new(State: "OVERDUE"), Office, Today, default);
        Assert.Equal(3L, Assert.Single(late.Items).DocumentId);
        Assert.Equal(5, late.Counts.Values.Sum());
        Assert.Empty(db.ChangeTracker.Entries());
        await Assert.ThrowsAsync<InternalAppException>(() => service.List(new(), new InternalUser(1, "X", "x", []), Today, default));

        void Due(long id, int order, DateOnly day) =>
            db
                .ContractPaymentMilestones.Local.Single(m => m.ContractDocumentId == id && m.ContractPaymentMilestoneDisplayorder == order)
                .ContractPaymentMilestoneDuedate = day;
    }

    [Fact]
    public async Task ListTellsHowAContractWasSignedAndWhoMayOpenIt()
    {
        await using var db = Database();
        Contract(db, 1, 1);
        Contract(db, 2, 2);
        // Contract 2 is signed on paper: an accepted scan and no electronic signature.
        foreach (var s in db.ContractElectronicSignatures.Local.Where(s => s.ContractDocumentId == 2).ToList())
            db.ContractElectronicSignatures.Remove(s);
        db.ContractDocumentFiles.Add(
            new ContractDocumentFile
            {
                ContractDocumentFileId = 7,
                ContractDocumentId = 2,
                ContractVersionId = 2,
                ContractDocumentFileRole = 5,
                FileStorageFileid = 1,
            }
        );
        db.ContractSignedEvidences.Add(
            new ContractSignedEvidence
            {
                ContractDocumentFileId = 7,
                ContractSignedEvidenceStatus = 2,
                Rowversion = [1],
            }
        );
        await db.SaveChangesAsync();
        var service = new ContractAfterSigningService(db);
        async Task<List<long>> Ids(AfterSigningFilter filter) =>
            (await service.List(filter, Office, Today, default)).Items.Select(r => r.DocumentId).Order().ToList();

        Assert.Equal([1L, 2], await Ids(new()));
        Assert.Equal([2L], await Ids(new(Method: "PAPER")));
        Assert.Equal([1L], await Ids(new(Method: "ELECTRONIC")));
        Assert.Equal([2L], await Ids(new(DocumentId: 2)));
        await Assert.ThrowsAsync<ArgumentException>(() => Ids(new(Method: "X")));
        Assert.True(Assert.Single((await service.List(new(DocumentId: 2), Office, Today, default)).Items).PaperSigned);

        // A Sale manager sees every contract but opens only their own signed PDF, as the PDF endpoint allows.
        var manager = new InternalUser(1, "Trưởng phòng", "tp", ["draft.write", "draft.manage.all"]);
        Assert.Equal(
            [(1L, true), (2L, false)],
            (await service.List(new(), manager, Today, default))
                .Items.OrderBy(r => r.DocumentId)
                .Select(r => (r.DocumentId, r.CanOpenSigned))
        );
    }

    private static MasterDbContext Database()
    {
        var db = new MasterDbContext(
            new DbContextOptionsBuilder<MasterDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options
        );
        foreach (var id in new[] { 1, 2, 9 })
            db.Employees.Add(
                new Employee
                {
                    EmployeeId = id,
                    EmployeeDisplayName = $"Nhân viên {id}",
                    EmployeeUsername = $"nv{id}",
                    EmployeeCode = $"NV{id}",
                    EmployeeStatus = "ACTIVE",
                    EmployeePasswordHash = "x",
                }
            );
        db.Customers.Add(
            new Customer
            {
                CustomerId = 1,
                CustomerDisplayName = "Khách",
                CustomerPersonalPhone = "0900000001",
                CustomerPasswordHash = "x",
            }
        );
        return db;
    }

    /// <summary>A contract (version id = document id) both sides signed on 10/12/2026, each installment 100.</summary>
    private static void Contract(MasterDbContext db, long id, long owner, params (int Anchor, int Offset, bool Paid)[] schedule)
    {
        var signed = new DateTime(2026, 12, 10, 4, 0, 0);
        db.ContractDocuments.Add(
            new ContractDocument
            {
                ContractDocumentId = id,
                EmployeeId = owner,
                CustomerId = 1,
                ContractDocumentCode = $"HD-{id}",
                ContractDocumentName = $"Hợp đồng {id}",
                ContractDocumentStatus = 4,
                RowVersion = [1],
            }
        );
        db.ContractVersions.Add(
            new ContractVersion
            {
                ContractVersionId = id,
                ContractDocumentId = id,
                ContractVersionVersionNo = 1,
                ContractVersionCurrencycode = "VND",
                ContractVersionSigndate = signed,
                ContractVersionRowversion = [1],
            }
        );
        foreach (var party in new[] { 1, 2 })
            db.ContractElectronicSignatures.Add(
                new ContractElectronicSignature
                {
                    ContractDocumentId = id,
                    ContractVersionId = id,
                    ContractElectronicPartytype = party,
                    ContractElectronicStatus = 1,
                    ContractElectronicSignedat = signed,
                    ContractElectronicSignername = "Signer",
                    ContractElectronicSignertype = "Test",
                    ContractElectronicSignaturetype = "DRAWN",
                    ContractElectronicSignerphone = "0900000000",
                    Rowversion = [1],
                }
            );
        for (var i = 0; i < schedule.Length; i++)
            db.ContractPaymentMilestones.Add(
                new ContractPaymentMilestone
                {
                    ContractDocumentId = id,
                    ContractVersionId = id,
                    ContractPaymentMilestoneCode = $"PAY{i + 1}",
                    ContractPaymentMilestoneTitlevi = $"Đợt {i + 1}",
                    ContractPaymentMilestoneAmount = 100,
                    ContractPaymentMilestoneDisplayorder = i + 1,
                    ContractPaymentMilestoneDueanchor = schedule[i].Anchor,
                    ContractPaymentMilestoneDueoffsetdays = schedule[i].Offset,
                    ContractPaymentMilestoneDaycountmode = 1,
                    ContractPaymentMilestonePaymentstatus = schedule[i].Paid ? 1 : 0,
                    Rowversion = [1],
                }
            );
    }

    private static (DateOnly?, DateOnly?) Dates(MasterDbContext db, long id, int order)
    {
        var m = db
            .ContractPaymentMilestones.AsNoTracking()
            .Single(m => m.ContractDocumentId == id && m.ContractPaymentMilestoneDisplayorder == order);
        return (m.ContractPaymentMilestoneAnchordate, m.ContractPaymentMilestoneDuedate);
    }
}
