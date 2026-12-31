using System.Text.Json;
using ContractManagement.API.Common.Enums;
using ContractManagement.API.Common.Security;
using ContractManagement.API.Domains.Notifications;
using ContractManagement.Domains.Services.Contract;
using ContractManagement.Infrastructure.Persistence.Application;
using ContractManagement.Infrastructure.Persistence.Application.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Tests.Domains.Notifications;

public sealed class NotificationInboxTests
{
    [Fact]
    public async Task Stage_IsAtomicUntilCallerSaves_AndDeduplicatesEventAndRecipients()
    {
        await using var db = CreateDb();
        db.TblEmployees.AddRange(Employee(11), Employee(12), Employee(13, status: 0));
        db.TblContracts.Add(new TblContract {
            ContractDirection = (byte)1, ContractId = 10, EmployeeId = 12, ContractName = "Test" });
        await db.SaveChangesAsync();
        var publisher = Publisher(db);
        var evt = Event(actor: 11);

        Assert.True(await publisher.StageAsync(evt, [11, 12, 12, 13]));
        Assert.Empty(await db.TblNotifications.AsNoTracking().ToListAsync());
        Assert.False(await publisher.StageAsync(evt, [12]));
        await db.SaveChangesAsync();

        var notification = Assert.Single(await db.TblNotifications.Include(x => x.Recipients)
            .Include(x => x.DispatchOutbox).ToListAsync());
        Assert.Equal(12, Assert.Single(notification.Recipients).EmployeeId);
        Assert.NotNull(notification.DispatchOutbox);
        Assert.Equal("Pending", notification.DispatchOutbox.Status);
    }

    [Fact]
    public async Task ApprovalNotification_GoesOnlyToAssignedActiveManager()
    {
        await using var db = CreateDb();
        db.TblEmployees.AddRange(Employee(11), Employee(21, role: EmployeeType.Manager),
            Employee(22, role: EmployeeType.Manager), Employee(23, status: 0, role: EmployeeType.Manager));
        db.TblContracts.Add(new TblContract {
            ContractDirection = (byte)1, ContractId = 10, EmployeeId = 11, ContractName = "Test" });
        db.TblApprovalWorkflows.Add(new TblApprovalWorkflow
        {
            WorkflowId = 7, WorkflowName = "Manager 21", ObjectType = "Contract",
            StepNo = 1, ApproverEmployeeId = 21, IsActive = true
        });
        await db.SaveChangesAsync();
        var producer = new ContractNotificationProducer(db, Publisher(db));

        Assert.True(await producer.StageApprovalRequestedAsync(10, 42, 11, 7, DateTime.UtcNow));
        await db.SaveChangesAsync();
        var notification = Assert.Single(await db.TblNotifications.Include(x => x.Recipients).ToListAsync());
        Assert.Equal("contract:10:approval-request:42:submitted", notification.EventKey);
        Assert.Equal(21, Assert.Single(notification.Recipients).EmployeeId);
    }

    [Fact]
    public async Task Withdrawal_NotifiesOriginalApprover_WhenWorkflowAssignmentChanges()
    {
        await using var db = CreateDb();
        db.TblEmployees.AddRange(Employee(11), Employee(21, role: EmployeeType.Manager),
            Employee(22, role: EmployeeType.Manager));
        db.TblContracts.Add(new TblContract {
            ContractDirection = (byte)1, ContractId = 10, EmployeeId = 11, ContractName = "Test" });
        var workflow = new TblApprovalWorkflow
        {
            WorkflowId = 7, WorkflowName = "Manager 21", ObjectType = "Contract",
            StepNo = 1, ApproverEmployeeId = 21, IsActive = true
        };
        db.TblApprovalWorkflows.Add(workflow);
        await db.SaveChangesAsync();
        var producer = new ContractNotificationProducer(db, Publisher(db));
        await producer.StageApprovalRequestedAsync(10, 42, 11, 7, DateTime.UtcNow);
        await db.SaveChangesAsync();

        workflow.ApproverEmployeeId = 22;
        await db.SaveChangesAsync();
        Assert.True(await producer.StageApprovalWithdrawnAsync(10, 42, 11, DateTime.UtcNow));
        await db.SaveChangesAsync();

        var withdrawn = await db.TblNotifications.Include(x => x.Recipients)
            .SingleAsync(x => x.EventCode == "ApprovalWithdrawn");
        Assert.Equal(21, Assert.Single(withdrawn.Recipients).EmployeeId);
    }

    [Fact]
    public async Task OwnerNotification_DoesNotNotifyTheActor()
    {
        await using var db = CreateDb();
        db.TblEmployees.Add(Employee(12));
        db.TblContracts.Add(new TblContract {
            ContractDirection = (byte)1, ContractId = 10, EmployeeId = 12, ContractName = "Test" });
        await db.SaveChangesAsync();
        var producer = new ContractNotificationProducer(db, Publisher(db));

        Assert.False(await producer.StageCurrentOwnerAsync(10, 12,
            "contract:10:completed:1", "ContractCompleted", "Completed", "overview", DateTime.UtcNow));
        Assert.Empty(await db.TblNotifications.ToListAsync());
    }


    private static INotificationPublisher Publisher(DbDtctechContext db) =>
        new NotificationPublisher(db,
            [new ContractNotificationResourcePolicy(db, new ContractResourceAuthorizationService(db))]);

    private static NotificationEvent Event(int? actor) =>
        new("contract:10:test:1", "Contract", "Test", NotificationSubjects.Contract,
            10, actor, "Test", null, DateTime.UtcNow, "overview");

    private static TblEmployee Employee(int id, byte status = 1, EmployeeType role = EmployeeType.Sale) => new()
    {
        EmployeeId = id, EmployeeAccount = $"employee{id}", EmployeeFullName = $"Employee {id}",
        EmployeeType = (byte)role, Status = status, SessionVersion = 1
    };

    private static DbDtctechContext CreateDb() => new(
        new DbContextOptionsBuilder<DbDtctechContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}
