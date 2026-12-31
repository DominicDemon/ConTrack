using ContractManagement.API.Domains.Email;
using ContractManagement.API.Domains.Support;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domains.Services.File;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ContractManagement.Tests.Application.Support;

/// <summary>A customer sends a technical problem to Hành chính: its head passes the ticket to Kỹ thuật.</summary>
public sealed class TicketDepartmentTransferTests : IDisposable
{
    private const int TechHead = 21,
        TechStaff = 22,
        AdminHead = 51,
        AdminStaff = 52,
        Customer = 900;
    private const string Reason = "Lỗi xuất file thuộc phần kỹ thuật.";
    private static int _nextTicket = 910_000;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ticket-transfer-" + Guid.NewGuid().ToString("N"));
    private readonly Outbox _outbox = new();
    private readonly MemoryFileStore _files = new();
    private readonly ServiceProvider _services;
    private readonly SupportTicketService _service;
    private readonly int _ticketId = Interlocked.Increment(ref _nextTicket);

    public TicketDepartmentTransferTests()
    {
        var name = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddDbContext<MasterDbContext>(o =>
                o.UseInMemoryDatabase(name).ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            )
            .BuildServiceProvider();
        using var db = Db();
        db.Departments.AddRange(Department(2, "Phòng Kỹ thuật", TechHead), Department(5, "Phòng Hành chính", AdminHead));
        foreach (
            var (id, department, display) in new[]
            {
                (TechHead, 2, "Trưởng Kỹ Thuật"),
                (TechStaff, 2, "Nhân viên Kỹ thuật"),
                (AdminHead, 5, "Trưởng Hành Chính"),
                (AdminStaff, 5, "Nhân viên Hành chính"),
            }
        )
        {
            db.Employees.Add(
                new Employee
                {
                    EmployeeId = id,
                    EmployeeCode = $"NV{id}",
                    EmployeeUsername = $"nv{id}",
                    EmployeeDisplayName = display,
                    EmployeeEmail = $"nv{id}@example.com",
                    EmployeePasswordHash = "x",
                    EmployeeStatus = "ACTIVE",
                }
            );
            db.EmployeeDepartments.Add(new EmployeeDepartment { EmployeeId = id, DepartmentId = department });
        }
        db.TicketSupports.Add(
            new TicketSupport
            {
                TicketSupportId = _ticketId,
                CustomerId = Customer,
                DepartmentId = 5,
                TicketCode = $"TK-{_ticketId}",
                TicketTitle = "Không xuất được file",
                TicketDescription = "Bấm xuất file báo lỗi.",
                TicketPriority = "High",
                TicketStatus = "In_Progress",
                TicketResolution = "Báo cáo cũ",
                CreatedAt = DateTime.UtcNow,
            }
        );
        db.TicketSupportEmployees.AddRange(
            new TicketSupportEmployee
            {
                TicketSupportId = _ticketId,
                EmployeeId = AdminHead,
                TicketSupportEmployeeAssignmentRole = "DEPARTMENT_HEAD",
                TicketSupportEmployeeAssignedAt = DateTime.UtcNow,
            },
            new TicketSupportEmployee
            {
                TicketSupportId = _ticketId,
                EmployeeId = AdminStaff,
                TicketSupportEmployeeAssignmentRole = "ASSIGNEE",
                TicketSupportEmployeeAssignedAt = DateTime.UtcNow,
            }
        );
        db.SaveChanges();

        _service = new SupportTicketService(
            _services.GetRequiredService<IServiceScopeFactory>(),
            _outbox,
            Options.Create(new PrivateFileStorageOptions { RootPath = _folder }),
            new ConfigurationBuilder()
                .AddInMemoryCollection(
                    new Dictionary<string, string?> { ["SupportTicket:CustomerNotificationEmail"] = "khach@example.com" }
                )
                .Build(),
            _files,
            NullLogger<SupportTicketService>.Instance
        );
    }

    [Fact]
    public async Task Transfer_MovesTheTicket_AndTellsTheNewHeadAndTheCustomer()
    {
        var targets = await _service.GetTransferTargetsAsync(_ticketId, AdminHead);
        Assert.Equal(("Phòng Kỹ thuật", "Trưởng Kỹ Thuật"), (Assert.Single(targets!).DepartmentName, targets![0].HeadName));

        Assert.NotNull(await Transfer(AdminHead, 2));

        using (var db = Db())
        {
            var row = db.TicketSupports.Single();
            Assert.Equal((2L, "Open", null), (row.DepartmentId!.Value, row.TicketStatus, row.TicketResolution));
            var active = Assert.Single(db.TicketSupportEmployees.Where(a => a.TicketSupportEmployeeUnassignedAt == null));
            Assert.Equal((TechHead, "DEPARTMENT_HEAD"), ((int)active.EmployeeId!, active.TicketSupportEmployeeAssignmentRole));
        }

        // The new head has it; the old department does not any more.
        var received = await _service.GetByIdAsync(_ticketId, TechHead);
        Assert.Equal(
            ("Open", "Trưởng Kỹ Thuật", null),
            (received!.TicketStatus, received.DepartmentHeadName, received.AssignedEmployeeName)
        );
        Assert.Null(await _service.GetByIdAsync(_ticketId, AdminHead));
        Assert.Null(await _service.GetByIdAsync(_ticketId, AdminStaff));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.AssignToStaffAsync(_ticketId, AdminHead, "Trưởng Hành Chính", new() { StaffEmployeeId = AdminStaff })
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.HeadResolveAsync(_ticketId, AdminHead, "Trưởng Hành Chính", new() { Resolution = "Xong" })
        );

