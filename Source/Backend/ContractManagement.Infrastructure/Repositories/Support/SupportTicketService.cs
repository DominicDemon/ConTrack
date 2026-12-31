using ContractManagement.Application.Common.Files;
using System.Text.Json;
using ContractManagement.API.Domains.Email;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domains.Services.File;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ContractManagement.API.Domains.Support;

public interface ISupportTicketService
{
    Task<IReadOnlyList<SupportTicketDto>> GetAllForAdminAsync(
        int currentEmployeeId,
        string? status,
        string? priority,
        string? department,
        string? keyword,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SupportTicketDto>> GetAllForTenantAsync(
        int tenantId,
        string tenantCode,
        int employeeId,
        string? status,
        string? priority,
        string? keyword,
        CancellationToken cancellationToken = default);

    Task<SupportTicketDto?> GetByIdAsync(
        int ticketId,
        int currentEmployeeId = 0,
        CancellationToken cancellationToken = default);

    /// <summary>Ban Giám Đốc: every ticket customers sent, whatever the department and age. Messages and images are left out; the detail has them.</summary>
    Task<IReadOnlyList<SupportTicketDto>> GetAllForDirectorAsync(CancellationToken cancellationToken = default);

    /// <summary>Ban Giám Đốc: one ticket with all its messages, internal ones included.</summary>
    Task<SupportTicketDto?> GetByIdForDirectorAsync(int ticketId, int directorId, CancellationToken cancellationToken = default);

    /// <summary>Ban Giám Đốc deletes a ticket: nobody sees it any more, but its rows stay in the database with who deleted it and when.</summary>
    Task<bool> DeleteByDirectorAsync(int ticketId, int directorId, string directorName, CancellationToken cancellationToken = default);

    Task<SupportTicketDto?> GetByIdForCustomerAsync(
        int ticketId,
        int tenantId,
        string tenantCode,
        int employeeId,
        CancellationToken cancellationToken = default);

    Task<SupportTicketDto> CreateCustomerTicketAsync(
        int tenantId,
        string tenantCode,
        string tenantName,
        int employeeId,
        string senderName,
        CreateSupportTicketRequestDto request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DepartmentEmployeeDto>> GetDepartmentStaffAsync(
        int ticketId,
        int currentEmployeeId,
        CancellationToken cancellationToken = default);

    Task<SupportTicketDto?> AssignToStaffAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        AssignTicketToStaffRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>The other departments a ticket sent to the wrong one can go to, with the head who would receive it.</summary>
    Task<IReadOnlyList<TicketTransferTargetDto>?> GetTransferTargetsAsync(
        int ticketId,
        int currentEmployeeId,
        CancellationToken cancellationToken = default);

    /// <summary>The head of the department holding the ticket passes it on; the new head and the customer are both told.</summary>
    Task<SupportTicketDto?> TransferToDepartmentAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        TransferTicketDepartmentRequestDto request,
        CancellationToken cancellationToken = default);

    Task<SupportTicketDto?> StaffCompleteAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        StaffCompleteTicketRequestDto request,
        CancellationToken cancellationToken = default);

