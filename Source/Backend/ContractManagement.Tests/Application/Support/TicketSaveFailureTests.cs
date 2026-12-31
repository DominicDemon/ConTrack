using ContractManagement.API.Domains.Email;
using ContractManagement.API.Domains.Support;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domains.Services.File;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ContractManagement.Tests.Application.Support;

/// <summary>A ticket action is saved whole or not at all, and a failed one is logged and told to the user.</summary>
public sealed class TicketSaveFailureTests : IDisposable
{
    private const int Head = 21,
        Staff = 22;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ticket-save-" + Guid.NewGuid().ToString("N"));
    private readonly int _customer = 2_000_000 + Random.Shared.Next(1_000_000);
    private readonly BrokenSave _save = new();
    private readonly Mailbox _mail = new();
    private readonly MemoryFileStore _files = new();
    private readonly ErrorLog _log = new();
    private readonly ServiceProvider _services;
    private readonly SupportTicketService _service;

    public TicketSaveFailureTests()
    {
        var name = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddDbContext<MasterDbContext>(o =>
                o.UseInMemoryDatabase(name)
                    .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                    .AddInterceptors(_save)
            )
            .BuildServiceProvider();
        using var db = Db();
        db.Departments.Add(
            new Department
            {
                DepartmentId = 2,
                DepartmentCode = "PB2",
                DepartmentName = "Phòng Kỹ thuật",
                DepartmentStatus = "ACTIVE",
                DepartmentManagerEmployeeId = Head,
            }
        );
        foreach (var id in new[] { Head, Staff })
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
            db.EmployeeDepartments.Add(new EmployeeDepartment { EmployeeId = id, DepartmentId = 2 });
        }
        // The service keeps its state in a static field: this class has its own block of ticket ids.
        db.TicketSupports.Add(
            new TicketSupport
            {
                TicketSupportId = 4_000_000 + Random.Shared.Next(1_000_000),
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
            _files,
            _log
        );
    }

    [Fact]
    public async Task NewTicket_IsStoredWithDepartmentMessagePictureAndHistory()
    {
        var id = await Create();
        using var db = Db();
        Assert.Equal(2, (await db.TicketSupports.SingleAsync(t => t.TicketSupportId == id)).DepartmentId);
        var message = await db.TicketMessages.SingleAsync(m => m.TicketSupportId == id);
        Assert.Equal("loi.png", (await db.TicketAttachments.SingleAsync(a => a.TicketMessageId == message.TicketMessageId)).FileName2);
        Assert.Equal("Open", (await db.TicketHistories.SingleAsync(h => h.TicketSupportId == id)).NewStatus);
        Assert.Equal(Head, (await db.TicketSupportEmployees.SingleAsync(a => a.TicketSupportId == id)).EmployeeId);
    }

    [Fact]
    public async Task NewTicket_WhenTheDatabaseFails_IsRefused_Logged_AndLeavesNothing()
    {
        _save.Broken = true;
        Assert.Equal(503, (await Assert.ThrowsAsync<InternalAppException>(Create)).Status);
        _save.Broken = false;

        Assert.Empty(await _service.GetAllForTenantAsync(0, "", _customer, null, null, null));
        Assert.Empty((await _service.GetCustomerNotificationsAsync(_customer, "all", 100)).Items);
        Assert.Empty(_mail.Sent);
        Assert.Empty(_files.Files);
        Assert.Contains(_log.Errors, e => e.StartsWith("Không lưu được ticket"));
    }

    [Fact]
    public async Task Resolution_WhenTheDatabaseFails_KeepsTheTicketOpen_AndTellsNobody()
    {
        var id = await Create();
        _mail.Sent.Clear();
        _save.Broken = true;
        Assert.Equal(
            503,
            (
                await Assert.ThrowsAsync<InternalAppException>(() =>
                    _service.HeadResolveAsync(id, Head, "Trưởng phòng", new() { Resolution = "Xong", CloseTicket = true })
                )
            ).Status
        );
        _save.Broken = false;

        var ticket = (await _service.GetByIdAsync(id, Head))!;
        Assert.Equal("Open", ticket.TicketStatus);
        Assert.DoesNotContain(ticket.Messages, m => m.TicketMessageType == "RESOLUTION");
        Assert.Empty(_mail.Sent);
        // Trying again works.
        Assert.Equal(
            "Resolved",
            (await _service.HeadResolveAsync(id, Head, "Trưởng phòng", new() { Resolution = "Xong", CloseTicket = true }))!.TicketStatus
        );
    }

    [Fact]
    public async Task LongResolution_KeepsItsHistoryRow_ShortenedToTheColumn()
    {
        var id = await Create();
        var text = new string('a', 5_000);
        await _service.HeadResolveAsync(id, Head, "Trưởng phòng", new() { Resolution = text, CloseTicket = true });
        using var db = Db();
        Assert.Equal(
            NoteLimits.MaxLength,
            (await db.TicketHistories.SingleAsync(h => h.TicketSupportId == id && h.NewStatus == "Resolved")).Notes!.Length
        );
        Assert.Contains(
            text,
            (await db.TicketMessages.SingleAsync(m => m.TicketSupportId == id && m.TicketMessageType == "RESOLUTION")).TicketMessageContent
        );
    }

    private async Task<int> Create() =>
        (
            await _service.CreateCustomerTicketAsync(
                0,
                "",
                "Khách",
                _customer,
                "Khách",
                new CreateSupportTicketRequestDto
                {
                    DepartmentId = 2,
                    Subject = "Cần hỗ trợ",
                    Description = "Nội dung cần hỗ trợ.",
                    AttachmentNames = ["loi.png"],
                    AttachmentUrls =
                    [
                        "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==",
                    ],
                }
            )
        ).TicketSupportId;

    private MasterDbContext Db() => _services.CreateScope().ServiceProvider.GetRequiredService<MasterDbContext>();

    public void Dispose()
    {
        _services.Dispose();
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, true);
    }

    private sealed class BrokenSave : SaveChangesInterceptor
    {
        public bool Broken { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        ) => Broken ? throw new DbUpdateException("Mất kết nối") : base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private sealed class Mailbox : IEmailTransport
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            lock (Sent)
                Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class ErrorLog : ILogger<SupportTicketService>
    {
        public List<string> Errors { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        void ILogger.Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (logLevel == LogLevel.Error)
                Errors.Add(formatter(state, exception));
        }
    }
}