        var toHead = Assert.Single((await _service.GetAdminNotificationsAsync(TechHead, "all", 100)).Items, n => n.SubjectId == _ticketId);
        Assert.Equal("transferred-ticket", toHead.ActionKey);
        Assert.Contains(Reason, toHead.Body);
        var toCustomer = Assert.Single((await _service.GetCustomerNotificationsAsync(Customer, "all", 100)).Items, n =>
            n.SubjectId == _ticketId
        );
        Assert.Contains("Phòng Kỹ thuật", toCustomer.Title);
        Assert.Contains("Phòng Hành chính", toCustomer.Body);
        Assert.Contains("Trưởng Kỹ Thuật", toCustomer.Body);
        var toOldStaff = Assert.Single((await _service.GetAdminNotificationsAsync(AdminStaff, "all", 100)).Items, n =>
            n.SubjectId == _ticketId
        );
        Assert.Equal("ticket-moved-away", toOldStaff.ActionKey);

        Assert.Contains(_outbox.Sent, m => m.Recipient == $"nv{TechHead}@example.com" && m.TextBody.Contains(Reason));
        Assert.Contains(_outbox.Sent, m => m.Recipient == "khach@example.com" && m.TextBody.Contains("vui lòng chọn Phòng Kỹ thuật"));
        Assert.Equal(2, _outbox.Sent.Count);

        var customerView = await _service.GetByIdForCustomerAsync(_ticketId, 0, "", Customer);
        Assert.All(customerView!.Messages, m => Assert.Equal(DateTimeKind.Utc, m.CreatedAt.Kind));
        Assert.Equal(DateTimeKind.Utc, customerView.CreatedAt.Kind);
        Assert.Contains(customerView.Messages, m => m.TicketMessageType == "TRANSFER" && m.TicketMessageContent.Contains(Reason));
    }

    [Fact]
    public async Task Transfer_IsRefused_ForOthersAndForBadInput()
    {
        Assert.Null(await Transfer(TechHead, 5));
        await Assert.ThrowsAsync<ArgumentException>(() => Transfer(AdminStaff, 2));
        await Assert.ThrowsAsync<ArgumentException>(() => Transfer(AdminHead, 5));
        await Assert.ThrowsAsync<ArgumentException>(() => Transfer(AdminHead, 3));
        await Assert.ThrowsAsync<ArgumentException>(() => Transfer(AdminHead, 2, " "));
        Assert.Empty(_outbox.Sent);
        using var db = Db();
        Assert.Equal(5, db.TicketSupports.Single().DepartmentId);
    }

    [Fact]
    public async Task Transfer_IsRefused_WhenTheTicketIsClosed_OrTheDepartmentHasNoHead()
    {
        using (var db = Db())
        {
            db.Departments.Single(d => d.DepartmentId == 2).DepartmentManagerEmployeeId = null;
            db.SaveChanges();
        }
        Assert.Contains("chưa có Trưởng phòng", (await Assert.ThrowsAsync<ArgumentException>(() => Transfer(AdminHead, 2))).Message);

        using (var db = Db())
        {
            db.Departments.Single(d => d.DepartmentId == 2).DepartmentManagerEmployeeId = TechHead;
            db.TicketSupports.Single().TicketStatus = "Resolved";
            db.SaveChanges();
        }
        Assert.Contains("đã hoàn thành", (await Assert.ThrowsAsync<ArgumentException>(() => Transfer(AdminHead, 2))).Message);
    }

    private Task<SupportTicketDto?> Transfer(int employee, int department, string reason = Reason) =>
        _service.TransferToDepartmentAsync(_ticketId, employee, "Trưởng Hành Chính", new() { DepartmentId = department, Reason = reason });

    private MasterDbContext Db() => _services.CreateScope().ServiceProvider.GetRequiredService<MasterDbContext>();

    private static Department Department(long id, string name, long head) =>
        new()
        {
            DepartmentId = id,
            DepartmentCode = $"PB{id}",
            DepartmentName = name,
            DepartmentStatus = "ACTIVE",
            DepartmentManagerEmployeeId = head,
        };

    public void Dispose()
    {
        _services.Dispose();
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    private sealed class Outbox : IEmailTransport
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            lock (Sent)
                Sent.Add(message);
            return Task.CompletedTask;
        }
    }
}