    Task<SupportTicketDto?> HeadResolveAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        HeadResolveTicketRequestDto request,
        CancellationToken cancellationToken = default);

    Task<SupportTicketMessageDto?> AddCustomerMessageAsync(
        int ticketId,
        int tenantId,
        string tenantCode,
        string tenantName,
        int employeeId,
        string senderName,
        CustomerReplyTicketRequestDto request,
        CancellationToken cancellationToken = default);

    Task<SupportTicketMessageDto?> AddStaffMessageAsync(
        int ticketId,
        int employeeId,
        string employeeName,
        string content,
        bool isInternalNote = false,
        string? attachmentUrl = null,
        string? attachmentName = null,
        CancellationToken cancellationToken = default);

    Task<SupportTicketMessageDto?> AddAdminMessageAsync(
        int ticketId,
        int systemAdminId,
        string adminFullName,
        AdminReplyTicketRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>A customer reopens a closed ticket of theirs that did not solve the problem.</summary>
    Task<SupportTicketDto?> ReopenByCustomerAsync(int ticketId, int customerId, string customerName, string? reason, CancellationToken cancellationToken = default);
    Task<SupportTicketDto?> UpdateTicketStatusAsync(
        int ticketId,
        int systemAdminId,
        string adminFullName,
        UpdateTicketStatusRequestDto request,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<AdminNotificationDto> Items, int UnreadCount)> GetAdminNotificationsAsync(
        int currentEmployeeId,
        string? status,
        int limit,
        CancellationToken cancellationToken = default);

    Task<int> GetAdminUnreadNotificationCountAsync(
        int currentEmployeeId,
        CancellationToken cancellationToken = default);

    Task<bool> MarkAdminNotificationReadAsync(
        int currentEmployeeId,
        int notificationId,
        CancellationToken cancellationToken = default);

    Task<int> MarkAllAdminNotificationsReadAsync(
        int currentEmployeeId,
        CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<CustomerNotificationDto> Items, int UnreadCount)> GetCustomerNotificationsAsync(
        int customerId,
        string? status,
        int limit,
        CancellationToken cancellationToken = default);

    Task<int> GetCustomerUnreadNotificationCountAsync(
        int customerId,
        CancellationToken cancellationToken = default);

    Task<bool> MarkCustomerNotificationReadAsync(
        int customerId,
        int notificationId,
        CancellationToken cancellationToken = default);

    Task<int> MarkAllCustomerNotificationsReadAsync(
        int customerId,
        CancellationToken cancellationToken = default);

    Task<(string Role, int? DepartmentId, string? DepartmentName)> ResolveEmployeeRoleInfoAsync(
        int employeeId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SupportServiceItemDto>> GetAvailableServicesAsync(
        CancellationToken cancellationToken = default);
}

public sealed class SupportTicketStoreState
{
    public int NextTicketId { get; set; } = 100;
    public int NextMessageId { get; set; } = 1000;
    public int NextNotificationId { get; set; } = 100;
    public List<SupportTicketDto> Tickets { get; set; } = [];
    public List<AdminNotificationDto> AdminNotifications { get; set; } = [];
    public List<CustomerNotificationDto> CustomerNotifications { get; set; } = [];
    /// <summary>Deleted tickets, kept because the customer's images are only in this file.</summary>
    public List<DeletedSupportTicket> DeletedTickets { get; set; } = [];
}

public sealed class DeletedSupportTicket
{
    public SupportTicketDto Ticket { get; set; } = new();
    public DateTime DeletedAt { get; set; }
    public int DeletedByEmployeeId { get; set; }
    public string DeletedByName { get; set; } = string.Empty;
}

public sealed class SupportTicketService : ISupportTicketService
{
    /// <summary>TICKET_SUPPORT.ticket_status of a ticket Ban Giám Đốc deleted: no screen reads it.</summary>
    private const string DeletedStatus = "Deleted";
    private static readonly SemaphoreSlim StoreLock = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static SupportTicketStoreState? _cachedState;
    // Database first: TICKET_* tables come from the MASTER script; the app never creates them at runtime.

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IEmailTransport _emailTransport;
    private readonly IConfiguration _configuration;
    private readonly ILogger<SupportTicketService> _logger;
    private readonly string _storeFilePath;

    public SupportTicketService(
        IServiceScopeFactory scopeFactory,
        IEmailTransport emailTransport,
        IOptions<PrivateFileStorageOptions> storageOptions,
        IConfiguration configuration,
        ILogger<SupportTicketService> logger)
    {
        _scopeFactory = scopeFactory;
        _emailTransport = emailTransport;
        _configuration = configuration;
        _logger = logger;

        var rootPath = storageOptions.Value.RootPath;
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            rootPath = Path.Combine(AppContext.BaseDirectory, "App_Data");
        }
        else if (!Path.IsPathRooted(rootPath))
        {
            rootPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, rootPath));
        }

        var centralDir = Path.Combine(rootPath, "central");
        Directory.CreateDirectory(centralDir);
        _storeFilePath = Path.Combine(centralDir, "support-tickets-store.json");
    }

    public async Task<IReadOnlyList<SupportTicketDto>> GetAllForAdminAsync(
        int currentEmployeeId,
        string? status,
        string? priority,
        string? department,
        string? keyword,
        CancellationToken cancellationToken = default)
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);

            var dbTickets = await LoadTicketsFromDbAsync(cancellationToken);
            var state = await EnsureStateLoadedAsync(cancellationToken);

            var combined = MergeTickets(dbTickets, state.Tickets);
            IEnumerable<SupportTicketDto> query = combined
                .Where(t => CanEmployeeViewTicket(t, currentEmployeeId, roleInfo.Role, roleInfo.DepartmentId))
                .OrderByDescending(t => t.CreatedAt);

            query = ApplyFilters(query, status, priority, department, keyword);
            return query.Select(t => CloneTicketWithViewer(t, roleInfo.Role, currentEmployeeId, roleInfo.DepartmentId)).ToList();
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<IReadOnlyList<SupportTicketDto>> GetAllForTenantAsync(
        int tenantId,
        string tenantCode,
        int employeeId,
        string? status,
        string? priority,
        string? keyword,
        CancellationToken cancellationToken = default)
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var dbTickets = await LoadTicketsFromDbAsync(cancellationToken);
            var state = await EnsureStateLoadedAsync(cancellationToken);
            var combined = MergeTickets(dbTickets, state.Tickets);

            IEnumerable<SupportTicketDto> query = combined
                .Where(t => BelongsToCustomerTenant(t, tenantId, tenantCode, employeeId))
                .OrderByDescending(t => t.CreatedAt);

            query = ApplyFilters(query, status, priority, null, keyword);
            return query.Select(t => CloneTicketWithViewer(t, "CUSTOMER", employeeId, null)).ToList();
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<SupportTicketDto?> GetByIdAsync(
        int ticketId,
        int currentEmployeeId = 0,
        CancellationToken cancellationToken = default)
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);

            var ticket = await FindTicketAsync(ticketId, cancellationToken);
            if (ticket is null) return null;
            if (!CanEmployeeViewTicket(ticket, currentEmployeeId, roleInfo.Role, roleInfo.DepartmentId))
            {
                return null;
            }

            return CloneTicketWithViewer(ticket, roleInfo.Role, currentEmployeeId, roleInfo.DepartmentId);
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<IReadOnlyList<SupportTicketDto>> GetAllForDirectorAsync(CancellationToken cancellationToken = default)
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var dbTickets = await LoadTicketsFromDbAsync(cancellationToken, limit: null);
            var state = await EnsureStateLoadedAsync(cancellationToken);
            return MergeTickets(dbTickets, state.Tickets)
                .OrderByDescending(t => t.CreatedAt)
                .Select(t =>
                {
                    var copy = CloneTicket(t);
                    copy.Messages = [];
                    copy.AttachmentUrls = [];
                    return copy;
                })
                .ToList();
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<SupportTicketDto?> GetByIdForDirectorAsync(int ticketId, int directorId, CancellationToken cancellationToken = default)
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var ticket = await FindTicketAsync(ticketId, cancellationToken);
            return ticket is null ? null : CloneTicketWithViewer(ticket, DirectorRole, directorId, null);
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<bool> DeleteByDirectorAsync(int ticketId, int directorId, string directorName, CancellationToken cancellationToken = default)
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var ticket = await FindTicketAsync(ticketId, cancellationToken);
            if (ticket is null) return false;

            var now = DateTime.UtcNow;
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MasterDbContext>();
            // A failure here must reach the director: the ticket would still be there.
            var entity = await db.TicketSupports.FirstOrDefaultAsync(t => t.TicketSupportId == ticketId, cancellationToken);
            if (entity is not null)
            {
                var oldStatus = entity.TicketStatus;
                entity.TicketStatus = DeletedStatus;
                entity.UpdatedAt = now;
                await db.SaveChangesAsync(cancellationToken);
                await TryInsertTicketHistoryAsync(db, ticketId, null, null, directorId, oldStatus, DeletedStatus,
                    $"Giám đốc {directorName} xóa ticket.", CancellationToken.None);
            }

            var state = await EnsureStateLoadedAsync(CancellationToken.None);
            state.DeletedTickets.Add(new DeletedSupportTicket
            {
                Ticket = ticket, DeletedAt = now, DeletedByEmployeeId = directorId, DeletedByName = directorName
            });
            state.Tickets.RemoveAll(t => t.TicketSupportId == ticketId);
            // Their links would open a ticket that is no longer there.
            state.AdminNotifications.RemoveAll(n => n.SubjectId == ticketId);
            state.CustomerNotifications.RemoveAll(n => n.SubjectId == ticketId);
            await SaveStateAsync(state, CancellationToken.None);
            _logger.LogInformation("Nhân viên #{EmployeeId} đã xóa ticket {TicketCode}.", directorId, ticket.TicketCode);
            return true;
        }
        finally
        {
            StoreLock.Release();
        }
    }

    /// <summary>The ticket from the database, completed with what only the state file has (images). Call it holding StoreLock.</summary>
    private async Task<SupportTicketDto?> FindTicketAsync(int ticketId, CancellationToken cancellationToken)
    {
        var dbTicket = await LoadSingleTicketFromDbAsync(ticketId, cancellationToken);
        var state = await EnsureStateLoadedAsync(cancellationToken);
        var stateTicket = state.Tickets.FirstOrDefault(t => t.TicketSupportId == ticketId);
        return dbTicket != null && stateTicket != null
            ? MergeTickets([dbTicket], [stateTicket]).FirstOrDefault()
            : stateTicket ?? dbTicket;
    }

    public async Task<SupportTicketDto?> GetByIdForCustomerAsync(
        int ticketId,
        int tenantId,
        string tenantCode,
        int employeeId,
        CancellationToken cancellationToken = default)
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var ticket = await FindTicketAsync(ticketId, cancellationToken);
            if (ticket is null) return null;

            if (!BelongsToCustomerTenant(ticket, tenantId, tenantCode, employeeId))
            {
                return null;
            }

            return CloneTicketWithViewer(ticket, "CUSTOMER", employeeId, null);
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<SupportTicketDto> CreateCustomerTicketAsync(
        int tenantId,
        string tenantCode,
        string tenantName,
        int employeeId,
        string senderName,
        CreateSupportTicketRequestDto request,
        CancellationToken cancellationToken = default)
    {
        // employeeId ở luồng khách là CUSTOMER.customer_id của người gửi; không có khách thì không ghi thay cho khách 1.
        if (employeeId <= 0) throw new ArgumentException("Thiếu khách hàng gửi yêu cầu hỗ trợ.");
        // Pictures are checked here, not only in the browser: real PNG/JPG/GIF/WEBP data, at most 3 of 5 MB.
        request.AttachmentUrls = UploadedImages.SupportImages(request.AttachmentUrls);
        SupportTicketDto createdTicket;
        Employee? head = null;
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var state = await EnsureStateLoadedAsync(cancellationToken);

            var resolvedDeptId = ResolveDepartmentIdFromInput(request.DepartmentId, request.Department);
            var departmentDisplayName = GetDepartmentDisplayName(resolvedDeptId, request.Department);
            var resolvedServiceId = request.ServiceId;
            var resolvedServiceName = !string.IsNullOrWhiteSpace(request.ServiceName)
                ? request.ServiceName.Trim()
                : request.Module?.Trim();
            Department? dept = null;
            var ticketCode = $"TK-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";
            int? persistedTicketId = null;

            using (var scope = _scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetService<MasterDbContext>();
                if (db != null)
                {
                    if (string.IsNullOrWhiteSpace(tenantName) || string.IsNullOrWhiteSpace(tenantCode))
                    {
                        var customer = await db.Customers.AsNoTracking()
                            .FirstOrDefaultAsync(c => c.CustomerId == employeeId, cancellationToken);
                        if (customer != null)
                        {
                            if (string.IsNullOrWhiteSpace(tenantName))
                                tenantName = customer.CustomerDisplayName ?? senderName;
                            if (string.IsNullOrWhiteSpace(tenantCode))
                                tenantCode = customer.CustomerPersonalPhone ?? string.Empty;
                        }
                    }

                    if (resolvedServiceId.HasValue && resolvedServiceId.Value > 0 && string.IsNullOrWhiteSpace(resolvedServiceName))
                    {
                        var svc = await db.Services.AsNoTracking()
                            .FirstOrDefaultAsync(s => s.ServiceId == resolvedServiceId.Value, cancellationToken);
                        if (svc != null && !string.IsNullOrWhiteSpace(svc.ServiceName))
                        {
                            resolvedServiceName = svc.ServiceName;
                        }
                    }
                    else if (!resolvedServiceId.HasValue && !string.IsNullOrWhiteSpace(resolvedServiceName))
                    {
                        var svc = await db.Services.AsNoTracking()
                            .FirstOrDefaultAsync(s => s.ServiceName == resolvedServiceName, cancellationToken);
                        if (svc != null)
                        {
                            resolvedServiceId = svc.ServiceId;
                        }
                    }

                    dept = await db.Departments.AsNoTracking()
                        .FirstOrDefaultAsync(d => d.DepartmentId == resolvedDeptId, cancellationToken);
                    if (dept != null && !string.IsNullOrWhiteSpace(dept.DepartmentName))
                    {
                        departmentDisplayName = dept.DepartmentName;
                    }

                    // NGHIỆP VỤ: Tìm đúng TRƯỞNG PHÒNG của phòng ban mà khách hàng gửi yêu cầu (KHÔNG gửi cho sysadmin hay phòng ban khác)
                    head = await FindDepartmentHeadAsync(db, resolvedDeptId, cancellationToken);

                    try
                    {
                        var entity = new TicketSupport
                        {
                            CustomerId = employeeId,
                            TenantId = tenantId > 0 ? tenantId : 1,
                            ProductId = request.ProductId,
                            ServiceId = resolvedServiceId,
                            TicketCode = ticketCode,
                            TicketTitle = request.ResolvedSubject,
                            TicketDescription = request.ResolvedDescription,
                            TicketPriority = NormalizePriority(request.ResolvedPriority),
                            TicketStatus = "Open",
                            CreatedAt = DateTime.UtcNow
                        };

                        db.TicketSupports.Add(entity);
                        await db.SaveChangesAsync(cancellationToken);
                        persistedTicketId = (int)entity.TicketSupportId;

                        await TryUpdateTicketDepartmentIdAsync(db, entity.TicketSupportId, resolvedDeptId, cancellationToken);

                        // Lưu vào TICKET_SUPPORT_EMPLOYEE với role = DEPARTMENT_HEAD (chỉ Trưởng phòng của phòng ban này)
                        if (head != null)
                        {
                            var headAssignment = new TicketSupportEmployee
                            {
                                TicketSupportId = entity.TicketSupportId,
                                EmployeeId = head.EmployeeId,
                                TicketSupportEmployeeAssignmentRole = "DEPARTMENT_HEAD",
                                TicketSupportEmployeeAssignedAt = DateTime.UtcNow,
                                TicketSupportEmployeeAssignedByEmployeeId = null
                            };
                            db.TicketSupportEmployees.Add(headAssignment);
                        }

                        var initMsg = new TicketMessage
                        {
                            TicketSupportId = entity.TicketSupportId,
                            TicketMessageSenderCustomerId = employeeId,
                            TicketMessageContent = request.ResolvedDescription,
                            TicketMessageType = "INITIAL",
                            CreatedAt = DateTime.UtcNow
                        };
                        db.TicketMessages.Add(initMsg);
                        await db.SaveChangesAsync(cancellationToken);

                        if (!string.IsNullOrWhiteSpace(request.AttachmentUrls?.FirstOrDefault())
                            || !string.IsNullOrWhiteSpace(request.AttachmentNames?.FirstOrDefault()))
                        {
                            var rawUrl = request.AttachmentUrls?.FirstOrDefault() ?? request.AttachmentNames?.FirstOrDefault();
                            var safeDbUrl = rawUrl != null && rawUrl.Length > 950
                                ? (request.AttachmentNames?.FirstOrDefault() ?? "image-attachment.png")
                                : rawUrl;
                            var safeDbName = request.AttachmentNames?.FirstOrDefault();
                            if (safeDbName != null && safeDbName.Length > 950)
                            {
                                safeDbName = safeDbName[..950];
                            }

                            await TryInsertTicketAttachmentAsync(db, initMsg.TicketMessageId, safeDbUrl, safeDbName, cancellationToken);
                        }

                        await TryInsertTicketHistoryAsync(
                            db,
                            entity.TicketSupportId,
                            head != null ? (int)head.EmployeeId : null,
                            null,
                            null,
                            null,
                            "Open",
                            $"Khởi tạo phiếu hỗ trợ bởi {senderName} gửi tới {departmentDisplayName}.",
                            cancellationToken);

                        _logger.LogInformation("Đã lưu Ticket {TicketCode} cho phòng ban #{DeptId} ({DeptName}), Trưởng phòng nhận: {HeadName}.",
                            ticketCode, resolvedDeptId, departmentDisplayName, head?.EmployeeDisplayName ?? "Chưa xác định");
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Lưu vào database thất bại, sử dụng backup store.");
                    }
                }
            }

            var ticketId = persistedTicketId ?? state.NextTicketId++;
            if (state.NextTicketId <= ticketId)
            {
                state.NextTicketId = ticketId + 1;
            }

            var ticket = new SupportTicketDto
            {
                TicketSupportId = ticketId,
                CustomerId = employeeId,
                TenantId = tenantId,
                TenantName = tenantName,
                TenantCode = tenantCode,
                CreatedByEmployeeId = employeeId,
                CreatedByName = senderName,
                TicketCode = ticketCode,
                TicketSubject = request.ResolvedSubject,
                TicketDescription = request.ResolvedDescription,
                TicketPriority = NormalizePriority(request.ResolvedPriority),
                TicketStatus = "Open",
                DepartmentId = resolvedDeptId,
                Department = departmentDisplayName,
                ServiceId = resolvedServiceId,
                ServiceName = resolvedServiceName,
                Module = resolvedServiceName ?? request.Module ?? "Dịch vụ chung",
                CreatedAt = DateTime.UtcNow,
                DepartmentHeadEmployeeId = head != null ? (int)head.EmployeeId : null,
                DepartmentHeadName = head != null ? (head.EmployeeDisplayName ?? head.EmployeeUsername) : null,
                ViewerRole = "CUSTOMER",
                AttachmentUrls = request.AttachmentUrls?.Where(u => !string.IsNullOrWhiteSpace(u)).ToList() ?? [],
                AttachmentNames = request.AttachmentNames?.Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? [],
                Assignments = head != null ? [
                    new TicketEmployeeAssignmentDto
                    {
                        TicketSupportEmployeeId = 1,
                        TicketSupportId = ticketId,
                        EmployeeId = (int)head.EmployeeId,
                        EmployeeName = head.EmployeeDisplayName ?? head.EmployeeUsername ?? "Trưởng phòng",
                        EmployeeEmail = head.EmployeeEmail,
                        AssignmentRole = "DEPARTMENT_HEAD",
                        AssignedAt = DateTime.UtcNow
                    }
                ] : [],
                Messages = [
                    new SupportTicketMessageDto
                    {
                        TicketMessageId = state.NextMessageId++,
                        TicketSupportId = ticketId,
                        SenderCustomerId = employeeId,
                        SenderName = senderName,
                        IsFromEmployee = false,
                        TicketMessageContent = request.ResolvedDescription,
                        TicketMessageType = "INITIAL",
                        TicketMessageAttachmentName = request.AttachmentNames?.FirstOrDefault(),
                        TicketMessageAttachmentUrl = request.AttachmentUrls?.FirstOrDefault(),
                        AttachmentUrls = request.AttachmentUrls?.Where(u => !string.IsNullOrWhiteSpace(u)).ToList() ?? [],
                        AttachmentNames = request.AttachmentNames?.Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? [],
                        CreatedAt = DateTime.UtcNow
                    }
                ]
            };

            state.Tickets.RemoveAll(t => t.TicketSupportId == ticketId || string.Equals(t.TicketCode, ticketCode, StringComparison.OrdinalIgnoreCase));
            state.Tickets.Insert(0, ticket);

            // Chỉ tạo Notification cho đúng Trưởng phòng của phòng ban nhận yêu cầu (TargetEmployeeId = head.EmployeeId, DepartmentId = resolvedDeptId)
            var notification = new AdminNotificationDto
            {
                NotificationId = state.NextNotificationId++,
                Title = $"Yêu cầu hỗ trợ mới cần phân công: [{ticket.TicketCode}]",
                Body = $"Khách hàng {senderName} ({tenantName}) gửi yêu cầu tới {ticket.Department}: {ticket.TicketSubject}",
                SubjectType = "SupportTicket",
                SubjectId = ticket.TicketSupportId,
                TicketCode = ticket.TicketCode,
                TenantName = tenantName,
                TenantCode = tenantCode,
                Priority = ticket.TicketPriority,
                DepartmentId = resolvedDeptId,
                Department = ticket.Department,
                TargetEmployeeId = (int?)head?.EmployeeId,
                ActionKey = "new-ticket",
                CreatedAtUtc = DateTime.UtcNow
            };
            state.AdminNotifications.Insert(0, notification);

            await SaveStateAsync(state, cancellationToken);
            createdTicket = ticket;
        }
        finally
        {
            StoreLock.Release();
        }

        // Gửi email thông báo cho Trưởng phòng của phòng ban tiếp nhận (ngoài lock để không nghẽn xử lý khác)
        await SendNewTicketNotificationAsync(createdTicket, senderName, head);
        return CloneTicketWithViewer(createdTicket, "CUSTOMER", employeeId, null);
    }

    public async Task<IReadOnlyList<DepartmentEmployeeDto>> GetDepartmentStaffAsync(
        int ticketId,
        int currentEmployeeId,
        CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetService<MasterDbContext>();
        if (db == null) return [];

        var deptMap = await LoadTicketDepartmentIdsAsync(db, [ticketId], cancellationToken);
        int? deptId = deptMap.TryGetValue(ticketId, out var dbDeptId) ? dbDeptId : null;
        if (!deptId.HasValue)
        {
            var state = await EnsureStateLoadedAsync(cancellationToken);
            var memTicket = state.Tickets.FirstOrDefault(t => t.TicketSupportId == ticketId);
            if (memTicket != null)
            {
                deptId = ResolveDepartmentIdFromInput(memTicket.DepartmentId, memTicket.Department);
            }
        }

        if (!deptId.HasValue)
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);
            deptId = roleInfo.DepartmentId ?? 2;
        }

        var dept = await db.Departments.AsNoTracking()
            .FirstOrDefaultAsync(d => d.DepartmentId == deptId.Value, cancellationToken);
        var deptName = dept?.DepartmentName ?? GetDepartmentDisplayName(deptId.Value, null);
        var deptManagerId = dept?.DepartmentManagerEmployeeId;

        var allActiveEmployees = await db.Employees.AsNoTracking()
            .Where(e => e.EmployeeStatus == "ACTIVE")
            .OrderBy(e => e.EmployeeDisplayName)
            .ToListAsync(cancellationToken);

        var empDeptMap = await LoadEmployeeDepartmentMapAsync(db, cancellationToken);
        // Workload: open tickets each employee is currently assigned to.
        var workload = await (from a in db.TicketSupportEmployees.AsNoTracking()
                              join t in db.TicketSupports.AsNoTracking() on a.TicketSupportId equals t.TicketSupportId
                              where a.TicketSupportEmployeeAssignmentRole == "ASSIGNEE" && a.TicketSupportEmployeeUnassignedAt == null && a.EmployeeId != null
                                  && t.TicketStatus != "Resolved" && t.TicketStatus != "RESOLVED" && t.TicketStatus != "Closed" && t.TicketStatus != DeletedStatus
                              group a by a.EmployeeId!.Value into g
                              select new { EmployeeId = g.Key, Count = g.Select(x => x.TicketSupportId).Distinct().Count() })
            .ToDictionaryAsync(x => x.EmployeeId, x => x.Count, cancellationToken);

        var currentAssignees = await db.TicketSupportEmployees.AsNoTracking()
            .Where(a => a.TicketSupportId == ticketId && a.TicketSupportEmployeeAssignmentRole == "ASSIGNEE" && a.TicketSupportEmployeeUnassignedAt == null && a.EmployeeId != null)
            .Select(a => a.EmployeeId!.Value).ToListAsync(cancellationToken);

        // Trả về Trưởng phòng của phòng ban (isManager = true) và các Nhân viên (STAFF) thuộc đúng phòng ban đó
        var filteredStaff = new List<DepartmentEmployeeDto>();
        foreach (var emp in allActiveEmployees)
        {
            var (role, empDeptId) = ClassifyEmployee(emp, empDeptMap);
            var isHead = string.Equals(role, "DEPARTMENT_HEAD", StringComparison.OrdinalIgnoreCase);
            var isStaff = string.Equals(role, "STAFF", StringComparison.OrdinalIgnoreCase);
            // The director can take a ticket; the head then still sees them in the list and can hand it on.
            var isDirector = role == DirectorRole && (emp.EmployeeId == currentEmployeeId || currentAssignees.Contains(emp.EmployeeId));
            if (!isHead && !isStaff && !isDirector)
            {
                continue;
            }
            // Old tickets of other departments: their staff cannot open tickets, so only the director can take one.
            if (!isDirector && (empDeptId != deptId.Value || !TicketDepartmentIds.Contains(deptId.Value)))
            {
                continue;
            }

            var isManager = deptManagerId.HasValue && deptManagerId.Value == emp.EmployeeId;

            filteredStaff.Add(new DepartmentEmployeeDto
            {
                EmployeeId = (int)emp.EmployeeId,
                EmployeeName = CleanMojibake(!string.IsNullOrWhiteSpace(emp.EmployeeDisplayName) ? emp.EmployeeDisplayName : emp.EmployeeUsername) ?? string.Empty,
                EmployeeCode = emp.EmployeeCode,
                EmployeeEmail = emp.EmployeeEmail,
                DepartmentId = deptId.Value,
                DepartmentName = CleanMojibake(deptName) ?? deptName,
                IsManager = isManager && !isDirector,
                IsDirector = isDirector,
                EmployeePhone = emp.EmployeePhone,
                ActiveTicketCount = workload.GetValueOrDefault(emp.EmployeeId)
            });
        }

        return filteredStaff
            .OrderBy(x => x.ActiveTicketCount)
            .ThenBy(x => x.EmployeeName)
            .ToList();
    }

    public async Task<SupportTicketDto?> AssignToStaffAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        AssignTicketToStaffRequestDto request,
        CancellationToken cancellationToken = default)
    {
        SupportTicketDto? assignedTicket = null;
        var staffToNotify = new List<Employee>();
        string? assignmentNote = request.Note;
        string roleForViewer = "STAFF";
        var actorTitle = "Trưởng phòng";
        int? deptForViewer = null;

        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);
            if (!IsHeadOrDirector(roleInfo.Role))
            {
                throw new ArgumentException("Chỉ Trưởng phòng mới có quyền phân công xử lý yêu cầu hỗ trợ.");
            }
            roleForViewer = roleInfo.Role;
            actorTitle = ActorTitle(roleInfo.Role);
            deptForViewer = roleInfo.DepartmentId;

            var state = await EnsureStateLoadedAsync(cancellationToken);
            var existingStateTicket = state.Tickets.FirstOrDefault(t => t.TicketSupportId == ticketId)
                ?? await LoadSingleTicketFromDbAsync(ticketId, cancellationToken);
            // Deleted by Ban Giám Đốc while this page was open.
            if (existingStateTicket is null) return null;
            if (string.Equals(NormalizeStatus(existingStateTicket.TicketStatus), "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Yêu cầu hỗ trợ này đã hoàn thành và đóng, không thể phân công tiếp.");
            }
            EnsureStillInDepartment(existingStateTicket, currentEmployeeId, roleInfo.Role, roleInfo.DepartmentId);

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<MasterDbContext>();

            var assignedPriority = !string.IsNullOrWhiteSpace(request.Priority)
                ? NormalizePriority(request.Priority)
                : null;
            var priorityLabel = (assignedPriority ?? "Medium") switch
            {
                "Urgent" => "Khẩn cấp",
                "High" => "Cao",
                "Low" => "Thấp",
                _ => "Bình thường"
            };

            var targetStaffIds = new List<int>();
            if (request.StaffEmployeeIds is { Count: > 0 })
            {
                targetStaffIds.AddRange(request.StaffEmployeeIds.Where(id => id > 0));
            }
            if (request.StaffEmployeeId > 0 && !targetStaffIds.Contains(request.StaffEmployeeId))
            {
                targetStaffIds.Add(request.StaffEmployeeId);
            }
            targetStaffIds = targetStaffIds.Distinct().ToList();
            if (targetStaffIds.Count == 0)
            {
                targetStaffIds.Add(currentEmployeeId);
            }

            var isSelfAssignOnly = targetStaffIds.Count == 1 && targetStaffIds[0] == currentEmployeeId;
            var now = DateTime.UtcNow;
            var selectedStaffEntities = new List<Employee>();
            var hadPreviousAssignee = false;
            var selfAlreadyAssigned = false;

            if (db != null)
            {
                var longIds = targetStaffIds.Select(x => (long)x).ToList();
                selectedStaffEntities = await db.Employees.AsNoTracking()
                    .Where(e => longIds.Contains(e.EmployeeId))
                    .ToListAsync(cancellationToken);

                var ticketEntity = await db.TicketSupports.FirstOrDefaultAsync(t => t.TicketSupportId == ticketId, cancellationToken);

                if (ticketEntity != null && selectedStaffEntities.Count > 0)
                {
                    if (string.Equals(NormalizeStatus(ticketEntity.TicketStatus), "Resolved", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ArgumentException("Yêu cầu hỗ trợ này đã hoàn thành và đóng, không thể phân công tiếp.");
                    }

                    var oldStatus = ticketEntity.TicketStatus ?? "Open";
                    ticketEntity.TicketStatus = "In_Progress";
                    if (!string.IsNullOrWhiteSpace(assignedPriority))
                    {
                        ticketEntity.TicketPriority = assignedPriority;
                    }
                    ticketEntity.UpdatedAt = now;

                    var activeDbAssignees = await db.TicketSupportEmployees
                        .Where(a => a.TicketSupportId == ticketId
                                    && a.TicketSupportEmployeeAssignmentRole == "ASSIGNEE"
                                    && a.TicketSupportEmployeeUnassignedAt == null)
                        .ToListAsync(cancellationToken);

                    if (activeDbAssignees.Any(a => a.EmployeeId is { } employeeId && !targetStaffIds.Contains((int)employeeId)) && string.IsNullOrWhiteSpace(request.Note))
                        throw new ArgumentException("Nhập lý do chuyển người xử lý.");
                    if (activeDbAssignees.Count > 0)
                    {
                        hadPreviousAssignee = true;
                        foreach (var oldAssignee in activeDbAssignees)
                        {
                            if (!oldAssignee.EmployeeId.HasValue || !targetStaffIds.Contains((int)oldAssignee.EmployeeId.Value))
                            {
                                oldAssignee.TicketSupportEmployeeUnassignedAt = now;
                            }
                        }
                    }

                    foreach (var st in selectedStaffEntities)
                    {
                        var alreadyActive = activeDbAssignees.Any(a => a.EmployeeId == st.EmployeeId && a.TicketSupportEmployeeUnassignedAt == null);
                        if (!alreadyActive)
                        {
                            db.TicketSupportEmployees.Add(new TicketSupportEmployee
                            {
                                TicketSupportId = ticketId,
                                EmployeeId = st.EmployeeId,
                                TicketSupportEmployeeAssignmentRole = "ASSIGNEE",
                                TicketSupportEmployeeAssignedAt = now,
                                TicketSupportEmployeeAssignedByEmployeeId = currentEmployeeId
                            });
                        }
                    }

                    var staffNamesText = string.Join(", ", selectedStaffEntities.Select(s => s.EmployeeDisplayName ?? s.EmployeeUsername ?? $"NV #{s.EmployeeId}"));
                    var noteText = string.IsNullOrWhiteSpace(request.Note)
                        ? (isSelfAssignOnly
                            ? $"{actorTitle} trực tiếp tiếp nhận và xử lý yêu cầu."
                            : (hadPreviousAssignee
                                ? "Điều phối chuyển giao/bổ sung nhân sự tiếp nhận xử lý yêu cầu."
                                : "Vui lòng tiếp nhận và xử lý yêu cầu của khách hàng."))
                        : request.Note.Trim();

                    var actionPrefix = isSelfAssignOnly
                        ? $"{actorTitle} tự xử lý"
                        : (hadPreviousAssignee ? "Điều phối / Chuyển giao xử lý" : "Phân công xử lý");

                    var historyNotes = isSelfAssignOnly
                        ? $"{actorTitle} {currentEmployeeName} trực tiếp tiếp nhận xử lý yêu cầu (Độ ưu tiên: {priorityLabel}). Ghi chú: {noteText}"
                        : $"{actorTitle} {currentEmployeeName} {(hadPreviousAssignee ? "điều phối lại / giao" : "phân công")} cho {staffNamesText} (Độ ưu tiên: {priorityLabel}). Nội dung chỉ đạo: {noteText}";

                    var msg = new TicketMessage
                    {
                        TicketSupportId = ticketId,
                        TicketMessageSenderEmployeeId = currentEmployeeId,
                        TicketMessageType = "ASSIGNMENT",
                        TicketMessageContent = isSelfAssignOnly
                            ? $"[{actionPrefix} • Ưu tiên: {priorityLabel}] {actorTitle} {currentEmployeeName} đã trực tiếp tiếp nhận xử lý yêu cầu.\nGhi chú: {noteText}"
                            : $"[{actionPrefix} • Ưu tiên: {priorityLabel}] {actorTitle} {currentEmployeeName} đã giao yêu cầu cho: {staffNamesText}.\nNội dung chỉ đạo: {noteText}",
                        CreatedAt = now
                    };
                    db.TicketMessages.Add(msg);

                    await db.SaveChangesAsync(cancellationToken);
                    await TryInsertTicketHistoryAsync(
                        db,
                        ticketId,
                        currentEmployeeId,
                        targetStaffIds.FirstOrDefault(),
                        currentEmployeeId,
                        oldStatus,
                        "In_Progress",
                        historyNotes,
                        cancellationToken);
                }
            }

            var ticket = existingStateTicket;
            if (ticket != null)
            {
                var staffDict = selectedStaffEntities.ToDictionary(s => (int)s.EmployeeId);
                var staffNamesList = targetStaffIds.Select(id =>
                    staffDict.TryGetValue(id, out var emp)
                        ? (emp.EmployeeDisplayName ?? emp.EmployeeUsername ?? $"Nhân viên #{id}")
                        : (id == currentEmployeeId ? currentEmployeeName : $"Nhân viên #{id}")).ToList();
                var joinedNames = string.Join(", ", staffNamesList);

                var activeStateAssignees = ticket.Assignments
                    .Where(a => string.Equals(a.AssignmentRole, "ASSIGNEE", StringComparison.OrdinalIgnoreCase) && a.UnassignedAt == null)
                    .ToList();

                if (db == null && activeStateAssignees.Any(a => !targetStaffIds.Contains(a.EmployeeId)) && string.IsNullOrWhiteSpace(request.Note))
                    throw new ArgumentException("Nhập lý do chuyển người xử lý.");
                if (activeStateAssignees.Count > 0)
                {
                    hadPreviousAssignee = true;
                    selfAlreadyAssigned = activeStateAssignees.Any(a => a.EmployeeId == currentEmployeeId);
                    foreach (var oldAssign in activeStateAssignees)
                    {
                        if (!targetStaffIds.Contains(oldAssign.EmployeeId))
                        {
                            oldAssign.UnassignedAt = now;
                        }
                    }
                }

                var noteText = string.IsNullOrWhiteSpace(request.Note)
                    ? (isSelfAssignOnly
                        ? $"{actorTitle} trực tiếp tiếp nhận và xử lý yêu cầu."
                        : (hadPreviousAssignee
                            ? "Điều phối chuyển giao/bổ sung nhân sự tiếp nhận xử lý yêu cầu."
                            : "Vui lòng tiếp nhận và xử lý yêu cầu của khách hàng."))
                    : request.Note.Trim();

                var actionPrefix = isSelfAssignOnly
                    ? $"{actorTitle} tự xử lý"
                    : (hadPreviousAssignee ? "Điều phối / Chuyển giao xử lý" : "Phân công xử lý");

                ticket.TicketStatus = "In_Progress";
                if (!string.IsNullOrWhiteSpace(assignedPriority))
                {
                    ticket.TicketPriority = assignedPriority;
                }
                ticket.AssignedEmployeeId = targetStaffIds.FirstOrDefault();
                ticket.AssignedEmployeeIds = [.. targetStaffIds];
                ticket.AssignedEmployeeName = joinedNames;
                ticket.AssignedAt = now;
                ticket.UpdatedAt = now;

                foreach (var targetId in targetStaffIds)
                {
                    var alreadyActive = ticket.Assignments.Any(a =>
                        string.Equals(a.AssignmentRole, "ASSIGNEE", StringComparison.OrdinalIgnoreCase)
                        && a.EmployeeId == targetId
                        && a.UnassignedAt == null);

                    if (!alreadyActive)
                    {
                        var emp = staffDict.GetValueOrDefault(targetId);
                        var empName = emp?.EmployeeDisplayName ?? emp?.EmployeeUsername ?? (targetId == currentEmployeeId ? currentEmployeeName : $"Nhân viên #{targetId}");
                        ticket.Assignments.Add(new TicketEmployeeAssignmentDto
                        {
                            TicketSupportEmployeeId = ticket.Assignments.Count + 1,
                            TicketSupportId = ticketId,
                            EmployeeId = targetId,
                            EmployeeName = empName,
                            EmployeeCode = emp?.EmployeeCode,
                            EmployeeEmail = emp?.EmployeeEmail,
                            AssignmentRole = "ASSIGNEE",
                            AssignedAt = now,
                            UnassignedAt = null,
                            AssignedByEmployeeId = currentEmployeeId,
                            AssignedByName = currentEmployeeName
                        });
                    }
                }

                ticket.Messages.Add(new SupportTicketMessageDto
                {
                    TicketMessageId = state.NextMessageId++,
                    TicketSupportId = ticketId,
                    SenderEmployeeId = currentEmployeeId,
                    SenderName = currentEmployeeName,
                    IsFromEmployee = true,
                    TicketMessageContent = isSelfAssignOnly
                        ? $"[{actionPrefix} • Ưu tiên: {priorityLabel}] {actorTitle} {currentEmployeeName} đã trực tiếp tiếp nhận xử lý yêu cầu.\nGhi chú: {noteText}"
                        : $"[{actionPrefix} • Ưu tiên: {priorityLabel}] {actorTitle} {currentEmployeeName} đã giao yêu cầu cho: {joinedNames}.\nNội dung chỉ đạo: {noteText}",
                    TicketMessageType = "ASSIGNMENT",
                    CreatedAt = now
                });

                state.Tickets.RemoveAll(t => t.TicketSupportId == ticketId);
                state.Tickets.Insert(0, ticket);

                // Taking the ticket oneself is told too (once), so it stays in the bell and the mailbox like any other task.
                foreach (var targetId in targetStaffIds.Where(id => id != currentEmployeeId || !selfAlreadyAssigned))
                {
                    var isSelf = targetId == currentEmployeeId;
                    state.AdminNotifications.Insert(0, new AdminNotificationDto
                    {
                        NotificationId = state.NextNotificationId++,
                        Title = isSelf ? $"Bạn đã nhận xử lý Ticket [{ticket.TicketCode}]" : $"Bạn được phân công xử lý Ticket [{ticket.TicketCode}]",
                        Body = isSelf ? $"Bạn tự phân công cho mình: {ticket.TicketSubject}" : $"{actorTitle} {currentEmployeeName} đã giao việc cho bạn: {ticket.TicketSubject}",
                        SubjectType = "SupportTicket",
                        SubjectId = ticket.TicketSupportId,
                        TicketCode = ticket.TicketCode,
                        TenantName = ticket.TenantName,
                        TenantCode = ticket.TenantCode,
                        Priority = ticket.TicketPriority,
                        DepartmentId = ticket.DepartmentId,
                        Department = ticket.Department,
                        TargetEmployeeId = targetId,
                        ActionKey = "assigned-ticket",
                        CreatedAtUtc = now
                    });

                    if (staffDict.TryGetValue(targetId, out var empToEmail))
                    {
                        staffToNotify.Add(empToEmail);
                    }
                }

                TellHeadAboutDirector(state, ticket, roleInfo.Role, targetStaffIds, $"Giám đốc đã phân công Ticket [{ticket.TicketCode}]",
                    $"Giám đốc {currentEmployeeName} giao cho {joinedNames}: {ticket.TicketSubject}", "director-assigned");
                await SaveStateAsync(state, cancellationToken);
                assignedTicket = ticket;
            }
        }
        finally
        {
            StoreLock.Release();
        }

        if (assignedTicket != null && staffToNotify.Count > 0)
        {
            foreach (var staffMember in staffToNotify)
            {
                await SendStaffAssignmentNotificationAsync(assignedTicket, staffMember, $"{actorTitle} {currentEmployeeName}", assignmentNote);
            }
        }

        return assignedTicket is null ? null : CloneTicketWithViewer(assignedTicket, roleForViewer, currentEmployeeId, deptForViewer);
    }

    /// <summary>Departments that handle tickets (see CanEmployeeViewTicket): Kỹ thuật and Hành chính.</summary>
    private static readonly long[] TicketDepartmentIds = [2, 5];

    public async Task<IReadOnlyList<TicketTransferTargetDto>?> GetTransferTargetsAsync(
        int ticketId,
        int currentEmployeeId,
        CancellationToken cancellationToken = default)
    {
        var ticket = await GetByIdAsync(ticketId, currentEmployeeId, cancellationToken);
        if (ticket is null) return null;

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterDbContext>();
        var departments = await db.Departments.AsNoTracking()
            .Where(d => TicketDepartmentIds.Contains(d.DepartmentId) && d.DepartmentId != ticket.DepartmentId)
            .OrderBy(d => d.DepartmentId)
            .ToListAsync(cancellationToken);

        var targets = new List<TicketTransferTargetDto>();
        foreach (var department in departments)
        {
            var head = await FindDepartmentHeadAsync(db, (int)department.DepartmentId, cancellationToken);
            targets.Add(new TicketTransferTargetDto
            {
                DepartmentId = (int)department.DepartmentId,
                DepartmentName = department.DepartmentName,
                HeadName = head?.EmployeeDisplayName ?? head?.EmployeeUsername
            });
        }
        return targets;
    }

    public async Task<SupportTicketDto?> TransferToDepartmentAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        TransferTicketDepartmentRequestDto request,
        CancellationToken cancellationToken = default)
    {
        var reason = (request.Reason ?? string.Empty).Trim();
        if (reason.Length is < 5 or > 500) throw new ArgumentException("Nhập lý do chuyển phòng ban (5–500 ký tự).");
        if (!TicketDepartmentIds.Contains(request.DepartmentId)) throw new ArgumentException("Phòng ban này không xử lý yêu cầu hỗ trợ.");

        SupportTicketDto transferred;
        Employee newHead;
        string fromDepartment;
        (string Role, int? DepartmentId, string? DepartmentName) roleInfo;

        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);
            var state = await EnsureStateLoadedAsync(cancellationToken);
            var ticket = state.Tickets.FirstOrDefault(t => t.TicketSupportId == ticketId)
                ?? await LoadSingleTicketFromDbAsync(ticketId, cancellationToken);
            if (ticket is null || !CanEmployeeViewTicket(ticket, currentEmployeeId, roleInfo.Role, roleInfo.DepartmentId)) return null;
            if (!IsHeadOrDirector(roleInfo.Role)) throw new ArgumentException("Chỉ Trưởng phòng mới được chuyển yêu cầu sang phòng ban khác.");

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MasterDbContext>();
            var entity = await db.TicketSupports.FirstOrDefaultAsync(t => t.TicketSupportId == ticketId, cancellationToken);
            if (entity is null) return null;
            if (NormalizeStatus(entity.TicketStatus) == "Resolved") throw new ArgumentException("Yêu cầu hỗ trợ này đã hoàn thành và đóng, không thể chuyển phòng ban.");
            if (request.DepartmentId == (ticket.DepartmentId ?? ResolveDepartmentIdFromInput(null, ticket.Department)))
                throw new ArgumentException("Yêu cầu đang ở phòng ban này rồi.");

            var department = await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.DepartmentId == request.DepartmentId, cancellationToken);
            var toDepartment = !string.IsNullOrWhiteSpace(department?.DepartmentName) ? department.DepartmentName : GetDepartmentDisplayName(request.DepartmentId, null);
            // Without a head nobody would be told and the ticket would be stuck again.
            newHead = await FindDepartmentHeadAsync(db, request.DepartmentId, cancellationToken)
                ?? throw new ArgumentException($"{toDepartment} chưa có Trưởng phòng đang hoạt động để tiếp nhận yêu cầu.");

            fromDepartment = ticket.Department;
            var now = DateTime.UtcNow;
            var newHeadName = newHead.EmployeeDisplayName ?? newHead.EmployeeUsername ?? "Trưởng phòng";
            var content = $"Yêu cầu được chuyển từ {fromDepartment} sang {toDepartment} (Trưởng phòng {newHeadName} tiếp nhận).\nLý do: {reason}";
            var oldStatus = entity.TicketStatus;

            // Department, status, who holds it and the message are saved together.
            entity.DepartmentId = request.DepartmentId;
            entity.TicketStatus = "Open";
            entity.TicketResolution = null;
            entity.TicketResolvedAt = null;
            entity.UpdatedAt = now;
            var activeRows = await db.TicketSupportEmployees
                .Where(a => a.TicketSupportId == ticketId && a.TicketSupportEmployeeUnassignedAt == null)
                .ToListAsync(cancellationToken);
            foreach (var row in activeRows) row.TicketSupportEmployeeUnassignedAt = now;
            db.TicketSupportEmployees.Add(new TicketSupportEmployee
            {
                TicketSupportId = ticketId,
                EmployeeId = newHead.EmployeeId,
                TicketSupportEmployeeAssignmentRole = "DEPARTMENT_HEAD",
                TicketSupportEmployeeAssignedAt = now,
                TicketSupportEmployeeAssignedByEmployeeId = currentEmployeeId
            });
            db.TicketMessages.Add(new TicketMessage
            {
                TicketSupportId = ticketId,
                TicketMessageSenderEmployeeId = currentEmployeeId,
                TicketMessageContent = content,
                TicketMessageType = "TRANSFER",
                CreatedAt = now
            });
            await db.SaveChangesAsync(cancellationToken);
            await TryInsertTicketHistoryAsync(db, ticketId, currentEmployeeId, (int)newHead.EmployeeId, currentEmployeeId,
                oldStatus, "Open", $"{currentEmployeeName}: {content}", cancellationToken);

            var previousAssignees = ticket.Assignments
                .Where(a => a.AssignmentRole == "ASSIGNEE" && a.UnassignedAt == null && a.EmployeeId != currentEmployeeId)
                .Select(a => a.EmployeeId).Distinct().ToList();
            // The head who loses the ticket did not move it themselves this time.
            if (roleInfo.Role == DirectorRole && ticket.DepartmentHeadEmployeeId is { } formerHead && formerHead != newHead.EmployeeId && !previousAssignees.Contains(formerHead))
                previousAssignees.Add(formerHead);
            foreach (var assignment in ticket.Assignments.Where(a => a.UnassignedAt == null)) assignment.UnassignedAt = now;
            ticket.Assignments.Add(new TicketEmployeeAssignmentDto
            {
                TicketSupportEmployeeId = ticket.Assignments.Count + 1,
                TicketSupportId = ticketId,
                EmployeeId = (int)newHead.EmployeeId,
                EmployeeName = newHeadName,
                EmployeeCode = newHead.EmployeeCode,
                EmployeeEmail = newHead.EmployeeEmail,
                AssignmentRole = "DEPARTMENT_HEAD",
                AssignedAt = now,
                AssignedByEmployeeId = currentEmployeeId,
                AssignedByName = currentEmployeeName
            });
            var fromDepartmentId = ticket.DepartmentId;
            ticket.DepartmentId = request.DepartmentId;
            ticket.Department = toDepartment;
            ticket.DepartmentHeadEmployeeId = (int)newHead.EmployeeId;
            ticket.DepartmentHeadName = newHeadName;
            ticket.AssignedEmployeeId = null;
            ticket.AssignedEmployeeIds = [];
            ticket.AssignedEmployeeName = null;
            ticket.AssignedAt = null;
            ticket.TicketStatus = "Open";
            ticket.TicketResolution = null;
            ticket.TicketResolvedAt = null;
            ticket.UpdatedAt = now;
            ticket.Messages.Add(new SupportTicketMessageDto
            {
                TicketMessageId = state.NextMessageId++,
                TicketSupportId = ticketId,
                SenderEmployeeId = currentEmployeeId,
                SenderName = currentEmployeeName,
                IsFromEmployee = true,
                TicketMessageContent = content,
                TicketMessageType = "TRANSFER",
                CreatedAt = now
            });
            state.Tickets.RemoveAll(t => t.TicketSupportId == ticketId);
            state.Tickets.Insert(0, ticket);

            // Earlier employee notifications point to a ticket the old department can no longer open.
            state.AdminNotifications.RemoveAll(n => n.SubjectId == ticketId);
            foreach (var employeeId in previousAssignees)
            {
                state.AdminNotifications.Insert(0, TransferNotification(employeeId, fromDepartmentId, fromDepartment, MovedAwayActionKey,
                    $"Ticket [{ticket.TicketCode}] đã chuyển sang {toDepartment}", "Bạn không cần xử lý yêu cầu này nữa."));
            }
            state.AdminNotifications.Insert(0, TransferNotification((int)newHead.EmployeeId, request.DepartmentId, toDepartment, "transferred-ticket",
                $"Yêu cầu được chuyển tới phòng bạn: [{ticket.TicketCode}]",
                $"{(roleInfo.Role == DirectorRole ? $"Giám đốc {currentEmployeeName}" : $"{currentEmployeeName} ({fromDepartment})")} chuyển: {ticket.TicketSubject}. Lý do: {TruncatePreview(reason, 160)}"));
            AddCustomerNotification(state, ticket, $"Yêu cầu [{ticket.TicketCode}] đã chuyển sang {toDepartment}",
                $"Bạn đã gửi tới {fromDepartment}, nhưng nội dung này do {toDepartment} phụ trách. Trưởng phòng {newHeadName} sẽ tiếp nhận, bạn không cần gửi lại. "
                + $"Lần sau với nội dung tương tự, hãy chọn {toDepartment}.", "ticket-transferred");

            await SaveStateAsync(state, cancellationToken);
            transferred = CloneTicket(ticket);

            AdminNotificationDto TransferNotification(int employeeId, int? departmentId, string departmentName, string actionKey, string title, string body) => new()
            {
                NotificationId = state.NextNotificationId++,
                Title = title,
                Body = body,
                SubjectType = "SupportTicket",
                SubjectId = ticketId,
                TicketCode = ticket.TicketCode,
                TenantName = ticket.TenantName,
                TenantCode = ticket.TenantCode,
                Priority = ticket.TicketPriority,
                DepartmentId = departmentId,
                Department = departmentName,
                TargetEmployeeId = employeeId,
                ActionKey = actionKey,
                CreatedAtUtc = now
            };
        }
        finally
        {
            StoreLock.Release();
        }

        await Task.WhenAll(
            SendTransferNoticeToHeadAsync(transferred, newHead, fromDepartment, currentEmployeeName, reason),
            SendTransferNoticeToCustomerAsync(transferred, fromDepartment, reason));
        return CloneTicketWithViewer(transferred, roleInfo.Role, currentEmployeeId, roleInfo.DepartmentId);
    }

    private const string MovedAwayActionKey = "ticket-moved-away";

    /// <summary>A page left open after the ticket went to another department must not act on it any more.</summary>
    private static void EnsureStillInDepartment(SupportTicketDto? ticket, int employeeId, string role, int? departmentId)
    {
        if (ticket is not null && role == "DEPARTMENT_HEAD" && !CanEmployeeViewTicket(ticket, employeeId, role, departmentId))
            throw new ArgumentException("Yêu cầu này không còn thuộc phòng ban của bạn.");
    }

    public async Task<SupportTicketDto?> StaffCompleteAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        StaffCompleteTicketRequestDto request,
        CancellationToken cancellationToken = default)
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);
            if (roleInfo.Role == "SYSADMIN") return null;

            var state = await EnsureStateLoadedAsync(cancellationToken);
            var ticket = state.Tickets.FirstOrDefault(t => t.TicketSupportId == ticketId)
                ?? await LoadSingleTicketFromDbAsync(ticketId, cancellationToken);
            if (ticket is null) return null;

            if (!CanEmployeeViewTicket(ticket, currentEmployeeId, roleInfo.Role, roleInfo.DepartmentId))
            {
                return null;
            }

            if (string.Equals(NormalizeStatus(ticket.TicketStatus), "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Yêu cầu hỗ trợ này đã hoàn thành và đóng, không thể gửi thêm báo cáo.");
            }

            // Nếu là nhân viên (STAFF), kiểm tra xem nhân viên này có đang là người phụ trách hiện tại không
            if (string.Equals(roleInfo.Role, "STAFF", StringComparison.OrdinalIgnoreCase))
            {
                var isActiveAssignee = ticket.AssignedEmployeeId == currentEmployeeId
                    || ticket.AssignedEmployeeIds.Contains(currentEmployeeId)
                    || ticket.Assignments.Any(a =>
                        a.EmployeeId == currentEmployeeId
                        && string.Equals(a.AssignmentRole, "ASSIGNEE", StringComparison.OrdinalIgnoreCase)
                        && a.UnassignedAt == null);

                if (!isActiveAssignee)
                {
                    throw new ArgumentException("Yêu cầu này đã được chuyển giao cho nhân sự khác phụ trách. Bạn chỉ có thể xem lịch sử.");
                }
            }

            var isUnresolved = string.Equals(request.ReportType, "UNRESOLVED", StringComparison.OrdinalIgnoreCase)
                || string.Equals(request.ReportType, "HANDOVER", StringComparison.OrdinalIgnoreCase);
            var msgType = isUnresolved ? "STAFF_REPORT" : "STAFF_COMPLETION";
            var msgContent = isUnresolved
                ? $"[Báo cáo chưa xử lý được / Đề xuất chuyển người] Nhân viên {currentEmployeeName} báo cáo lên Trưởng phòng:\n{request.Resolution.Trim()}"
                : $"[Báo cáo hoàn tất xử lý] Nhân viên {currentEmployeeName} đã xử lý xong và gửi kết quả lên Trưởng phòng:\n{request.Resolution.Trim()}";
            var newStatus = "PendingHeadApproval";

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<MasterDbContext>();

            if (db != null)
            {
                var ticketEntity = await db.TicketSupports.FirstOrDefaultAsync(t => t.TicketSupportId == ticketId, cancellationToken);
                if (ticketEntity != null)
                {
                    if (!isUnresolved)
                    {
                        ticketEntity.TicketResolution = request.Resolution.Trim();
                    }
                    ticketEntity.TicketStatus = newStatus;
                    ticketEntity.UpdatedAt = DateTime.UtcNow;

                    var msg = new TicketMessage
                    {
                        TicketSupportId = ticketId,
                        TicketMessageSenderEmployeeId = currentEmployeeId,
                        TicketMessageType = msgType,
                        TicketMessageContent = msgContent,
                        CreatedAt = DateTime.UtcNow
                    };
                    db.TicketMessages.Add(msg);

                    await db.SaveChangesAsync(cancellationToken);
                    await TryInsertTicketHistoryAsync(
                        db,
                        ticketId,
                        currentEmployeeId,
                        null,
                        currentEmployeeId,
                        "In_Progress",
                        newStatus,
                        isUnresolved
                            ? $"Nhân viên {currentEmployeeName} báo cáo chưa xử lý được / đề xuất chuyển người: {request.Resolution.Trim()}"
                            : $"Nhân viên {currentEmployeeName} gửi kết quả hoàn tất lên Trưởng phòng: {request.Resolution.Trim()}",
                        cancellationToken);
                }
            }

            if (!isUnresolved)
            {
                ticket.TicketResolution = request.Resolution.Trim();
            }
            ticket.TicketStatus = newStatus;
            ticket.UpdatedAt = DateTime.UtcNow;

            ticket.Messages.Add(new SupportTicketMessageDto
            {
                TicketMessageId = state.NextMessageId++,
                TicketSupportId = ticketId,
                SenderEmployeeId = currentEmployeeId,
                SenderName = currentEmployeeName,
                IsFromEmployee = true,
                TicketMessageContent = msgContent,
                TicketMessageType = msgType,
                CreatedAt = DateTime.UtcNow
            });

            state.Tickets.RemoveAll(t => t.TicketSupportId == ticketId);
            state.Tickets.Insert(0, ticket);

            state.AdminNotifications.Insert(0, new AdminNotificationDto
            {
                NotificationId = state.NextNotificationId++,
                SubjectType = "SupportTicket",
                SubjectId = ticket.TicketSupportId,
                TicketCode = ticket.TicketCode,
                TenantName = ticket.TenantName,
                TenantCode = ticket.TenantCode,
                Title = isUnresolved
                    ? $"[{ticket.Department}] NV {currentEmployeeName} đề xuất phân công lại {ticket.TicketCode}"
                    : $"[{ticket.Department}] NV {currentEmployeeName} báo cáo hoàn tất {ticket.TicketCode}",
                Body = isUnresolved
                    ? $"Nhân viên {currentEmployeeName} báo chưa xử lý được ticket '{ticket.TicketSubject}', cần Trưởng phòng điều phối người khác."
                    : $"Nhân viên {currentEmployeeName} đã gửi kết quả xử lý ticket '{ticket.TicketSubject}' lên Trưởng phòng.",
                Priority = ticket.TicketPriority,
                DepartmentId = ticket.DepartmentId,
                Department = ticket.Department,
                TargetEmployeeId = ticket.DepartmentHeadEmployeeId,
                ActionKey = isUnresolved ? "staff-unresolved-ticket" : "staff-completed-ticket",
                CreatedAtUtc = DateTime.UtcNow
            });

            await SaveStateAsync(state, cancellationToken);

            return CloneTicketWithViewer(ticket, roleInfo.Role, currentEmployeeId, roleInfo.DepartmentId);
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<SupportTicketDto?> HeadResolveAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        HeadResolveTicketRequestDto request,
        CancellationToken cancellationToken = default)
    {
        SupportTicketDto? resolvedTicket = null;
        string? noticeToEmail = null;
        string roleForViewer = "STAFF";
        int? deptForViewer = null;

        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);
            if (!IsHeadOrDirector(roleInfo.Role))
            {
                throw new ArgumentException("Chỉ Trưởng phòng mới được phép duyệt kết quả và phản hồi hoàn tất cho khách hàng.");
            }
            roleForViewer = roleInfo.Role;
            deptForViewer = roleInfo.DepartmentId;

            var state = await EnsureStateLoadedAsync(cancellationToken);
            var existingTicket = state.Tickets.FirstOrDefault(t => t.TicketSupportId == ticketId)
                ?? await LoadSingleTicketFromDbAsync(ticketId, cancellationToken);
            if (existingTicket is null) return null;
            if (string.Equals(NormalizeStatus(existingTicket.TicketStatus), "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Yêu cầu hỗ trợ này đã hoàn thành và đóng trước đó.");
            }
            EnsureStillInDepartment(existingTicket, currentEmployeeId, roleInfo.Role, roleInfo.DepartmentId);

            var roleLabel = ActorTitle(roleInfo.Role);
            var targetStatus = request.CloseTicket ? "Resolved" : "In_Progress";
            var resolutionText = request.Resolution;
            var customerNotice = !string.IsNullOrWhiteSpace(request.MessageToCustomer)
                ? request.MessageToCustomer
                : $"[Kết quả xử lý từ {roleLabel} {currentEmployeeName}]:\n{resolutionText}";

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<MasterDbContext>();

            if (db != null)
            {
                var ticketEntity = await db.TicketSupports.FirstOrDefaultAsync(t => t.TicketSupportId == ticketId, cancellationToken);
                if (ticketEntity != null)
                {
                    if (string.Equals(NormalizeStatus(ticketEntity.TicketStatus), "Resolved", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ArgumentException("Yêu cầu hỗ trợ này đã hoàn thành và đóng trước đó.");
                    }

                    var oldStatus = ticketEntity.TicketStatus ?? "In_Progress";
                    ticketEntity.TicketResolution = resolutionText;
                    ticketEntity.TicketStatus = targetStatus;
                    ticketEntity.TicketResolvedAt = DateTime.UtcNow;
                    if (request.CloseTicket) ticketEntity.TicketClosedAt = DateTime.UtcNow;
                    ticketEntity.UpdatedAt = DateTime.UtcNow;

                    var msg = new TicketMessage
                    {
                        TicketSupportId = ticketId,
                        TicketMessageSenderEmployeeId = currentEmployeeId,
                        TicketMessageType = "RESOLUTION",
                        TicketMessageContent = customerNotice,
                        CreatedAt = DateTime.UtcNow
                    };
                    db.TicketMessages.Add(msg);

                    await db.SaveChangesAsync(cancellationToken);
                    await TryInsertTicketHistoryAsync(
                        db,
                        ticketId,
                        currentEmployeeId,
                        null,
                        currentEmployeeId,
                        oldStatus,
                        targetStatus,
                        $"{roleLabel} {currentEmployeeName} gửi kết quả cho khách hàng: {customerNotice}",
                        cancellationToken);
                }
            }

            var ticket = existingTicket;
            if (ticket != null)
            {
                if (!CanEmployeeViewTicket(ticket, currentEmployeeId, roleInfo.Role, roleInfo.DepartmentId))
                {
                    return null;
                }

                // Nếu Trưởng phòng trực tiếp xử lý luôn mà chưa phân công nhân viên, gán Trưởng phòng là người xử lý
                if (!ticket.AssignedEmployeeId.HasValue || ticket.AssignedEmployeeId <= 0)
                {
                    ticket.AssignedEmployeeId = currentEmployeeId;
                    ticket.AssignedEmployeeIds = [currentEmployeeId];
                    ticket.AssignedEmployeeName = currentEmployeeName;
                    ticket.AssignedAt = DateTime.UtcNow;
                    if (!ticket.Assignments.Any(a => a.EmployeeId == currentEmployeeId && a.AssignmentRole == "ASSIGNEE"))
                    {
                        ticket.Assignments.Add(new TicketEmployeeAssignmentDto
                        {
                            TicketSupportEmployeeId = ticket.Assignments.Count + 1,
                            TicketSupportId = ticketId,
                            EmployeeId = currentEmployeeId,
                            EmployeeName = currentEmployeeName,
                            AssignmentRole = "ASSIGNEE",
                            AssignedAt = DateTime.UtcNow,
                            AssignedByEmployeeId = currentEmployeeId,
                            AssignedByName = currentEmployeeName
                        });
                    }
                }

                ticket.TicketResolution = resolutionText;
                ticket.TicketStatus = targetStatus;
                ticket.TicketResolvedAt = DateTime.UtcNow;
                if (request.CloseTicket) ticket.TicketClosedAt = DateTime.UtcNow;
                ticket.UpdatedAt = DateTime.UtcNow;

                ticket.Messages.Add(new SupportTicketMessageDto
                {
                    TicketMessageId = state.NextMessageId++,
                    TicketSupportId = ticketId,
                    SenderEmployeeId = currentEmployeeId,
                    SenderName = currentEmployeeName,
                    IsFromEmployee = true,
                    TicketMessageContent = customerNotice,
                    TicketMessageType = "RESOLUTION",
                    CreatedAt = DateTime.UtcNow
                });

                state.Tickets.RemoveAll(t => t.TicketSupportId == ticketId);
                state.Tickets.Insert(0, ticket);

                var notifTitle = request.CloseTicket
                    ? $"Có kết quả xử lý yêu cầu [{ticket.TicketCode}]"
                    : $"{roleLabel} cập nhật kết quả [{ticket.TicketCode}]";
                var notifBody = $"{currentEmployeeName} ({ticket.Department}): {TruncatePreview(customerNotice, 160)}";
                AddCustomerNotification(state, ticket, notifTitle, notifBody, request.CloseTicket ? "ticket-resolved" : "ticket-updated");

                // Thông báo trên phần mềm cho các nhân viên được phân công
                if (ticket.AssignedEmployeeIds is { Count: > 0 })
                {
                    foreach (var staffId in ticket.AssignedEmployeeIds.Where(id => id != currentEmployeeId))
                    {
                        state.AdminNotifications.Insert(0, new AdminNotificationDto
                        {
                            NotificationId = state.NextNotificationId++,
                            Title = request.CloseTicket
                                ? $"Yêu cầu [{ticket.TicketCode}] đã hoàn thành"
                                : $"Yêu cầu [{ticket.TicketCode}] có cập nhật kết quả",
                            Body = $"{roleLabel} {currentEmployeeName} đã {(request.CloseTicket ? "gửi kết quả và đóng phiếu" : "cập nhật kết quả")}: {ticket.TicketSubject}",
                            SubjectType = "SupportTicket",
                            SubjectId = ticket.TicketSupportId,
                            TicketCode = ticket.TicketCode,
                            TenantName = ticket.TenantName,
                            TenantCode = ticket.TenantCode,
                            Priority = ticket.TicketPriority,
                            DepartmentId = ticket.DepartmentId,
                            Department = ticket.Department,
                            TargetEmployeeId = staffId,
                            ActionKey = request.CloseTicket ? "ticket-resolved" : "ticket-updated",
                            CreatedAtUtc = DateTime.UtcNow
                        });
                    }
                }

                TellHeadAboutDirector(state, ticket, roleInfo.Role, ticket.AssignedEmployeeIds, $"Giám đốc đã gửi kết quả Ticket [{ticket.TicketCode}] cho khách",
                    $"Giám đốc {currentEmployeeName} đã {(request.CloseTicket ? "gửi kết quả và đóng phiếu" : "cập nhật kết quả")}: {ticket.TicketSubject}", "director-resolved");
                await SaveStateAsync(state, cancellationToken);
                resolvedTicket = ticket;
                noticeToEmail = customerNotice;
            }
        }
        finally
        {
            StoreLock.Release();
        }

        if (resolvedTicket != null && !string.IsNullOrWhiteSpace(noticeToEmail))
        {
            await SendResolutionNoticeToCustomerAsync(resolvedTicket, noticeToEmail, currentEmployeeName, request.CloseTicket);
        }

        return resolvedTicket is null ? null : CloneTicketWithViewer(resolvedTicket, roleForViewer, currentEmployeeId, deptForViewer);
    }

    public async Task<SupportTicketMessageDto?> AddCustomerMessageAsync(
        int ticketId,
        int tenantId,
        string tenantCode,
        string tenantName,
        int employeeId,
        string senderName,
        CustomerReplyTicketRequestDto request,
        CancellationToken cancellationToken = default)
    {
        // employeeId ở luồng khách là CUSTOMER.customer_id của người gửi; không có khách thì không ghi thay cho khách 1.
        if (employeeId <= 0) throw new ArgumentException("Thiếu khách hàng gửi tin nhắn.");
        request.AttachmentUrls = UploadedImages.SupportImages([request.AttachmentUrl, .. request.AttachmentUrls ?? []]);
        request.AttachmentUrl = null;
        SupportTicketDto? updatedTicket = null;
        SupportTicketMessageDto? createdMsg = null;

        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var state = await EnsureStateLoadedAsync(cancellationToken);
            var ticket = state.Tickets.FirstOrDefault(t => t.TicketSupportId == ticketId)
                ?? await LoadSingleTicketFromDbAsync(ticketId, cancellationToken);
            if (ticket is null || !BelongsToCustomerTenant(ticket, tenantId, tenantCode, employeeId)) return null;

            if (string.Equals(NormalizeStatus(ticket.TicketStatus), "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Yêu cầu hỗ trợ này đã hoàn thành và đóng. Bấm Mở lại yêu cầu nếu vấn đề chưa được giải quyết.");
            }

            var rawContent = (request.MessageContent ?? request.Content ?? string.Empty).Trim();
            var attUrls = request.AttachmentUrls?.Where(u => !string.IsNullOrWhiteSpace(u)).ToList() ?? [];
            if (!string.IsNullOrWhiteSpace(request.AttachmentUrl) && !attUrls.Contains(request.AttachmentUrl))
            {
                attUrls.Insert(0, request.AttachmentUrl);
            }
            var attNames = request.AttachmentNames?.Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? [];
            if (!string.IsNullOrWhiteSpace(request.AttachmentName) && !attNames.Contains(request.AttachmentName))
            {
                attNames.Insert(0, request.AttachmentName);
            }

            var firstUrl = attUrls.FirstOrDefault();
            var firstName = attNames.FirstOrDefault();

            if (string.IsNullOrWhiteSpace(rawContent) && string.IsNullOrWhiteSpace(firstUrl))
            {
                return null;
            }
            var content = string.IsNullOrWhiteSpace(rawContent) ? "[Hình ảnh đính kèm]" : rawContent;

            using (var scope = _scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetService<MasterDbContext>();
                if (db != null)
                {
                    try
                    {
                        var entity = new TicketMessage
                        {
                            TicketSupportId = ticketId,
                            TicketMessageSenderCustomerId = employeeId,
                            TicketMessageContent = content,
                            TicketMessageType = "CUSTOMER_REPLY",
                            CreatedAt = DateTime.UtcNow
                        };
                        db.TicketMessages.Add(entity);
                        await db.SaveChangesAsync(cancellationToken);

                        if (!string.IsNullOrWhiteSpace(firstUrl) || !string.IsNullOrWhiteSpace(firstName))
                        {
                            var safeDbUrl = firstUrl != null && firstUrl.Length > 950
                                ? (firstName ?? "image-attachment.png")
                                : (firstUrl ?? firstName);
                            var safeDbName = firstName != null && firstName.Length > 950
                                ? firstName[..950]
                                : firstName;

                            await TryInsertTicketAttachmentAsync(db, entity.TicketMessageId, safeDbUrl, safeDbName, cancellationToken);
                        }
                    }
                    catch (Exception ex)
                    {
                        // Tin nhắn vẫn được giữ trong kho ticket; chỉ bản ghi trong database bị thiếu.
                        _logger.LogError(ex, "Không lưu được tin nhắn của khách hàng vào database cho ticket {TicketId}.", ticketId);
                    }
                }
            }

            var msg = new SupportTicketMessageDto
            {
                TicketMessageId = state.NextMessageId++,
                TicketSupportId = ticketId,
                SenderCustomerId = employeeId,
                SenderName = senderName,
                IsFromEmployee = false,
                TicketMessageContent = content,
                TicketMessageType = "CUSTOMER_REPLY",
                TicketMessageAttachmentName = firstName,
                TicketMessageAttachmentUrl = firstUrl,
                AttachmentUrls = attUrls,
                AttachmentNames = attNames,
                CreatedAt = DateTime.UtcNow
            };

            ticket.Messages.Add(msg);
            ticket.UpdatedAt = DateTime.UtcNow;
            state.Tickets.RemoveAll(t => t.TicketSupportId == ticketId);
            state.Tickets.Insert(0, ticket);

            // Chỉ tạo thông báo tin nhắn khách hàng cho Trưởng phòng (vì chỉ Trưởng phòng mới nhắn tin với khách hàng)
            var targetEmpId = ticket.DepartmentHeadEmployeeId ?? ticket.AssignedEmployeeId;
            state.AdminNotifications.Insert(0, new AdminNotificationDto
            {
                NotificationId = state.NextNotificationId++,
                SubjectType = "SupportTicket",
                SubjectId = ticket.TicketSupportId,
                TicketCode = ticket.TicketCode,
                TenantName = ticket.TenantName,
                TenantCode = ticket.TenantCode,
                Title = $"[{ticket.Department}] Khách hàng nhắn tin {ticket.TicketCode}",
                Body = $"{senderName}: {content}",
                Priority = ticket.TicketPriority,
                DepartmentId = ticket.DepartmentId,
                Department = ticket.Department,
                TargetEmployeeId = targetEmpId,
                ActionKey = "customer-replied-ticket",
                CreatedAtUtc = DateTime.UtcNow
            });

            await SaveStateAsync(state, cancellationToken);
            updatedTicket = ticket;
            createdMsg = msg;
        }
        finally
        {
            StoreLock.Release();
        }

        // Gửi mail chỉ áp dụng cho 3 trường hợp nghiệp vụ chính theo yêu cầu (Khách tạo ticket, Phân công nhân viên, Gửi kết quả xử lý)
        return createdMsg;
    }

    public async Task<SupportTicketMessageDto?> AddStaffMessageAsync(
        int ticketId,
        int employeeId,
        string employeeName,
        string content,
        bool isInternalNote = false,
        string? attachmentUrl = null,
        string? attachmentName = null,
        CancellationToken cancellationToken = default)
    {
        attachmentUrl = UploadedImages.SupportImages([attachmentUrl]).FirstOrDefault();
        SupportTicketDto? updatedTicket = null;
        SupportTicketMessageDto? createdMsg = null;

        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var normalizedContent = (content ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(normalizedContent) && string.IsNullOrWhiteSpace(attachmentUrl))
            {
                return null;
            }
            if (string.IsNullOrWhiteSpace(normalizedContent))
            {
                normalizedContent = "[Hình ảnh đính kèm]";
            }

            var roleInfo = await ResolveEmployeeRoleInfoAsync(employeeId, cancellationToken);
            // Chỉ Trưởng phòng (DEPARTMENT_HEAD) mới được nhắn tin trao đổi trực tiếp với khách hàng; Nhân viên được phân công (STAFF) và SYSADMIN không nhắn tin.
            if (!IsHeadOrDirector(roleInfo.Role))
            {
                throw new ArgumentException("Chỉ Trưởng phòng mới được phép nhắn tin trao đổi với khách hàng.");
            }

            var state = await EnsureStateLoadedAsync(cancellationToken);
            var ticket = state.Tickets.FirstOrDefault(t => t.TicketSupportId == ticketId)
                ?? await LoadSingleTicketFromDbAsync(ticketId, cancellationToken);
            if (ticket is null) return null;

            if (!CanEmployeeViewTicket(ticket, employeeId, roleInfo.Role, roleInfo.DepartmentId))
            {
                return null;
            }

            if (string.Equals(NormalizeStatus(ticket.TicketStatus), "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Yêu cầu hỗ trợ này đã hoàn thành và đóng, không thể gửi thêm tin nhắn.");
            }

            using (var scope = _scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetService<MasterDbContext>();
                if (db != null)
                {
                    try
                    {
                        var entity = new TicketMessage
                        {
                            TicketSupportId = ticketId,
                            TicketMessageSenderEmployeeId = employeeId,
                            TicketMessageContent = normalizedContent,
                            TicketMessageType = isInternalNote ? "INTERNAL_NOTE" : "STAFF_REPLY",
                            CreatedAt = DateTime.UtcNow
                        };
                        db.TicketMessages.Add(entity);
                        await db.SaveChangesAsync(cancellationToken);

                        if (!string.IsNullOrWhiteSpace(attachmentUrl) || !string.IsNullOrWhiteSpace(attachmentName))
                        {
                            var safeDbUrl = attachmentUrl != null && attachmentUrl.Length > 950
                                ? (attachmentName ?? "image-attachment.png")
                                : (attachmentUrl ?? attachmentName);
                            var safeDbName = attachmentName != null && attachmentName.Length > 950
                                ? attachmentName[..950]
                                : attachmentName;

                            await TryInsertTicketAttachmentAsync(db, entity.TicketMessageId, safeDbUrl, safeDbName, cancellationToken);
                        }
                    }
                    catch (Exception ex)
                    {
                        // Tin nhắn vẫn được giữ trong kho ticket; chỉ bản ghi trong database bị thiếu.
                        _logger.LogError(ex, "Không lưu được tin nhắn của nhân viên vào database cho ticket {TicketId}.", ticketId);
                    }
                }
            }

            var msg = new SupportTicketMessageDto
            {
                TicketMessageId = state.NextMessageId++,
                TicketSupportId = ticketId,
                SenderEmployeeId = employeeId,
                SenderName = employeeName,
                IsFromEmployee = true,
                TicketMessageContent = normalizedContent,
                TicketMessageType = isInternalNote ? "INTERNAL_NOTE" : "STAFF_REPLY",
                TicketMessageAttachmentName = attachmentName,
                TicketMessageAttachmentUrl = attachmentUrl,
                AttachmentUrls = !string.IsNullOrWhiteSpace(attachmentUrl) ? [attachmentUrl] : [],
                AttachmentNames = !string.IsNullOrWhiteSpace(attachmentName) ? [attachmentName] : [],
                CreatedAt = DateTime.UtcNow
            };

            ticket.Messages.Add(msg);
            ticket.UpdatedAt = DateTime.UtcNow;
            state.Tickets.RemoveAll(t => t.TicketSupportId == ticketId);
            state.Tickets.Insert(0, ticket);

            if (!isInternalNote)
            {
                AddCustomerNotification(
                    state,
                    ticket,
                    $"Phản hồi mới cho yêu cầu [{ticket.TicketCode}]",
                    $"{employeeName} ({ticket.Department}): {TruncatePreview(normalizedContent, 160)}",
                    "admin-replied-ticket");
            }

            await SaveStateAsync(state, cancellationToken);
            updatedTicket = ticket;
            createdMsg = msg;
        }
        finally
        {
            StoreLock.Release();
        }

        // Gửi mail chỉ áp dụng khi Trưởng phòng gửi kết quả chính thức (HeadResolveAsync), không gửi mail ở chat nội bộ / trao đổi tin nhắn
        return createdMsg;
    }

    public async Task<SupportTicketMessageDto?> AddAdminMessageAsync(
        int ticketId,
        int systemAdminId,
        string adminFullName,
        AdminReplyTicketRequestDto request,
        CancellationToken cancellationToken = default)
    {
        request.AttachmentUrls = UploadedImages.SupportImages([request.AttachmentUrl, .. request.AttachmentUrls ?? []]);
        request.AttachmentUrl = null;
        var attUrl = !string.IsNullOrWhiteSpace(request.AttachmentUrl)
            ? request.AttachmentUrl
            : request.AttachmentUrls?.FirstOrDefault(u => !string.IsNullOrWhiteSpace(u));
        var attName = !string.IsNullOrWhiteSpace(request.AttachmentName)
            ? request.AttachmentName
            : request.AttachmentNames?.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));

        return await AddStaffMessageAsync(
            ticketId,
            systemAdminId,
            adminFullName,
            request.MessageContent ?? string.Empty,
            request.IsInternalNote ?? false,
            attUrl,
            attName,
            cancellationToken);
    }

    /// <summary>
    /// The customer is not satisfied with the result: a closed (Resolved) ticket of theirs goes back to work. It returns to its
    /// assignees (In_Progress) or to the department head (Open); the reason is kept as a customer message and the head is notified.
    /// </summary>
    public async Task<SupportTicketDto?> ReopenByCustomerAsync(int ticketId, int customerId, string customerName, string? reason, CancellationToken cancellationToken = default)
    {
        if (customerId <= 0) throw new ArgumentException("Thiếu khách hàng mở lại yêu cầu.");
        var why = (reason ?? string.Empty).Trim();
        if (why.Length is < 5 or > 2000) throw new ArgumentException("Cho biết lý do mở lại yêu cầu (5–2000 ký tự).");
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var state = await EnsureStateLoadedAsync(cancellationToken);
            var ticket = state.Tickets.FirstOrDefault(t => t.TicketSupportId == ticketId)
                ?? await LoadSingleTicketFromDbAsync(ticketId, cancellationToken);
            if (ticket is null || !BelongsToCustomerTenant(ticket, 0, string.Empty, customerId)) return null;
            if (!string.Equals(NormalizeStatus(ticket.TicketStatus), "Resolved", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Chỉ mở lại được yêu cầu đã đóng.");
            var now = DateTime.UtcNow;
            var assigned = ticket.AssignedEmployeeIds is { Count: > 0 } || ticket.AssignedEmployeeId is > 0;
            var newStatus = assigned ? "In_Progress" : "Open";
            var content = "Khách hàng mở lại yêu cầu: " + why;

            using (var scope = _scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetService<MasterDbContext>();
                var entity = db is null ? null : await db.TicketSupports.FirstOrDefaultAsync(t => t.TicketSupportId == ticketId, cancellationToken);
                if (db is not null && entity is not null)
                {
                    var oldStatus = entity.TicketStatus;
                    entity.TicketStatus = newStatus;
                    entity.TicketResolvedAt = null;
                    entity.TicketClosedAt = null;
                    entity.UpdatedAt = now;
                    db.TicketMessages.Add(new TicketMessage
                    {
                        TicketSupportId = ticketId,
                        TicketMessageSenderCustomerId = customerId,
                        TicketMessageContent = content,
                        TicketMessageType = "CUSTOMER_REPLY",
                        CreatedAt = now
                    });
                    await db.SaveChangesAsync(cancellationToken);
                    await TryInsertTicketHistoryAsync(db, ticketId, null, null, null, oldStatus, newStatus, content, cancellationToken);
                }
            }

            ticket.TicketStatus = newStatus;
            ticket.TicketResolvedAt = null;
            ticket.TicketClosedAt = null;
            ticket.UpdatedAt = now;
            ticket.Messages.Add(new SupportTicketMessageDto
            {
                TicketMessageId = state.NextMessageId++, TicketSupportId = ticketId, SenderCustomerId = customerId, SenderName = customerName,
                IsFromEmployee = false, TicketMessageContent = content, TicketMessageType = "CUSTOMER_REPLY", CreatedAt = now
            });
            state.Tickets.RemoveAll(t => t.TicketSupportId == ticketId);
            state.Tickets.Insert(0, ticket);
            state.AdminNotifications.Insert(0, new AdminNotificationDto
            {
                NotificationId = state.NextNotificationId++, SubjectType = "SupportTicket", SubjectId = ticket.TicketSupportId, TicketCode = ticket.TicketCode,
                TenantName = ticket.TenantName, TenantCode = ticket.TenantCode, Title = $"[{ticket.Department}] Khách hàng mở lại {ticket.TicketCode}",
                Body = $"{customerName}: {TruncatePreview(why, 160)}", Priority = ticket.TicketPriority, DepartmentId = ticket.DepartmentId, Department = ticket.Department,
                TargetEmployeeId = ticket.DepartmentHeadEmployeeId ?? ticket.AssignedEmployeeId, ActionKey = "customer-reopened-ticket", CreatedAtUtc = now
            });
            await SaveStateAsync(state, cancellationToken);
            return CloneTicketWithViewer(ticket, "CUSTOMER", customerId, null);
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<SupportTicketDto?> UpdateTicketStatusAsync(
        int ticketId,
        int systemAdminId,
        string adminFullName,
        UpdateTicketStatusRequestDto request,
        CancellationToken cancellationToken = default)
    {
        SupportTicketDto? updatedTicket = null;
        bool shouldNotifyCustomer = false;
        string? resolutionNotice = null;
        string roleForViewer = "STAFF";
        int? deptForViewer = null;

        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(systemAdminId, cancellationToken);
            roleForViewer = roleInfo.Role;
            deptForViewer = roleInfo.DepartmentId;

            var normalizedStatus = NormalizeStatus(request.Status);

            var state = await EnsureStateLoadedAsync(cancellationToken);
            var ticket = state.Tickets.FirstOrDefault(t => t.TicketSupportId == ticketId);
            if (ticket is null) return null;

            if (!CanEmployeeViewTicket(ticket, systemAdminId, roleInfo.Role, roleInfo.DepartmentId))
            {
                return null;
            }
            if (!IsHeadOrDirector(roleInfo.Role))
            {
                throw new ArgumentException("Chỉ Trưởng phòng mới có quyền cập nhật trạng thái phiếu hỗ trợ.");
            }
            var wasResolved = string.Equals(ticket.TicketStatus, "Resolved", StringComparison.OrdinalIgnoreCase);
            if (wasResolved)
            {
                throw new ArgumentException("Yêu cầu hỗ trợ này đã hoàn thành và đóng, không thể thay đổi trạng thái.");
            }

            using (var scope = _scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetService<MasterDbContext>();
                if (db != null)
                {
                    var entity = await db.TicketSupports.FirstOrDefaultAsync(t => t.TicketSupportId == ticketId, cancellationToken);
                    if (entity != null)
                    {
                        var oldStatus = entity.TicketStatus;
                        entity.TicketStatus = normalizedStatus;
                        if (!string.IsNullOrWhiteSpace(request.Resolution)) entity.TicketResolution = request.Resolution;
                        if (normalizedStatus == "Resolved")
                        {
                            entity.TicketResolvedAt = DateTime.UtcNow;
                            entity.TicketClosedAt = DateTime.UtcNow;
                        }
                        entity.UpdatedAt = DateTime.UtcNow;

                        await db.SaveChangesAsync(cancellationToken);
                        await TryInsertTicketHistoryAsync(
                            db,
                            ticketId,
                            null,
                            null,
                            systemAdminId > 0 ? systemAdminId : null,
                            oldStatus,
                            normalizedStatus,
                            request.Resolution,
                            cancellationToken);
                    }
                }
            }

            ticket.TicketStatus = normalizedStatus;
            if (!string.IsNullOrWhiteSpace(request.Resolution))
            {
                ticket.TicketResolution = request.Resolution;
            }
            if (normalizedStatus == "Resolved")
            {
                ticket.TicketResolvedAt = DateTime.UtcNow;
                ticket.TicketClosedAt = DateTime.UtcNow;
                if (!wasResolved)
                {
                    var notice = string.IsNullOrWhiteSpace(request.Resolution)
                        ? "Yêu cầu hỗ trợ của bạn đã được xử lý hoàn tất."
                        : request.Resolution.Trim();
                    AddCustomerNotification(
                        state,
                        ticket,
                        $"Có kết quả xử lý yêu cầu [{ticket.TicketCode}]",
                        $"{adminFullName} ({ticket.Department}): {TruncatePreview(notice, 160)}",
                        "ticket-resolved");
                    shouldNotifyCustomer = true;
                    resolutionNotice = notice;
                }
            }
            ticket.UpdatedAt = DateTime.UtcNow;

            await SaveStateAsync(state, cancellationToken);
            updatedTicket = ticket;
        }
        finally
        {
            StoreLock.Release();
        }

        if (shouldNotifyCustomer && updatedTicket != null && !string.IsNullOrWhiteSpace(resolutionNotice))
        {
            await SendResolutionNoticeToCustomerAsync(updatedTicket, resolutionNotice, adminFullName, isClosed: true);
        }

        return updatedTicket is null ? null : CloneTicketWithViewer(updatedTicket, roleForViewer, systemAdminId, deptForViewer);
    }

    public async Task<(IReadOnlyList<AdminNotificationDto> Items, int UnreadCount)> GetAdminNotificationsAsync(
        int currentEmployeeId,
        string? status,
        int limit,
        CancellationToken cancellationToken = default)
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);
            // System Admin KHÔNG nhận thông báo yêu cầu hỗ trợ
            if (roleInfo.Role == "SYSADMIN")
            {
                return ([], 0);
            }

            var state = await EnsureStateLoadedAsync(cancellationToken);
            var scopedList = FilterNotificationsForEmployee(state.AdminNotifications, state.Tickets, currentEmployeeId, roleInfo.Role, roleInfo.DepartmentId).ToList();

            IEnumerable<AdminNotificationDto> query = scopedList;
            if (string.Equals(status, "unread", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(n => n.ReadAtUtc == null);
            }

            var unreadCount = scopedList.Count(n => n.ReadAtUtc == null);
            var items = query.Take(Math.Max(1, Math.Min(limit, 100))).ToList();

            return (items, unreadCount);
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<int> GetAdminUnreadNotificationCountAsync(int currentEmployeeId, CancellationToken cancellationToken = default)
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);
            if (roleInfo.Role == "SYSADMIN")
            {
                return 0;
            }

            var state = await EnsureStateLoadedAsync(cancellationToken);
            var scopedList = FilterNotificationsForEmployee(state.AdminNotifications, state.Tickets, currentEmployeeId, roleInfo.Role, roleInfo.DepartmentId);
            return scopedList.Count(n => n.ReadAtUtc == null);
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<bool> MarkAdminNotificationReadAsync(int currentEmployeeId, int notificationId, CancellationToken cancellationToken = default)
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);
            if (roleInfo.Role == "SYSADMIN") return false;

            var state = await EnsureStateLoadedAsync(cancellationToken);
            var scopedList = FilterNotificationsForEmployee(state.AdminNotifications, state.Tickets, currentEmployeeId, roleInfo.Role, roleInfo.DepartmentId);
            var notif = scopedList.FirstOrDefault(n => n.NotificationId == notificationId);
            if (notif is null) return false;

            notif.ReadAtUtc = DateTime.UtcNow;
            await SaveStateAsync(state, cancellationToken);
            return true;
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<int> MarkAllAdminNotificationsReadAsync(int currentEmployeeId, CancellationToken cancellationToken = default)
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);
            if (roleInfo.Role == "SYSADMIN") return 0;

            var state = await EnsureStateLoadedAsync(cancellationToken);
            var scopedList = FilterNotificationsForEmployee(state.AdminNotifications, state.Tickets, currentEmployeeId, roleInfo.Role, roleInfo.DepartmentId);
            var count = 0;
            foreach (var n in scopedList.Where(n => n.ReadAtUtc == null))
            {
                n.ReadAtUtc = DateTime.UtcNow;
                count++;
            }
            if (count > 0)
            {
                await SaveStateAsync(state, cancellationToken);
            }
            return count;
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<(IReadOnlyList<CustomerNotificationDto> Items, int UnreadCount)> GetCustomerNotificationsAsync(
        int customerId,
        string? status,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (customerId <= 0) return ([], 0);
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var state = await EnsureStateLoadedAsync(cancellationToken);
            var scopedList = state.CustomerNotifications
                .Where(n => n.CustomerId == customerId)
                .OrderByDescending(n => n.CreatedAtUtc)
                .ToList();

            IEnumerable<CustomerNotificationDto> query = scopedList;
            if (string.Equals(status, "unread", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(n => n.ReadAtUtc == null);
            }
            else if (string.Equals(status, "read", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(n => n.ReadAtUtc != null);
            }

            var unreadCount = scopedList.Count(n => n.ReadAtUtc == null);
            var items = query.Take(Math.Clamp(limit, 1, 100)).ToList();
            return (items, unreadCount);
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<int> GetCustomerUnreadNotificationCountAsync(int customerId, CancellationToken cancellationToken = default)
    {
        if (customerId <= 0) return 0;
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var state = await EnsureStateLoadedAsync(cancellationToken);
            return state.CustomerNotifications.Count(n => n.CustomerId == customerId && n.ReadAtUtc == null);
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<bool> MarkCustomerNotificationReadAsync(int customerId, int notificationId, CancellationToken cancellationToken = default)
    {
        if (customerId <= 0) return false;
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var state = await EnsureStateLoadedAsync(cancellationToken);
            var notif = state.CustomerNotifications.FirstOrDefault(n => n.CustomerId == customerId && n.NotificationId == notificationId);
            if (notif is null) return false;

            if (notif.ReadAtUtc is null)
            {
                notif.ReadAtUtc = DateTime.UtcNow;
                await SaveStateAsync(state, cancellationToken);
            }
            return true;
        }
        finally
        {
            StoreLock.Release();
        }
    }

    public async Task<int> MarkAllCustomerNotificationsReadAsync(int customerId, CancellationToken cancellationToken = default)
    {
        if (customerId <= 0) return 0;
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var state = await EnsureStateLoadedAsync(cancellationToken);
            var count = 0;
            foreach (var n in state.CustomerNotifications.Where(n => n.CustomerId == customerId && n.ReadAtUtc == null))
            {
                n.ReadAtUtc = DateTime.UtcNow;
                count++;
            }
            if (count > 0)
            {
                await SaveStateAsync(state, cancellationToken);
            }
            return count;
        }
        finally
        {
            StoreLock.Release();
        }
    }

    private static void AddCustomerNotification(
        SupportTicketStoreState state,
        SupportTicketDto ticket,
        string title,
        string body,
        string actionKey)
    {
        var customerId = ticket.CustomerId ?? ticket.CreatedByEmployeeId ?? 0;
        if (customerId <= 0) return;

        state.CustomerNotifications.Insert(0, new CustomerNotificationDto
        {
            NotificationId = state.NextNotificationId++,
            CustomerId = customerId,
            SubjectType = "SupportTicket",
            SubjectId = ticket.TicketSupportId,
            TicketCode = ticket.TicketCode,
            Department = ticket.Department,
            Priority = ticket.TicketPriority,
            Title = title,
            Body = body,
            ActionKey = actionKey,
            CreatedAtUtc = DateTime.UtcNow
        });
    }

    private static string TruncatePreview(string text, int maxLength)
    {
        var trimmed = (text ?? string.Empty).Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength] + "…";
    }

    public async Task<(string Role, int? DepartmentId, string? DepartmentName)> ResolveEmployeeRoleInfoAsync(
        int employeeId,
        CancellationToken ct = default)
    {
        if (employeeId <= 0)
        {
            return ("SYSADMIN", null, null);
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<MasterDbContext>();
            if (db == null)
            {
                return ("SYSADMIN", null, null);
            }


            var emp = await db.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);

            if (emp == null)
            {
                return ("SYSADMIN", null, null);
            }

            var empDeptMap = await LoadEmployeeDepartmentMapAsync(db, ct);
            var (role, deptId) = ClassifyEmployee(emp, empDeptMap);
            var deptName = deptId.HasValue ? GetDepartmentDisplayName(deptId.Value, null) : null;
            return (role, deptId, deptName);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Không thể xác định vai trò nhân viên {EmpId}", employeeId);
            return ("SYSADMIN", null, null);
        }
    }

    // ---------- Role & Department Scoping Helpers ----------

    /// <summary>Ban Giám Đốc: a department head's rights on the tickets of every department. Customers never address a ticket to them.</summary>
    private const string DirectorRole = "DIRECTOR";
    private static bool IsHeadOrDirector(string role) => role is "DEPARTMENT_HEAD" or DirectorRole;
    private static string ActorTitle(string role) => role == DirectorRole ? "Giám đốc" : "Trưởng phòng";

    /// <summary>The director acted on a department's ticket: its head must know, unless they are already told as one of the assignees.</summary>
    private static void TellHeadAboutDirector(SupportTicketStoreState state, SupportTicketDto ticket, string actorRole,
        IReadOnlyCollection<int> alreadyTold, string title, string body, string actionKey)
    {
        if (actorRole != DirectorRole || ticket.DepartmentHeadEmployeeId is not { } head || alreadyTold.Contains(head)) return;
        state.AdminNotifications.Insert(0, new AdminNotificationDto
        {
            NotificationId = state.NextNotificationId++,
            Title = title,
            Body = body,
            SubjectType = "SupportTicket",
            SubjectId = ticket.TicketSupportId,
            TicketCode = ticket.TicketCode,
            TenantName = ticket.TenantName,
            TenantCode = ticket.TenantCode,
            Priority = ticket.TicketPriority,
            DepartmentId = ticket.DepartmentId,
            Department = ticket.Department,
            TargetEmployeeId = head,
            ActionKey = actionKey,
            CreatedAtUtc = DateTime.UtcNow
        });
    }

    private static IEnumerable<AdminNotificationDto> FilterNotificationsForEmployee(
        IEnumerable<AdminNotificationDto> notifications,
        IReadOnlyList<SupportTicketDto> tickets,
        int employeeId,
        string role,
        int? departmentId)
    {
        // The director handles any ticket but is only told about their own ones; new tickets go to the department heads.
        if (role == DirectorRole) return notifications.Where(n => n.TargetEmployeeId == employeeId);

        // Chỉ nhân sự thuộc 2 phòng ban tiếp nhận (2: Kỹ thuật, 5: Hành chính) mới có thông báo ticket
        if (role == "SYSADMIN" || !departmentId.HasValue || (departmentId.Value != 2 && departmentId.Value != 5))
        {
            return [];
        }

        var ticketDict = tickets.ToDictionary(t => t.TicketSupportId);

        if (role == "DEPARTMENT_HEAD")
        {
            return notifications.Where(n =>
            {
                // Nếu thông báo chỉ định đích danh nhân viên khác (ví dụ thông báo giao việc cho nhân viên) thì không hiện cho Trưởng phòng
                if (n.TargetEmployeeId.HasValue && n.TargetEmployeeId.Value != employeeId && n.ActionKey is "assigned-ticket" or MovedAwayActionKey)
                {
                    return false;
                }

                if (n.TargetEmployeeId == employeeId) return true;
                if (departmentId.HasValue && n.DepartmentId == departmentId.Value) return true;

                if (ticketDict.TryGetValue(n.SubjectId, out var ticket))
                {
                    var ticketDeptId = ticket.DepartmentId ?? ResolveDepartmentIdFromInput(null, ticket.Department);
                    return departmentId.HasValue && ticketDeptId == departmentId.Value;
                }

                return false;
            });
        }

        if (role == "STAFF")
        {
            return notifications.Where(n =>
            {
                if (n.TargetEmployeeId == employeeId) return true;
                if (!n.TargetEmployeeId.HasValue && ticketDict.TryGetValue(n.SubjectId, out var ticket))
                {
                    return ticket.AssignedEmployeeId == employeeId
                        || ticket.Assignments.Any(a => a.EmployeeId == employeeId && a.AssignmentRole == "ASSIGNEE" && a.UnassignedAt == null);
                }
                return false;
            });
        }

        return [];
    }

    private static bool CanEmployeeViewTicket(
        SupportTicketDto t,
        int employeeId,
        string role,
        int? employeeDeptId)
    {
        if (employeeId <= 0)
        {
            return false;
        }

        if (role == DirectorRole) return true;

        // Chỉ nhân sự thuộc 2 phòng ban tiếp nhận (2: Kỹ thuật, 5: Hành chính) mới được xem và xử lý ticket
        if (!employeeDeptId.HasValue || (employeeDeptId.Value != 2 && employeeDeptId.Value != 5))
        {
            return false;
        }

        if (role == "SYSADMIN")
        {
            return false;
        }

        if (role == "DEPARTMENT_HEAD")
        {
            var ticketDeptId = t.DepartmentId ?? ResolveDepartmentIdFromInput(null, t.Department);
            if (employeeDeptId.HasValue && ticketDeptId == employeeDeptId.Value) return true;
            if (t.DepartmentHeadEmployeeId == employeeId) return true;
            if (t.AssignedEmployeeId == employeeId || t.AssignedEmployeeIds.Contains(employeeId)) return true;
            return false;
        }

        if (role == "STAFF")
        {
            if (t.AssignedEmployeeId == employeeId || t.AssignedEmployeeIds.Contains(employeeId)) return true;
            // Somebody taken off the ticket still reads its history, unless it went to another department.
            var inDepartment = (t.DepartmentId ?? ResolveDepartmentIdFromInput(null, t.Department)) == employeeDeptId.Value;
            return t.Assignments.Any(a =>
                a.EmployeeId == employeeId
                && (inDepartment || a.UnassignedAt == null)
                && string.Equals(a.AssignmentRole, "ASSIGNEE", StringComparison.OrdinalIgnoreCase));
        }

        return false;
    }

    private static bool BelongsToCustomerTenant(
        SupportTicketDto t,
        int tenantId,
        string tenantCode,
        int customerId)
    {
        // Khách hàng nào gửi yêu cầu thì CHỈ xem được yêu cầu do chính khách hàng đó gửi
        if (customerId > 0)
        {
            return t.CustomerId == customerId;
        }
        if (tenantId > 0 && t.TenantId == tenantId)
        {
            return true;
        }
        if (!string.IsNullOrWhiteSpace(tenantCode) && string.Equals(t.TenantCode, tenantCode, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return false;
    }

    public async Task<IReadOnlyList<SupportServiceItemDto>> GetAvailableServicesAsync(
        CancellationToken cancellationToken = default)
    {
        var defaultServices = new List<SupportServiceItemDto>
        {
            new() { ServiceId = 1, ServiceName = "Phần mềm quản lý hợp đồng", Description = "Phần mềm quản lý hợp đồng toàn diện" }
        };

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<MasterDbContext>();
            if (db == null) return defaultServices;

            var dbServices = await db.Services
                .AsNoTracking()
                .Where(s => s.ServiceStatus == 1)
                .OrderBy(s => s.ServiceId)
                .Select(s => new SupportServiceItemDto
                {
                    ServiceId = s.ServiceId,
                    ServiceName = s.ServiceName ?? $"Dịch vụ #{s.ServiceId}",
                    Description = s.ServiceMetadescription ?? s.ServiceUnitname
                })
                .ToListAsync(cancellationToken);

            foreach (var def in defaultServices)
            {
                if (!dbServices.Any(x => x.ServiceId == def.ServiceId || string.Equals(x.ServiceName, def.ServiceName, StringComparison.OrdinalIgnoreCase)))
                {
                    dbServices.Add(def);
                }
            }

            return dbServices;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Không đọc được danh sách dịch vụ hỗ trợ; dùng danh sách mặc định.");
            return defaultServices;
        }
    }

    private sealed record TicketAttachmentRow(long TicketMessageId, string? FileName1, string? FileName2);

    private static async Task WithConnectionAsync(MasterDbContext db, Func<System.Data.Common.DbConnection, Task> action, CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        var shouldClose = conn.State != System.Data.ConnectionState.Open;
        if (shouldClose) await conn.OpenAsync(ct);
        try
        {
            await action(conn);
        }
        finally
        {
            if (shouldClose) await conn.CloseAsync();
        }
    }

    private static void AddParam(System.Data.Common.DbCommand cmd, string name, object? value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value ?? DBNull.Value;
        cmd.Parameters.Add(p);
    }

    /// <summary>Phòng ban và trưởng phòng lấy từ dữ liệu: EMPLOYEE_DEPARTMENT + DEPARTMENT.department_manager_employee_id.</summary>
    private async Task<Dictionary<int, (int DepartmentId, bool IsHead)>> LoadEmployeeDepartmentMapAsync(MasterDbContext db, CancellationToken ct)
    {
        var map = new Dictionary<int, (int DepartmentId, bool IsHead)>();
        try
        {
            var rows = await db.EmployeeDepartments.AsNoTracking()
                .Join(db.Departments.AsNoTracking(), ed => ed.DepartmentId, d => d.DepartmentId,
                    (ed, d) => new { ed.EmployeeId, ed.DepartmentId, IsHead = d.DepartmentManagerEmployeeId == ed.EmployeeId })
                .ToListAsync(ct);
            foreach (var row in rows)
            {
                map[(int)row.EmployeeId] = ((int)row.DepartmentId, row.IsHead);
            }
        }
        catch (Exception ex)
        {
            // Không đọc được phòng ban: nhân viên được coi là chưa xếp phòng (ClassifyEmployee).
            _logger.LogError(ex, "Không đọc được phòng ban của nhân viên khi xử lý ticket.");
        }
        return map;
    }

    private async Task TryUpdateTicketDepartmentIdAsync(MasterDbContext db, long ticketId, int departmentId, CancellationToken ct)
    {
        try
        {
            await WithConnectionAsync(db, async conn =>
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "IF COL_LENGTH('dbo.TICKET_SUPPORT', 'department_id') IS NOT NULL UPDATE [TICKET_SUPPORT] SET [department_id] = @deptId WHERE [ticket_support_id] = @id";
                AddParam(cmd, "@deptId", departmentId);
                AddParam(cmd, "@id", ticketId);
                await cmd.ExecuteNonQueryAsync(ct);
            }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Không lưu được phòng ban {DepartmentId} cho ticket {TicketId}.", departmentId, ticketId);
        }
    }

    private async Task<Dictionary<long, int>> LoadTicketDepartmentIdsAsync(MasterDbContext db, IReadOnlyList<long> ticketIds, CancellationToken ct)
    {
        var map = new Dictionary<long, int>();
        if (ticketIds.Count == 0) return map;
        try
        {
            var rows = await db.TicketSupports.AsNoTracking()
                .Where(t => ticketIds.Contains(t.TicketSupportId) && t.DepartmentId != null)
                .Select(t => new { t.TicketSupportId, DepartmentId = t.DepartmentId!.Value })
                .ToListAsync(ct);
            foreach (var row in rows) map[row.TicketSupportId] = (int)row.DepartmentId;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Không đọc được phòng ban của {Count} ticket.", ticketIds.Count);
        }
        return map;
    }

    private async Task TryInsertTicketAttachmentAsync(MasterDbContext db, long messageId, string? fileName1, string? fileName2, CancellationToken ct)
    {
        try
        {
            await WithConnectionAsync(db, async conn =>
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "IF OBJECT_ID('dbo.TICKET_ATTACHMENTS', 'U') IS NOT NULL INSERT INTO [TICKET_ATTACHMENTS] ([ticket_message_id],[file_name_1],[file_name_2],[mime_type],[uploaded_at]) VALUES (@msgId,@f1,@f2,'image/png',SYSUTCDATETIME())";
                AddParam(cmd, "@msgId", messageId);
                AddParam(cmd, "@f1", fileName1);
                AddParam(cmd, "@f2", fileName2);
                await cmd.ExecuteNonQueryAsync(ct);
            }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Không lưu được tệp đính kèm của tin nhắn ticket {MessageId}.", messageId);
        }
    }

    private async Task<List<TicketAttachmentRow>> LoadTicketAttachmentsAsync(MasterDbContext db, IReadOnlyList<long> messageIds, CancellationToken ct)
    {
        var list = new List<TicketAttachmentRow>();
        if (messageIds.Count == 0) return list;
        try
        {
            await WithConnectionAsync(db, async conn =>
            {
                using var cmd = conn.CreateCommand();
                var idList = string.Join(",", messageIds);
                cmd.CommandText = $"IF OBJECT_ID('dbo.TICKET_ATTACHMENTS', 'U') IS NOT NULL SELECT [ticket_message_id], [file_name_1], [file_name_2] FROM [TICKET_ATTACHMENTS] WHERE [ticket_message_id] IN ({idList})";
                using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    list.Add(new TicketAttachmentRow(
                        reader.GetInt64(0),
                        reader.IsDBNull(1) ? null : reader.GetString(1),
                        reader.IsDBNull(2) ? null : reader.GetString(2)));
                }
            }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Không đọc được tệp đính kèm của {Count} tin nhắn ticket.", messageIds.Count);
        }
        return list;
    }

    private async Task TryInsertTicketHistoryAsync(
        MasterDbContext db,
        long ticketId,
        int? employeeStart,
        int? employeeFinished,
        int? changedByUserId,
        string? oldStatus,
        string? newStatus,
        string? notes,
        CancellationToken ct)
    {
        try
        {
            await WithConnectionAsync(db, async conn =>
            {
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "IF OBJECT_ID('dbo.TICKET_HISTORY', 'U') IS NOT NULL INSERT INTO [TICKET_HISTORY] ([ticket_support_id],[employee_id_start],[employee_id_finished],[changed_by_user_id],[old_status],[new_status],[notes],[changed_at]) VALUES (@tid,@s,@f,@u,@old,@new,@notes,SYSUTCDATETIME())";
                AddParam(cmd, "@tid", ticketId);
                AddParam(cmd, "@s", employeeStart);
                AddParam(cmd, "@f", employeeFinished);
                AddParam(cmd, "@u", changedByUserId);
                AddParam(cmd, "@old", oldStatus);
                AddParam(cmd, "@new", newStatus);
                AddParam(cmd, "@notes", notes);
                await cmd.ExecuteNonQueryAsync(ct);
            }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Không ghi được lịch sử ticket {TicketId} ({OldStatus} -> {NewStatus}).", ticketId, oldStatus, newStatus);
        }
    }

    private static (string Role, int? DepartmentId) ClassifyEmployee(Employee emp, Dictionary<int, (int DepartmentId, bool IsHead)> empDeptMap)
    {
        if (emp.EmployeeCode == "ADM-SYSADMIN" || emp.EmployeeUsername == "sysadmin")
        {
            return (DirectorRole, null);
        }

        // Chưa xếp phòng ban: không thuộc phòng nào, chỉ thấy ticket được giao đích danh.
        if (!empDeptMap.TryGetValue((int)emp.EmployeeId, out var membership))
        {
            var fallbackIsHead = emp.EmployeeUsername.StartsWith("head.");
            return (fallbackIsHead ? "DEPARTMENT_HEAD" : "STAFF", null);
        }

        // Ban Giám Đốc (phòng 1)
        if (membership.DepartmentId == 1)
        {
            return (DirectorRole, null);
        }

        var isHead = membership.IsHead;
        return (isHead ? "DEPARTMENT_HEAD" : "STAFF", membership.DepartmentId);
    }

    private async Task<Employee?> FindDepartmentHeadAsync(MasterDbContext db, int departmentId, CancellationToken ct)
    {
        var dept = await db.Departments.AsNoTracking()
            .FirstOrDefaultAsync(d => d.DepartmentId == departmentId, ct);

        if (dept?.DepartmentManagerEmployeeId.HasValue == true)
        {
            var manager = await db.Employees.AsNoTracking()
                .FirstOrDefaultAsync(e => e.EmployeeId == dept.DepartmentManagerEmployeeId.Value && e.EmployeeStatus == "ACTIVE", ct);
            if (manager != null)
            {
                return manager;
            }
        }

        var allEmps = await db.Employees
            .AsNoTracking()
            .Where(e => e.EmployeeStatus == "ACTIVE")
            .OrderBy(e => e.EmployeeId)
            .ToListAsync(ct);

        var empDeptMap = await LoadEmployeeDepartmentMapAsync(db, ct);

        foreach (var emp in allEmps)
        {
            var (role, deptId) = ClassifyEmployee(emp, empDeptMap);
            if (role == "DEPARTMENT_HEAD" && deptId == departmentId)
            {
                return emp;
            }
        }

        return null;
    }

    private static int ResolveDepartmentIdFromInput(int? departmentId, string? departmentText)
    {
        if (departmentId.HasValue && (departmentId.Value == 2 || departmentId.Value == 5))
        {
            return departmentId.Value;
        }

        var d = (departmentText ?? string.Empty).Trim().ToUpperInvariant();
        // There is no accounting department any more: questions about invoices and payments go to Hành chính.
        if (d.Contains("KẾ TOÁN") || d.Contains("TÀI CHÍNH") || d.Contains("ACCOUNT")) return 5;
        if (d.Contains("GÓP Ý") || d.Contains("PHÁP CHẾ") || d.Contains("HÀNH CHÍNH") || d.Contains("LEGAL")) return 5;
        return 2; // Mặc định: Phòng Kỹ Thuật & Hỗ Trợ (2)
    }

    private static string GetDepartmentDisplayName(int departmentId, string? fallback)
    {
        return departmentId switch
        {
            2 => "Phòng Kỹ Thuật & Hỗ Trợ",
            3 => "Phòng Kinh Doanh",
            5 => "Phòng Hành Chính - Pháp Chế",
            _ => !string.IsNullOrWhiteSpace(fallback) ? fallback : "Phòng Kỹ Thuật & Hỗ Trợ"
        };
    }

    // ---------- Helper methods & Db loaders ----------

    private async Task<List<SupportTicketDto>> LoadTicketsFromDbAsync(CancellationToken ct, int? limit = 100)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<MasterDbContext>();
            if (db == null) return [];

            var newest = db.TicketSupports
                .AsNoTracking()
                .Where(t => t.TicketStatus != DeletedStatus)
                .OrderByDescending(t => t.CreatedAt);
            var ticketEntities = await (limit is { } count ? newest.Take(count) : newest).ToListAsync(ct);

            return ticketEntities.Count == 0
                ? []
                : await HydrateTicketDtosAsync(db, ticketEntities, ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Không thể đọc tickets từ MasterDbContext, sử dụng file cache.");
            return [];
        }
    }

    private async Task<SupportTicketDto?> LoadSingleTicketFromDbAsync(int ticketId, CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<MasterDbContext>();
            if (db == null) return null;

            var entity = await db.TicketSupports
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.TicketSupportId == ticketId && t.TicketStatus != DeletedStatus, ct);

            if (entity == null) return null;

            var list = await HydrateTicketDtosAsync(db, [entity], ct);
            return list.FirstOrDefault();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Không thể đọc ticket {Id} từ MasterDbContext.", ticketId);
            return null;
        }
    }

    private async Task<List<SupportTicketDto>> HydrateTicketDtosAsync(
        MasterDbContext db,
        IReadOnlyList<TicketSupport> ticketEntities,
        CancellationToken ct)
    {
        var ticketIds = ticketEntities.Select(t => t.TicketSupportId).ToList();
        var deptIdMap = await LoadTicketDepartmentIdsAsync(db, ticketIds, ct);

        var messages = await db.TicketMessages
            .AsNoTracking()
            .Where(m => m.TicketSupportId.HasValue && ticketIds.Contains(m.TicketSupportId.Value))
            .ToListAsync(ct);

        var messageIds = messages.Select(m => m.TicketMessageId).ToList();
        var attachments = await LoadTicketAttachmentsAsync(db, messageIds, ct);

        var assignments = await db.TicketSupportEmployees
            .AsNoTracking()
            .Where(a => a.TicketSupportId.HasValue && ticketIds.Contains(a.TicketSupportId.Value))
            .ToListAsync(ct);

        var departments = await db.Departments.AsNoTracking().ToDictionaryAsync(d => d.DepartmentId, d => d.DepartmentName, ct);
        var employees = await db.Employees.AsNoTracking().ToDictionaryAsync(e => e.EmployeeId, ct);
        var services = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.ServiceId, s => s.ServiceName ?? string.Empty, ct);
        var customers = await db.Customers.AsNoTracking().ToDictionaryAsync(c => c.CustomerId, ct);
        var empDeptMap = await LoadEmployeeDepartmentMapAsync(db, ct);

        return ticketEntities.Select(e =>
        {
            int? resolvedDeptId = deptIdMap.TryGetValue(e.TicketSupportId, out var dId) ? dId : null;
            var ticketAssignments = assignments.Where(a => a.TicketSupportId == e.TicketSupportId).ToList();
            if (!resolvedDeptId.HasValue)
            {
                var headEmpId = ticketAssignments.FirstOrDefault(a => a.EmployeeId.HasValue)?.EmployeeId;
                if (headEmpId.HasValue && empDeptMap.TryGetValue((int)headEmpId.Value, out var membership))
                {
                    resolvedDeptId = membership.DepartmentId;
                }
            }
            return MapEntityToDto(
                e,
                resolvedDeptId,
                messages.Where(m => m.TicketSupportId == e.TicketSupportId).ToList(),
                attachments,
                ticketAssignments,
                departments,
                employees,
                services,
                customers);
        }).ToList();
    }

    /// <summary>Ticket times are stored in UTC, but SQL datetime loses that: without it the screens show them 7 hours early.</summary>
    private static DateTime? Utc(DateTime? value) => value is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;

    private static SupportTicketDto MapEntityToDto(
        TicketSupport e,
        int? departmentId,
        IReadOnlyList<TicketMessage> messages,
        IReadOnlyList<TicketAttachmentRow> attachments,
        IReadOnlyList<TicketSupportEmployee> assignments,
        Dictionary<long, string> departments,
        Dictionary<long, Employee> employees,
        Dictionary<long, string>? services = null,
        Dictionary<long, Customer>? customers = null)
    {
        var resolvedDeptId = departmentId ?? 2;
        var deptName = departments.TryGetValue(resolvedDeptId, out var dn)
            ? dn : GetDepartmentDisplayName(resolvedDeptId, null);

        string? serviceName = null;
        if (e.ServiceId.HasValue && services != null && services.TryGetValue(e.ServiceId.Value, out var sn) && !string.IsNullOrWhiteSpace(sn))
        {
            serviceName = sn;
        }

        Customer? cust = e.CustomerId.HasValue && customers != null && customers.TryGetValue(e.CustomerId.Value, out var c) ? c : null;
        var customerDisplayName = cust?.CustomerDisplayName ?? cust?.CustomerEmail ?? "Khách hàng";
        var customerCompany = cust?.CustomerDisplayName ?? string.Empty;
        var customerCode = cust?.CustomerPersonalPhone ?? string.Empty;

        var headAssignment = assignments
            .Where(a => a.TicketSupportEmployeeAssignmentRole == "DEPARTMENT_HEAD" && a.TicketSupportEmployeeUnassignedAt == null)
            .OrderByDescending(a => a.TicketSupportEmployeeAssignedAt)
            .FirstOrDefault()
            ?? assignments.FirstOrDefault(a => a.TicketSupportEmployeeAssignmentRole == "DEPARTMENT_HEAD");

        var activeStaffAssignments = assignments
            .Where(a => a.TicketSupportEmployeeAssignmentRole == "ASSIGNEE" && a.TicketSupportEmployeeUnassignedAt == null)
            .OrderBy(a => a.TicketSupportEmployeeAssignedAt)
            .ToList();

        var staffAssignment = activeStaffAssignments.LastOrDefault();

        Employee? headEmp = headAssignment?.EmployeeId != null && employees.TryGetValue(headAssignment.EmployeeId.Value, out var h) ? h : null;
        Employee? staffEmp = staffAssignment?.EmployeeId != null && employees.TryGetValue(staffAssignment.EmployeeId.Value, out var s) ? s : null;

        var activeStaffIds = activeStaffAssignments
            .Where(a => a.EmployeeId.HasValue)
            .Select(a => (int)a.EmployeeId!.Value)
            .Distinct()
            .ToList();

        var activeStaffNames = activeStaffIds
            .Select(id => employees.TryGetValue(id, out var emp)
                ? (emp.EmployeeDisplayName ?? emp.EmployeeUsername ?? $"NV #{id}")
                : $"NV #{id}")
            .ToList();

        var attachmentDict = attachments
            .GroupBy(a => a.TicketMessageId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return new SupportTicketDto
        {
            TicketSupportId = (int)e.TicketSupportId,
            CustomerId = (int?)e.CustomerId,
            TenantId = (int?)e.TenantId,
            TenantName = customerCompany,
            TenantCode = customerCode,
            CreatedByEmployeeId = (int?)e.CustomerId,
            CreatedByName = customerDisplayName,
            DepartmentId = resolvedDeptId,
            Department = deptName,
            ServiceId = e.ServiceId,
            ServiceName = serviceName,
            Module = serviceName ?? "Dịch vụ chung",
            TicketCode = e.TicketCode ?? $"TK-{e.TicketSupportId}",
            TicketSubject = e.TicketTitle ?? string.Empty,
            TicketDescription = e.TicketDescription ?? string.Empty,
            TicketPriority = NormalizePriority(e.TicketPriority),
            TicketStatus = NormalizeStatus(e.TicketStatus),
            TicketResolution = e.TicketResolution,
            TicketResolvedAt = Utc(e.TicketResolvedAt),
            TicketClosedAt = Utc(e.TicketClosedAt),
            CreatedAt = DateTime.SpecifyKind(e.CreatedAt, DateTimeKind.Utc),
            UpdatedAt = Utc(e.UpdatedAt),
            DepartmentHeadEmployeeId = headEmp != null ? (int)headEmp.EmployeeId : (int?)headAssignment?.EmployeeId,
            DepartmentHeadName = headEmp != null ? (headEmp.EmployeeDisplayName ?? headEmp.EmployeeUsername) : null,
            AssignedEmployeeId = activeStaffIds.Count > 0 ? activeStaffIds[0] : (staffEmp != null ? (int)staffEmp.EmployeeId : (int?)staffAssignment?.EmployeeId),
            AssignedEmployeeIds = activeStaffIds,
            AssignedEmployeeName = activeStaffNames.Count > 0
                ? string.Join(", ", activeStaffNames)
                : (staffEmp != null ? (staffEmp.EmployeeDisplayName ?? staffEmp.EmployeeUsername) : null),
            AssignedAt = Utc(staffAssignment?.TicketSupportEmployeeAssignedAt),
            Assignments = assignments.Select(a =>
            {
                var emp = a.EmployeeId.HasValue ? employees.GetValueOrDefault(a.EmployeeId.Value) : null;
                var assigner = a.TicketSupportEmployeeAssignedByEmployeeId.HasValue
                    ? employees.GetValueOrDefault(a.TicketSupportEmployeeAssignedByEmployeeId.Value) : null;
                return new TicketEmployeeAssignmentDto
                {
                    TicketSupportEmployeeId = a.TicketSupportEmployeeId,
                    TicketSupportId = a.TicketSupportId ?? e.TicketSupportId,
                    EmployeeId = a.EmployeeId.HasValue ? (int)a.EmployeeId.Value : 0,
                    EmployeeName = emp?.EmployeeDisplayName ?? emp?.EmployeeUsername ?? $"NV #{a.EmployeeId}",
                    EmployeeCode = emp?.EmployeeCode,
                    EmployeeEmail = emp?.EmployeeEmail,
                    AssignmentRole = a.TicketSupportEmployeeAssignmentRole ?? string.Empty,
                    AssignedAt = Utc(a.TicketSupportEmployeeAssignedAt),
                    UnassignedAt = Utc(a.TicketSupportEmployeeUnassignedAt),
                    AssignedByEmployeeId = (int?)a.TicketSupportEmployeeAssignedByEmployeeId,
                    AssignedByName = assigner?.EmployeeDisplayName ?? assigner?.EmployeeUsername
                };
            }).ToList(),
            Messages = messages.OrderBy(m => m.CreatedAt).Select(m =>
            {
                var msgAtts = attachmentDict.GetValueOrDefault(m.TicketMessageId);
                var firstAtt = msgAtts?.FirstOrDefault();
                var senderCust = m.TicketMessageSenderCustomerId.HasValue && customers != null && customers.TryGetValue(m.TicketMessageSenderCustomerId.Value, out var sc) ? sc : cust;
                return new SupportTicketMessageDto
                {
                    TicketMessageId = (int)m.TicketMessageId,
                    TicketSupportId = (int)(m.TicketSupportId ?? e.TicketSupportId),
                    SenderCustomerId = (int?)m.TicketMessageSenderCustomerId,
                    SenderEmployeeId = (int?)m.TicketMessageSenderEmployeeId,
                    SenderName = m.TicketMessageSenderCustomerId.HasValue
                        ? (senderCust?.CustomerDisplayName ?? "Khách hàng")
                        : (m.TicketMessageSenderEmployeeId.HasValue && employees.TryGetValue(m.TicketMessageSenderEmployeeId.Value, out var se)
                            ? (se.EmployeeDisplayName ?? se.EmployeeUsername ?? "Nhân viên hỗ trợ")
                            : "Hệ thống hỗ trợ"),
                    IsFromEmployee = m.TicketMessageSenderEmployeeId.HasValue,
                    TicketMessageContent = m.TicketMessageContent ?? string.Empty,
                    TicketMessageType = m.TicketMessageType ?? "TEXT",
                    TicketMessageAttachmentUrl = firstAtt?.FileName1,
                    TicketMessageAttachmentName = firstAtt?.FileName2,
                    CreatedAt = Utc(m.CreatedAt) ?? DateTime.UtcNow
                };
            }).ToList()
        };
    }

    private static List<SupportTicketDto> MergeTickets(List<SupportTicketDto> fromDb, List<SupportTicketDto> fromState)
    {
        var dict = new Dictionary<string, SupportTicketDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in fromState)
        {
            if (!string.IsNullOrWhiteSpace(t.TicketCode)) dict[t.TicketCode] = t;
        }
        foreach (var t in fromDb)
        {
            if (!string.IsNullOrWhiteSpace(t.TicketCode))
            {
                if (dict.TryGetValue(t.TicketCode, out var existing))
                {
                    // Giữ lại thông tin tên khách hàng / tenant / hình ảnh đính kèm từ state nếu DB không lưu trực tiếp
                    if (string.IsNullOrWhiteSpace(t.TenantName) && !string.IsNullOrWhiteSpace(existing.TenantName))
                        t.TenantName = existing.TenantName;
                    if (string.IsNullOrWhiteSpace(t.TenantCode) && !string.IsNullOrWhiteSpace(existing.TenantCode))
                        t.TenantCode = existing.TenantCode;
                    if (string.IsNullOrWhiteSpace(t.CreatedByName) && !string.IsNullOrWhiteSpace(existing.CreatedByName))
                        t.CreatedByName = existing.CreatedByName;
                    if (!t.CreatedByEmployeeId.HasValue && existing.CreatedByEmployeeId.HasValue)
                        t.CreatedByEmployeeId = existing.CreatedByEmployeeId;
                    if (!t.ServiceId.HasValue && existing.ServiceId.HasValue)
                        t.ServiceId = existing.ServiceId;
                    if (string.IsNullOrWhiteSpace(t.ServiceName) && !string.IsNullOrWhiteSpace(existing.ServiceName))
                        t.ServiceName = existing.ServiceName;
                    if ((string.IsNullOrWhiteSpace(t.Module) || t.Module == "Dịch vụ chung") && !string.IsNullOrWhiteSpace(existing.Module))
                        t.Module = existing.Module;
                    if (t.AttachmentUrls.Count == 0 && existing.AttachmentUrls.Count > 0)
                        t.AttachmentUrls = [.. existing.AttachmentUrls];
                    if (t.AttachmentNames.Count == 0 && existing.AttachmentNames.Count > 0)
                        t.AttachmentNames = [.. existing.AttachmentNames];
                    if (t.AssignedEmployeeIds.Count == 0 && existing.AssignedEmployeeIds.Count > 0)
                        t.AssignedEmployeeIds = [.. existing.AssignedEmployeeIds];
                    if (existing.Assignments.Count > t.Assignments.Count)
                        t.Assignments = [.. existing.Assignments];

                    // Đồng bộ hình ảnh đính kèm (Data URL) trong Messages từ state sang DB messages
                    if (existing.Messages.Count > 0)
                    {
                        for (int i = 0; i < t.Messages.Count && i < existing.Messages.Count; i++)
                        {
                            var dbMsg = t.Messages[i];
                            var stMsg = existing.Messages[i];
                            if ((string.IsNullOrWhiteSpace(dbMsg.TicketMessageAttachmentUrl) || !dbMsg.TicketMessageAttachmentUrl.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
                                && !string.IsNullOrWhiteSpace(stMsg.TicketMessageAttachmentUrl))
                            {
                                dbMsg.TicketMessageAttachmentUrl = stMsg.TicketMessageAttachmentUrl;
                            }
                            if (string.IsNullOrWhiteSpace(dbMsg.TicketMessageAttachmentName) && !string.IsNullOrWhiteSpace(stMsg.TicketMessageAttachmentName))
                            {
                                dbMsg.TicketMessageAttachmentName = stMsg.TicketMessageAttachmentName;
                            }
                            if (dbMsg.AttachmentUrls.Count == 0 && stMsg.AttachmentUrls.Count > 0)
                            {
                                dbMsg.AttachmentUrls = [.. stMsg.AttachmentUrls];
                            }
                            if (dbMsg.AttachmentNames.Count == 0 && stMsg.AttachmentNames.Count > 0)
                            {
                                dbMsg.AttachmentNames = [.. stMsg.AttachmentNames];
                            }
                        }

                        // Nếu state có nhiều tin nhắn hơn DB (tin nhắn vừa gửi kèm ảnh), bổ sung các tin nhắn còn thiếu
                        if (existing.Messages.Count > t.Messages.Count)
                        {
                            for (int i = t.Messages.Count; i < existing.Messages.Count; i++)
                            {
                                t.Messages.Add(existing.Messages[i]);
                            }
                        }
                    }
                }
                dict[t.TicketCode] = t;
            }
        }
        return dict.Values.ToList();
    }

    private static IEnumerable<SupportTicketDto> ApplyFilters(
        IEnumerable<SupportTicketDto> query,
        string? status,
        string? priority,
        string? department,
        string? keyword)
    {
        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, "All", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedStatus = NormalizeStatus(status);
            query = query.Where(t => string.Equals(NormalizeStatus(t.TicketStatus), normalizedStatus, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(priority) && !string.Equals(priority, "All", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(t => string.Equals(t.TicketPriority, priority.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(department) && !string.Equals(department, "All", StringComparison.OrdinalIgnoreCase))
        {
            var targetDeptId = ResolveDepartmentIdFromInput(null, department);
            query = query.Where(t => (t.DepartmentId ?? ResolveDepartmentIdFromInput(null, t.Department)) == targetDeptId);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            query = query.Where(t =>
                t.TicketCode.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || t.TicketSubject.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || t.TicketDescription.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || t.TenantName.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || t.TenantCode.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || (t.CreatedByName != null && t.CreatedByName.Contains(kw, StringComparison.OrdinalIgnoreCase))
                || (t.ServiceName != null && t.ServiceName.Contains(kw, StringComparison.OrdinalIgnoreCase))
                || (t.Module != null && t.Module.Contains(kw, StringComparison.OrdinalIgnoreCase))
                || t.Department.Contains(kw, StringComparison.OrdinalIgnoreCase));
        }

        return query;
    }

    private static string NormalizeStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return "Open";
        return status.Trim().ToLowerInvariant() switch
        {
            "in_progress" or "inprogress" or "pending_customer" or "inprocessing" => "In_Progress",
            "pendingheadapproval" or "pending_head_approval" => "PendingHeadApproval",
            "resolved" or "closed" or "completed" => "Resolved",
            _ => "Open"
        };
    }

    private static string NormalizePriority(string? priority)
    {
        if (string.IsNullOrWhiteSpace(priority)) return "Medium";
        return priority.Trim().ToLowerInvariant() switch
        {
            "low" => "Low",
            "high" => "High",
            "urgent" => "Urgent",
            _ => "Medium"
        };
    }

    private async Task<SupportTicketStoreState> EnsureStateLoadedAsync(CancellationToken cancellationToken)
    {
        if (_cachedState is not null) return _cachedState;

        if (File.Exists(_storeFilePath))
        {
            try
            {
                var json = await File.ReadAllTextAsync(_storeFilePath, cancellationToken);
                var loaded = JsonSerializer.Deserialize<SupportTicketStoreState>(json, JsonOptions);
                if (loaded is not null)
                {
                    SanitizeStoreState(loaded);
                    _cachedState = loaded;
                    return _cachedState;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể đọc file JSON lưu trữ, khởi tạo lại.");
            }
        }

        _cachedState = new SupportTicketStoreState();
        return _cachedState;
    }

    private static void SanitizeStoreState(SupportTicketStoreState state)
    {
        foreach (var t in state.Tickets)
        {
            t.DepartmentHeadName = CleanMojibake(t.DepartmentHeadName);
            t.AssignedEmployeeName = CleanMojibake(t.AssignedEmployeeName);
            t.Department = CleanMojibake(t.Department) ?? t.Department;
            t.TicketSubject = CleanMojibake(t.TicketSubject) ?? t.TicketSubject;
            t.TicketDescription = CleanMojibake(t.TicketDescription) ?? t.TicketDescription;
            t.CreatedByName = CleanMojibake(t.CreatedByName);
            t.TenantName = CleanMojibake(t.TenantName) ?? t.TenantName;
            foreach (var a in t.Assignments)
            {
                a.EmployeeName = CleanMojibake(a.EmployeeName) ?? a.EmployeeName;
                a.AssignedByName = CleanMojibake(a.AssignedByName);
            }
            foreach (var m in t.Messages)
            {
                m.SenderName = CleanMojibake(m.SenderName) ?? m.SenderName;
                m.TicketMessageContent = CleanMojibake(m.TicketMessageContent) ?? m.TicketMessageContent;
            }
        }
        foreach (var n in state.AdminNotifications)
        {
            n.Title = CleanMojibake(n.Title) ?? string.Empty;
            n.Body = CleanMojibake(n.Body) ?? string.Empty;
            n.Department = CleanMojibake(n.Department) ?? n.Department;
        }
    }

    private async Task SaveStateAsync(SupportTicketStoreState state, CancellationToken cancellationToken)
    {
        try
        {
            var json = JsonSerializer.Serialize(state, JsonOptions);
            await File.WriteAllTextAsync(_storeFilePath, json, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể ghi file lưu trữ SupportTicket.");
        }
    }

    private static SupportTicketDto CloneTicketWithViewer(
        SupportTicketDto src,
        string viewerRole,
        int? viewerEmployeeId,
        int? viewerDepartmentId)
    {
        var copy = CloneTicket(src);
        copy.ViewerRole = viewerRole;
        copy.ViewerEmployeeId = viewerEmployeeId;
        copy.ViewerDepartmentId = viewerDepartmentId;

        if (string.Equals(viewerRole, "STAFF", StringComparison.OrdinalIgnoreCase))
        {
            // Nhân viên được phân công không có phần nhắn tin với khách hàng: chỉ thấy INITIAL, ASSIGNMENT, STAFF_COMPLETION, STAFF_REPORT, RESOLUTION
            copy.Messages = copy.Messages
                .Where(m => !string.Equals(m.TicketMessageType, "CUSTOMER_REPLY", StringComparison.OrdinalIgnoreCase)
                         && !string.Equals(m.TicketMessageType, "STAFF_REPLY", StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        else if (string.Equals(viewerRole, "CUSTOMER", StringComparison.OrdinalIgnoreCase))
        {
            // Khách hàng chỉ thấy tin nhắn trao đổi trực tiếp với Trưởng phòng & kết quả cuối cùng, không thấy trao đổi nội bộ
            copy.Messages = copy.Messages
                .Where(m => !string.Equals(m.TicketMessageType, "ASSIGNMENT", StringComparison.OrdinalIgnoreCase)
                         && !string.Equals(m.TicketMessageType, "STAFF_COMPLETION", StringComparison.OrdinalIgnoreCase)
                         && !string.Equals(m.TicketMessageType, "STAFF_REPORT", StringComparison.OrdinalIgnoreCase)
                         && !string.Equals(m.TicketMessageType, "INTERNAL_NOTE", StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return copy;
    }

    private static string? CleanMojibake(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        return text
            .Replace("HoÃ ng TrÆ°á»Ÿng PhÃ²ng Kinh Doanh", "Hoàng Trưởng Phòng Kinh Doanh")
            .Replace("HoÃ ng TrÆ°á»Ÿng PhÃ²ng Kinh Doanh", "Hoàng Trưởng Phòng Kinh Doanh")
            .Replace("Nháº­t bá»‘ cá»§a cÃ¡c loáº¡i bá»‘", "Nhật Bố")
            .Replace("Nh\u00E1\u00BA\u00ADt b\u00E1\u00BB\u2018 c\u00C3\u00A1c lo\u00E1\u00BA\u00A1i b\u00E1\u00BB\u2018", "Nhật Bố")
            .Replace("Nhật bố của các loại bố", "Nhật Bố")
            .Replace("VÅ© TrÆ°á»Ÿng PhÃ²ng HÃ nh ChÃ­nh - PhÃ¡p Cháº¿", "Vũ Trưởng Phòng Hành Chính - Pháp Chế")
            .Replace("BÃ¹i ChuyÃªn ViÃªn PhÃ¡p Cháº¿", "Bùi Chuyên Viên Pháp Chế");
    }

    private static SupportTicketDto CloneTicket(SupportTicketDto src) => new()
    {
        TicketSupportId = src.TicketSupportId,
        CustomerId = src.CustomerId,
        TenantId = src.TenantId,
        TenantName = CleanMojibake(src.TenantName) ?? string.Empty,
        TenantCode = src.TenantCode,
        CreatedByEmployeeId = src.CreatedByEmployeeId,
        CreatedByName = CleanMojibake(src.CreatedByName),
        TicketCode = src.TicketCode,
        TicketSubject = CleanMojibake(src.TicketSubject) ?? string.Empty,
        TicketDescription = CleanMojibake(src.TicketDescription) ?? string.Empty,
        TicketPriority = src.TicketPriority,
        TicketStatus = src.TicketStatus,
        DepartmentId = src.DepartmentId,
        Department = CleanMojibake(src.Department) ?? string.Empty,
        ServiceId = src.ServiceId,
        ServiceName = CleanMojibake(src.ServiceName),
        Module = CleanMojibake(src.Module),
        TicketResolution = CleanMojibake(src.TicketResolution),
        TicketResolvedAt = src.TicketResolvedAt,
        TicketClosedAt = src.TicketClosedAt,
        CreatedAt = src.CreatedAt,
        UpdatedAt = src.UpdatedAt,
        DepartmentHeadEmployeeId = src.DepartmentHeadEmployeeId,
        DepartmentHeadName = CleanMojibake(src.DepartmentHeadName),
        AssignedEmployeeId = src.AssignedEmployeeId,
        AssignedEmployeeIds = [.. src.AssignedEmployeeIds],
        AssignedEmployeeName = CleanMojibake(src.AssignedEmployeeName),
        AssignedAt = src.AssignedAt,
        ViewerRole = src.ViewerRole,
        ViewerEmployeeId = src.ViewerEmployeeId,
        ViewerDepartmentId = src.ViewerDepartmentId,
        AttachmentUrls = [.. src.AttachmentUrls],
        AttachmentNames = [.. src.AttachmentNames],
        Assignments = src.Assignments.Select(a => new TicketEmployeeAssignmentDto
        {
            TicketSupportEmployeeId = a.TicketSupportEmployeeId,
            TicketSupportId = a.TicketSupportId,
            EmployeeId = a.EmployeeId,
            EmployeeName = CleanMojibake(a.EmployeeName) ?? string.Empty,
            EmployeeCode = a.EmployeeCode,
            EmployeeEmail = a.EmployeeEmail,
            AssignmentRole = a.AssignmentRole,
            AssignedAt = a.AssignedAt,
            UnassignedAt = a.UnassignedAt,
            AssignedByEmployeeId = a.AssignedByEmployeeId,
            AssignedByName = CleanMojibake(a.AssignedByName)
        }).ToList(),
        Messages = src.Messages.Select(m => new SupportTicketMessageDto
        {
            TicketMessageId = m.TicketMessageId,
            TicketSupportId = m.TicketSupportId,
            SenderCustomerId = m.SenderCustomerId,
            SenderEmployeeId = m.SenderEmployeeId,
            SenderName = CleanMojibake(m.SenderName) ?? string.Empty,
            IsFromEmployee = m.IsFromEmployee,
            TicketMessageContent = CleanMojibake(m.TicketMessageContent) ?? string.Empty,
            TicketMessageType = m.TicketMessageType,
            TicketMessageAttachmentUrl = m.TicketMessageAttachmentUrl,
            TicketMessageAttachmentName = CleanMojibake(m.TicketMessageAttachmentName),
            AttachmentUrls = [.. m.AttachmentUrls],
            AttachmentNames = [.. m.AttachmentNames],
            CreatedAt = m.CreatedAt
        }).ToList()
    };

    // ---------- Notifications & Email Dispatch (Strictly 3 Business Flows: Customer Create Ticket, Staff Assignment, Head Resolution) ----------

    private async Task SendNewTicketNotificationAsync(SupportTicketDto ticket, string senderName, Employee? head)
    {
        try
        {
            var headEmail = head?.EmployeeEmail;
            var fallbackEmail = _configuration["SupportTicket:HandlerEmail"];
            // Ưu tiên gửi tới email thực của Trưởng phòng; nếu là email mẫu @contrack.vn hoặc thiếu, fallback về HandlerEmail để luôn gửi mail thành công
            var recipient = (headEmail != null && SmtpEmailOptions.IsEmailAddress(headEmail) && !headEmail.EndsWith("@contrack.vn", StringComparison.OrdinalIgnoreCase))
                ? headEmail
                : (SmtpEmailOptions.IsEmailAddress(headEmail) ? headEmail : fallbackEmail);

            if (!SmtpEmailOptions.IsEmailAddress(recipient))
            {
                _logger.LogWarning("Bỏ qua gửi email ticket mới {Code}: Trưởng phòng (#{HeadId}) chưa có email hợp lệ.", ticket.TicketCode, head?.EmployeeId);
                return;
            }

            var attachmentSummary = ticket.AttachmentNames.Count > 0
                ? string.Join(", ", ticket.AttachmentNames)
                : "Không có tệp đính kèm";
            var systemAdminUrl = BuildSystemAdminTicketUrl(ticket.TicketSupportId);
            var emailMsg = SupportTicketEmailTemplate.BuildNewTicketEmail(
                recipient!,
                ticket,
                senderName,
                attachmentSummary,
                systemAdminUrl);

            await _emailTransport.SendAsync(emailMsg, CancellationToken.None);
            _logger.LogInformation("Đã gửi email thông báo ticket mới {Code} tới Trưởng phòng ({Recipient}).", ticket.TicketCode, recipient);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Lỗi khi gửi email thông báo ticket mới {Code} tới Trưởng phòng.", ticket.TicketCode);
        }
    }

    private async Task SendStaffAssignmentNotificationAsync(SupportTicketDto ticket, Employee staff, string headName, string? note)
    {
        try
        {
            var staffEmail = staff.EmployeeEmail;
            var fallbackEmail = _configuration["SupportTicket:HandlerEmail"];
            // Ưu tiên gửi tới email của nhân viên; nếu là email mẫu @contrack.vn hoặc chưa có, fallback về HandlerEmail
            var recipient = (staffEmail != null && SmtpEmailOptions.IsEmailAddress(staffEmail) && !staffEmail.EndsWith("@contrack.vn", StringComparison.OrdinalIgnoreCase))
                ? staffEmail
                : (SmtpEmailOptions.IsEmailAddress(staffEmail) ? staffEmail : fallbackEmail);

            if (!SmtpEmailOptions.IsEmailAddress(recipient))
            {
                _logger.LogWarning("Bỏ qua gửi email phân công ticket {Code}: Nhân viên #{EmpId} chưa có email hợp lệ.", ticket.TicketCode, staff.EmployeeId);
                return;
            }

            var systemAdminUrl = BuildSystemAdminTicketUrl(ticket.TicketSupportId);
            var emailMsg = SupportTicketEmailTemplate.BuildStaffAssignmentEmail(
                recipient!,
                ticket,
                staff.EmployeeDisplayName ?? staff.EmployeeUsername ?? "Nhân viên",
                headName,
                note,
                systemAdminUrl);

            await _emailTransport.SendAsync(emailMsg, CancellationToken.None);
            _logger.LogInformation("Đã gửi email phân công ticket {Code} tới nhân viên #{EmpId} ({Recipient}).", ticket.TicketCode, staff.EmployeeId, recipient);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể gửi email phân công ticket {Code} cho nhân viên {EmpId}.", ticket.TicketCode, staff.EmployeeId);
        }
    }

    private async Task SendTransferNoticeToHeadAsync(SupportTicketDto ticket, Employee head, string fromDepartment, string fromHeadName, string reason)
    {
        try
        {
            var recipient = SmtpEmailOptions.IsEmailAddress(head.EmployeeEmail) ? head.EmployeeEmail : _configuration["SupportTicket:HandlerEmail"];
            if (!SmtpEmailOptions.IsEmailAddress(recipient))
            {
                _logger.LogWarning("Bỏ qua email chuyển phòng ban ticket {Code}: Trưởng phòng #{HeadId} chưa có email hợp lệ.", ticket.TicketCode, head.EmployeeId);
                return;
            }

            await _emailTransport.SendAsync(SupportTicketEmailTemplate.BuildTransferToHeadEmail(
                recipient!, ticket, fromDepartment, fromHeadName, reason, BuildSystemAdminTicketUrl(ticket.TicketSupportId)), CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể gửi email chuyển phòng ban ticket {Code} tới Trưởng phòng mới.", ticket.TicketCode);
        }
    }

    private async Task SendTransferNoticeToCustomerAsync(SupportTicketDto ticket, string fromDepartment, string reason)
    {
        try
        {
            var recipient = await ResolveCustomerRecipientAsync(ticket);
            if (!SmtpEmailOptions.IsEmailAddress(recipient))
            {
                _logger.LogWarning("Bỏ qua email chuyển phòng ban ticket {Code} cho khách hàng: chưa có email hợp lệ.", ticket.TicketCode);
                return;
            }

            await _emailTransport.SendAsync(SupportTicketEmailTemplate.BuildTransferToCustomerEmail(
                recipient!, ticket, fromDepartment, reason, BuildCustomerPortalTicketUrl(ticket.TicketSupportId)), CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể gửi email chuyển phòng ban ticket {Code} cho khách hàng.", ticket.TicketCode);
        }
    }

    private async Task SendResolutionNoticeToCustomerAsync(SupportTicketDto ticket, string resolutionNotice, string senderName, bool isClosed)
    {
        var targetCustomerId = ticket.CustomerId ?? ticket.CreatedByEmployeeId;
        try
        {
            var recipient = await ResolveCustomerRecipientAsync(ticket);

            if (!SmtpEmailOptions.IsEmailAddress(recipient))
            {
                _logger.LogWarning("Bỏ qua gửi email kết quả ticket {Code} cho khách hàng #{CustomerId}: chưa có email hợp lệ.", ticket.TicketCode, targetCustomerId);
                return;
            }

            var portalUrl = BuildCustomerPortalTicketUrl(ticket.TicketSupportId);
            var emailMsg = SupportTicketEmailTemplate.BuildResolutionNoticeEmail(
                recipient!,
                ticket,
                resolutionNotice,
                senderName,
                portalUrl,
                isClosed);
            await _emailTransport.SendAsync(emailMsg, CancellationToken.None);
            _logger.LogInformation("Đã gửi email kết quả/phản hồi ticket {Code} tới khách hàng ({Recipient}).", ticket.TicketCode, recipient);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể gửi email thông báo kết quả ticket {Code} cho khách hàng.", ticket.TicketCode);
        }
    }

    /// <summary>The customer's own address; sample addresses and customers without one fall back to the configured mailbox.</summary>
    private async Task<string?> ResolveCustomerRecipientAsync(SupportTicketDto ticket)
    {
        string? customerEmail = null;
        var targetCustomerId = ticket.CustomerId ?? ticket.CreatedByEmployeeId;
        if (targetCustomerId is { } customerId && customerId > 0)
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<MasterDbContext>();
            if (db != null)
            {
                customerEmail = await db.Customers.AsNoTracking()
                    .Where(c => c.CustomerId == customerId)
                    .Select(c => c.CustomerEmail)
                    .FirstOrDefaultAsync();
            }
        }

        var fallbackEmail = _configuration["SupportTicket:CustomerNotificationEmail"]
            ?? _configuration["SupportTicket:HandlerEmail"];

        var recipient = customerEmail;
        if (string.IsNullOrWhiteSpace(recipient)
            || !SmtpEmailOptions.IsEmailAddress(recipient)
            || recipient.EndsWith("@abc-corp.vn", StringComparison.OrdinalIgnoreCase)
            || recipient.EndsWith("@minhphat-group.vn", StringComparison.OrdinalIgnoreCase)
            || recipient.EndsWith("@vietstar.vn", StringComparison.OrdinalIgnoreCase)
            || recipient.EndsWith("@contrack.vn", StringComparison.OrdinalIgnoreCase))
        {
            recipient = fallbackEmail ?? recipient;
        }
        return recipient;
    }

    private string BuildSystemAdminTicketUrl(int ticketSupportId)
    {
        var baseUrl = _configuration["SupportTicket:SystemAdminBaseUrl"]
            ?? _configuration["AccountRecovery:SystemAdminFrontendBaseUrl"]
            ?? "http://localhost:3001";

        // 3001 now serves tickets inside the internal workspace; the old /support-tickets page used the legacy API.
        return $"{baseUrl.TrimEnd('/')}/workspace/support-tickets/{ticketSupportId}";
    }

    private string BuildCustomerPortalTicketUrl(int ticketSupportId)
    {
        var baseUrl = _configuration["SupportTicket:CustomerPortalBaseUrl"]
            ?? _configuration["AccountRecovery:TenantFrontendBaseUrl"]
            ?? "http://localhost:3000";

        return $"{baseUrl.TrimEnd('/')}/portal/support/{ticketSupportId}";
    }
}
