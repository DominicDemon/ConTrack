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

/// <summary>Ban Giám Đốc sees every customer ticket and deletes one; then nobody sees or changes it.</summary>
public sealed class DirectorTicketTests : IDisposable
{
    private const int Director = 11,
        TechHead = 21,
        TechStaff = 22,
        AdminHead = 51;

    // The service keeps its state in a static field: every test gets its own block of ticket ids.
    private static int _block = 930_000;
    private int _lastTicket = Interlocked.Add(ref _block, 1_000);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "director-ticket-" + Guid.NewGuid().ToString("N"));
    private readonly int _customer = 930_000 + Random.Shared.Next(1_000_000);
    private readonly ServiceProvider _services;
    private readonly Outbox _mail = new();
    private readonly SupportTicketService _service;

    public DirectorTicketTests()
    {
        var name = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddDbContext<MasterDbContext>(o =>
                o.UseInMemoryDatabase(name).ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            )
            .BuildServiceProvider();
        using var db = Db();
        db.Departments.AddRange(
            Department(1, "Ban Giám Đốc", Director),
            Department(2, "Phòng Kỹ thuật", TechHead),
            Department(5, "Phòng Hành chính", AdminHead)
        );
        foreach (var (id, department) in new[] { (Director, 1), (TechHead, 2), (TechStaff, 2), (AdminHead, 5) })
        {
            db.Employees.Add(
                new Employee
                {
                    EmployeeId = id,
                    EmployeeCode = $"NV{id}",
                    EmployeeUsername = $"nv{id}",
                    EmployeeDisplayName = $"Nhân viên {id}",
                    EmployeeEmail = $"nv{id}@example.com",
                    EmployeePasswordHash = "x",
                    EmployeeStatus = "ACTIVE",
                }
            );
            db.EmployeeDepartments.Add(new EmployeeDepartment { EmployeeId = id, DepartmentId = department });
        }
        db.SaveChanges();
        // The in-memory database numbers new tickets after this one.
        db.TicketSupports.Add(
            new TicketSupport
            {
                TicketSupportId = _lastTicket,
                TicketCode = $"TK-{_lastTicket}",
                TicketStatus = "Deleted",
                CreatedAt = DateTime.UtcNow,
            }
        );
        db.SaveChanges();
        _service = new SupportTicketService(
            _services.GetRequiredService<IServiceScopeFactory>(),
            _mail,
            Options.Create(new PrivateFileStorageOptions { RootPath = _folder }),
            new ConfigurationBuilder().Build(),
            NullLogger<SupportTicketService>.Instance
        );
    }

    [Fact]
    public async Task Director_SeesEveryTicket_EvenPastTheNewestHundred_WithoutImagesInTheList()
    {
        var ids = Enumerable.Range(0, 130).Select(i => AddTicket(department: i % 2 == 0 ? 2 : 3)).ToList();
        var list = await _service.GetAllForDirectorAsync();
        Assert.Empty(ids.Except(list.Select(t => t.TicketSupportId)));
        Assert.All(list, t =>
        {
            Assert.Empty(t.Messages);
            Assert.Empty(t.AttachmentUrls);
        });
    }

    [Fact]
    public async Task Director_ReadsInternalMessages()
    {
        var id = AddTicket(2);
        using (var db = Db())
        {
            db.TicketMessages.Add(
                new TicketMessage
                {
                    TicketSupportId = id,
                    TicketMessageType = "STAFF_REPORT",
                    TicketMessageContent = "Chưa xử lý được",
                    CreatedAt = DateTime.UtcNow,
                }
            );
            db.SaveChanges();
        }
        Assert.Contains((await _service.GetByIdForDirectorAsync(id, Director))!.Messages, m => m.TicketMessageType == "STAFF_REPORT");
        Assert.Null(await _service.GetByIdForDirectorAsync(id + 500_000, Director));
    }

    [Fact]
    public async Task DeletedTicket_DisappearsForEveryone_AndCannotBeChanged_ButKeepsItsRowAndImages()
    {
        const string image =
            "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
        var created = await _service.CreateCustomerTicketAsync(
            0,
            "",
            "Khách",
            _customer,
            "Khách",
            new CreateSupportTicketRequestDto
            {
                DepartmentId = 2,
                Subject = "Không xuất được file",
                Description = "Bấm xuất file báo lỗi.",
                AttachmentUrls = [image],
                AttachmentNames = ["loi.png"],
            }
        );
        var id = created.TicketSupportId;
        await _service.AssignToStaffAsync(id, TechHead, "Trưởng phòng", new() { StaffEmployeeId = TechStaff });
        Assert.Equal(1, (await _service.GetDepartmentStaffAsync(id, TechHead)).Single(s => s.EmployeeId == TechStaff).ActiveTicketCount);
        Assert.Contains((await _service.GetAdminNotificationsAsync(TechHead, "all", 100)).Items, n => n.SubjectId == id);

        Assert.True(await _service.DeleteByDirectorAsync(id, Director, "Giám đốc"));

        Assert.DoesNotContain(await _service.GetAllForDirectorAsync(), t => t.TicketSupportId == id);
        Assert.Null(await _service.GetByIdForDirectorAsync(id, Director));
        Assert.Null(await _service.GetByIdAsync(id, TechHead));
        Assert.Null(await _service.GetByIdForCustomerAsync(id, 0, "", _customer));
        Assert.DoesNotContain(await _service.GetAllForAdminAsync(TechHead, null, null, null, null), t => t.TicketSupportId == id);
        Assert.DoesNotContain((await _service.GetAdminNotificationsAsync(TechHead, "all", 100)).Items, n => n.SubjectId == id);
        Assert.DoesNotContain((await _service.GetCustomerNotificationsAsync(_customer, "all", 100)).Items, n => n.SubjectId == id);
        Assert.Equal(0, (await _service.GetDepartmentStaffAsync(id, TechHead)).Single(s => s.EmployeeId == TechStaff).ActiveTicketCount);

        // A page left open before the delete cannot bring the ticket back.
        Assert.Null(await _service.AssignToStaffAsync(id, TechHead, "Trưởng phòng", new() { StaffEmployeeId = TechStaff }));
        Assert.Null(await _service.StaffCompleteAsync(id, TechStaff, "Nhân viên", new() { Resolution = "Xong" }));
        Assert.Null(await _service.HeadResolveAsync(id, TechHead, "Trưởng phòng", new() { Resolution = "Xong", CloseTicket = true }));
        Assert.Null(
            await _service.TransferToDepartmentAsync(id, TechHead, "Trưởng phòng", new() { DepartmentId = 5, Reason = "Gửi nhầm phòng" })
        );
        Assert.Null(await _service.ReopenByCustomerAsync(id, _customer, "Khách", "Vẫn lỗi"));
        Assert.False(await _service.DeleteByDirectorAsync(id, Director, "Giám đốc"));

        using var db = Db();
        Assert.Equal("Deleted", db.TicketSupports.Single(t => t.TicketSupportId == id).TicketStatus);
        var store = await File.ReadAllTextAsync(
            Directory.GetFiles(_folder, "support-tickets-store.json", SearchOption.AllDirectories).Single()
        );
        var kept = System
            .Text.Json.JsonSerializer.Deserialize<SupportTicketStoreState>(
                store,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
            )!
            .DeletedTickets.Single(d => d.Ticket.TicketSupportId == id);
        Assert.Equal((Director, "Giám đốc"), (kept.DeletedByEmployeeId, kept.DeletedByName));
        Assert.Contains(image, kept.Ticket.AttachmentUrls);
    }

    [Theory]
    [InlineData(2, TechHead)]
    [InlineData(5, AdminHead)]
    public async Task Director_TakesATicketOfEitherDepartment_AndSendsTheResultToTheCustomer(int department, int head)
    {
        var id = await Create(department);
        Assert.Contains(await _service.GetDepartmentStaffAsync(id, Director), s =>
            s.EmployeeId == Director && s.IsDirector && !s.IsManager
        );
        Assert.DoesNotContain(await _service.GetDepartmentStaffAsync(id, head), s => s.EmployeeId == Director);
        Assert.DoesNotContain(await Bell(Director), n => n.SubjectId == id);

        var taken = await _service.AssignToStaffAsync(id, Director, "Nguyễn A", new() { StaffEmployeeId = Director });
        Assert.Equal(("In_Progress", "DIRECTOR"), (taken!.TicketStatus, taken.ViewerRole));
        Assert.Contains(taken.Messages, m =>
            m.TicketMessageContent.Contains("Giám đốc Nguyễn A") && !m.TicketMessageContent.Contains("Trưởng phòng")
        );
        // The head is told, and still finds the director in the list to hand the ticket on.
        Assert.Contains(await Bell(head), n => n.SubjectId == id && n.ActionKey == "director-assigned");
        Assert.Contains(await _service.GetDepartmentStaffAsync(id, head), s => s.EmployeeId == Director);

        var done = await _service.HeadResolveAsync(id, Director, "Nguyễn A", new() { Resolution = "Đã sửa.", CloseTicket = true });
        Assert.Equal("Resolved", done!.TicketStatus);
        Assert.Contains(await Bell(head), n => n.SubjectId == id && n.ActionKey == "director-resolved");
        Assert.Contains((await _service.GetCustomerNotificationsAsync(_customer, "all", 100)).Items, n =>
            n.SubjectId == id && n.ActionKey == "ticket-resolved"
        );
        Assert.Contains((await _service.GetByIdForCustomerAsync(id, 0, "", _customer))!.Messages, m =>
            m.TicketMessageContent.Contains("Giám đốc Nguyễn A")
        );
    }

    [Theory]
    [InlineData(TechHead)]
    [InlineData(Director)]
    public async Task AssigningToOneself_IsToldInTheBellAndByEmail_Once(int actor)
    {
        var id = await Create(2);
        _mail.Sent.Clear();
        await _service.AssignToStaffAsync(id, actor, "Nguyễn A", new() { StaffEmployeeId = actor });
        Assert.StartsWith(
            "Bạn đã nhận xử lý",
            Assert.Single(await Bell(actor), n => n.SubjectId == id && n.ActionKey == "assigned-ticket").Title
        );
        Assert.Single(_mail.Sent, m => m.Recipient == $"nv{actor}@example.com");

        await _service.AssignToStaffAsync(id, actor, "Nguyễn A", new() { StaffEmployeeIds = [actor, TechStaff] });
        Assert.Single(await Bell(actor), n => n.SubjectId == id && n.ActionKey == "assigned-ticket");
        Assert.Single(await Bell(TechStaff), n => n.SubjectId == id && n.ActionKey == "assigned-ticket");
        Assert.Single(_mail.Sent, m => m.Recipient == $"nv{actor}@example.com");
    }

    [Fact]
    public async Task Director_TransfersATicket_AndTheFormerHeadIsTold()
    {
        var id = await Create(2);
        Assert.Equal(
            5,
            (
                await _service.TransferToDepartmentAsync(id, Director, "Nguyễn A", new() { DepartmentId = 5, Reason = "Gửi nhầm phòng" })
            )!.DepartmentId
        );
        Assert.Contains(await Bell(TechHead), n => n.SubjectId == id && n.ActionKey == "ticket-moved-away");
        Assert.Contains(await Bell(AdminHead), n => n.SubjectId == id && n.Body.StartsWith("Giám đốc Nguyễn A chuyển"));
    }

    [Fact]
    public async Task CustomersCannotAddressATicketToTheDirector_AndStaffStillCannotAssign()
    {
        var id = await Create(1);
        Assert.Equal(2, (await _service.GetByIdForDirectorAsync(id, Director))!.DepartmentId);
        Assert.DoesNotContain(await Bell(Director), n => n.SubjectId == id);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.TransferToDepartmentAsync(id, Director, "Nguyễn A", new() { DepartmentId = 1, Reason = "Chuyển lên" })
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.AssignToStaffAsync(id, TechStaff, "Nhân viên", new() { StaffEmployeeId = TechStaff })
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.AssignToStaffAsync(id, 777, "Người lạ", new() { StaffEmployeeId = TechStaff })
        );
    }

    private async Task<int> Create(int department) =>
        (
            await _service.CreateCustomerTicketAsync(
                0,
                "",
                "Khách",
                _customer,
                "Khách",
                new CreateSupportTicketRequestDto
                {
                    DepartmentId = department,
                    Subject = "Cần hỗ trợ",
                    Description = "Nội dung cần hỗ trợ.",
                }
            )
        ).TicketSupportId;

    private async Task<IReadOnlyList<AdminNotificationDto>> Bell(int employee) =>
        (await _service.GetAdminNotificationsAsync(employee, "all", 100)).Items;

    private int AddTicket(int department)
    {
        var id = ++_lastTicket;
        using var db = Db();
        db.TicketSupports.Add(
            new TicketSupport
            {
                TicketSupportId = id,
                CustomerId = _customer,
                DepartmentId = department,
                TicketCode = $"TK-{id}",
                TicketTitle = "Cần hỗ trợ",
                TicketDescription = "Nội dung",
                TicketPriority = "High",
                TicketStatus = "Open",
                CreatedAt = DateTime.UtcNow,
            }
        );
        db.SaveChanges();
        return id;
    }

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
