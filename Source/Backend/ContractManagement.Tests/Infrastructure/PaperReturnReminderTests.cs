using ContractManagement.Application.Features.Internal.Scans;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Tests.Infrastructure;

/// <summary>Hành chính is told once when a customer keeps paper copies past the expected return date.</summary>
public sealed class PaperReturnReminderTests
{
    private static readonly DateOnly Today = new(2026, 12, 22);

    private static void Document(
        MasterDbContext db,
        long id,
        int sentDaysAgo,
        int returned,
        List<PaperItem>? items = null,
        int status = ContractDocumentStatus.Signed
    ) =>
        db.ContractDocuments.Add(
            new ContractDocument
            {
                ContractDocumentId = id,
                ContractDocumentCode = $"HD-{id}",
                ContractDocumentName = $"Hợp đồng {id}",
                ContractDocumentStatus = status,
                EmployeeId = 5,
                CustomerId = 1,
                RowVersion = [1],
                PrintedCopies = 2,
                ExpectedReturnCopies = 1,
                SentCopies = 2,
                SentDate = Today.AddDays(-sentDaysAgo),
                ReturnedCopies = returned,
                PaperItems = items,
            }
        );

    [Fact]
    public async Task NotifiesHanhChinhOncePerOverdueContract()
    {
        await using var db = new MasterDbContext(
            new DbContextOptionsBuilder<MasterDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        db.Employees.AddRange(
            new Employee
            {
                EmployeeId = 5,
                EmployeeCode = "S",
                EmployeePasswordHash = "x",
                EmployeeDisplayName = "Sale",
                EmployeeUsername = "sale",
                EmployeeStatus = "ACTIVE",
            },
            new Employee
            {
                EmployeeId = 7,
                EmployeeCode = "H",
                EmployeePasswordHash = "x",
                EmployeeDisplayName = "Hành chính",
                EmployeeUsername = "hc",
                EmployeeStatus = "ACTIVE",
            }
        );
        db.SystemRoles.AddRange(
            new SystemRole
            {
                SystemRoleId = 1,
                SystemRoleCode = "INTERNAL_LEGAL",
                SystemRoleName = "HC",
                SystemRoleScope = "INTERNAL",
                SystemRoleStatus = "ACTIVE",
            },
            new SystemRole
            {
                SystemRoleId = 2,
                SystemRoleCode = "INTERNAL_SALE",
                SystemRoleName = "KD",
                SystemRoleScope = "INTERNAL",
                SystemRoleStatus = "ACTIVE",
            }
        );
        db.SystemPermissions.Add(
            new SystemPermission
            {
                SystemPermissionId = 1,
                SystemPermissionCode = SigningPermissions.Upload,
                SystemPermissionName = "Tải bản ký",
            }
        );
        db.SystemRolePermissions.Add(new SystemRolePermission { SystemRoleId = 1, SystemPermissionId = 1 });
        db.EmployeeRoles.AddRange(
            new EmployeeRole { EmployeeId = 7, SystemRoleId = 1 },
            new EmployeeRole { EmployeeId = 5, SystemRoleId = 2 }
        );
        Document(db, 1, 8, 0); // 1 day past the 7 days
        Document(db, 2, 8, 1, [new("Hóa đơn VAT", 1, 1, 0)]); // contract back, invoice missing
        Document(db, 3, 8, 1); // everything back
        Document(db, 4, 7, 0); // due today: not overdue yet
        Document(db, 5, 8, 0, status: ContractDocumentStatus.Cancelled);
        await db.SaveChangesAsync();
        var reminders = new PaperReturnReminders(db);

        Assert.Equal(2, await reminders.SendDue(Today, default));
        Assert.Equal(
            ["paper-return:1:20261221", "paper-return:2:20261221"],
            db.Notifications.Select(n => n.NotificationEventkey).AsEnumerable().Order(StringComparer.Ordinal)
        );
        Assert.All(db.NotificationRecipients.ToList(), r => Assert.Equal(7, r.EmployeeId));
        Assert.Contains("1 Hóa đơn VAT", db.Notifications.Single(n => n.NotificationSubjectid == 2).NotificationBody);
        Assert.Equal(0, await reminders.SendDue(Today, default)); // a rerun or restart sends nothing twice
    }
}
