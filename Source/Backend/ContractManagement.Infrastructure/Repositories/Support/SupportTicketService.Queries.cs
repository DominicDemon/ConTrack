using System.Text.Json;
using ContractManagement.API.Domains.Email;
using ContractManagement.Application.Common.Files;
using ContractManagement.Application.Common.Paging;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domains.Services.File;
using ContractManagement.Infrastructure.Persistence.Master;
using ContractManagement.Infrastructure.Persistence.Master.Scans;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ContractManagement.API.Domains.Support;

/// <summary>The ticket lists and one ticket, as an employee, Ban Giám Đốc or the customer sees them.</summary>
public sealed partial class SupportTicketService
{
    /// <summary>The app reads the whole list; past this many it gets the newest. The web asks for pages instead.</summary>
    private const int UnpagedStaffTickets = 300;

    public async Task<IReadOnlyList<SupportTicketDto>> GetAllForAdminAsync(
        int currentEmployeeId,
        string? status,
        string? priority,
        string? department,
        string? keyword,
        CancellationToken cancellationToken = default
    )
    {
        var (visible, role) = await TicketsOfEmployeeAsync(currentEmployeeId, cancellationToken);
        return ApplyFilters(visible, status, priority, department, keyword)
            .Take(UnpagedStaffTickets)
            .Select(t => ListRow(t, role.Role, currentEmployeeId, role.DepartmentId))
            .ToList();
    }

    public async Task<SupportTicketPage> GetPageForAdminAsync(
        int currentEmployeeId,
        SupportTicketListQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var (visible, role) = await TicketsOfEmployeeAsync(currentEmployeeId, cancellationToken);
        return Page(visible, query, t => ServiceOf(t), t => ListRow(t, role.Role, currentEmployeeId, role.DepartmentId));
    }

    public async Task<SupportTicketPage> GetPageForDirectorAsync(
        SupportTicketListQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var every = await TicketRowsAsync(null, cancellationToken);
        return Page(every, query, t => t.Department, t => ListRow(t, DirectorRole, null, null));
    }

    public async Task<IReadOnlyList<SupportTicketDto>> GetAllForTenantAsync(
        int tenantId,
        string tenantCode,
        int employeeId,
        string? status,
        string? priority,
        string? keyword,
        CancellationToken cancellationToken = default
    )
    {
        var own = (await TicketRowsAsync(employeeId > 0 ? employeeId : null, cancellationToken)).Where(t =>
            BelongsToCustomerTenant(t, tenantId, tenantCode, employeeId)
        );
        return ApplyFilters(own, status, priority, null, keyword).Select(t => ListRow(t, "CUSTOMER", employeeId, null)).ToList();
    }

    private async Task<(
        List<SupportTicketDto> Tickets,
        (string Role, int? DepartmentId, string? DepartmentName) Role
    )> TicketsOfEmployeeAsync(int employeeId, CancellationToken cancellationToken)
    {
        var role = await ResolveEmployeeRoleInfoAsync(employeeId, cancellationToken);
        var visible = (await TicketRowsAsync(null, cancellationToken))
            .Where(t => CanEmployeeViewTicket(t, employeeId, role.Role, role.DepartmentId))
            .ToList();
        return (visible, role);
    }

    /// <summary>The rows of a ticket list, newest first, without messages and pictures.</summary>
    private async Task<List<SupportTicketDto>> TicketRowsAsync(int? customerId, CancellationToken cancellationToken)
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var rows = await LoadTicketRowsAsync(customerId, cancellationToken);
            var state = await EnsureStateLoadedAsync(cancellationToken);
            return MergeTickets(rows, state.Tickets).OrderByDescending(t => t.CreatedAt).ToList();
        }
        finally
        {
            StoreLock.Release();
        }
    }

    /// <summary>One row as its reader gets it. The detail has the messages and pictures.</summary>
    private static SupportTicketDto ListRow(SupportTicketDto ticket, string role, int? employeeId, int? departmentId)
    {
        var copy = CloneTicketWithViewer(ticket, role, employeeId, departmentId);
        copy.Messages = [];
        copy.AttachmentUrls = [];
        return copy;
    }

    private static string ServiceOf(SupportTicketDto t) =>
        !string.IsNullOrEmpty(t.ServiceName) ? t.ServiceName
        : !string.IsNullOrEmpty(t.Module) ? t.Module
        : "Dịch vụ chung";

    private static string CustomerOf(SupportTicketDto t) =>
        !string.IsNullOrEmpty(t.CreatedByName) ? t.CreatedByName
        : !string.IsNullOrEmpty(t.TenantName) ? t.TenantName
        : "Khách hàng";

    private static readonly List<string> StatusOrder = ["Open", "In_Progress", "PendingHeadApproval", "Resolved"];
    private static readonly List<string> PriorityOrder = ["Low", "Medium", "High", "Urgent"];

    /// <param name="place">The third column: the department for Ban Giám Đốc, the service for a department.</param>
    private static SupportTicketPage Page(
        List<SupportTicketDto> visible,
        SupportTicketListQuery query,
        Func<SupportTicketDto, string> place,
        Func<SupportTicketDto, SupportTicketDto> toRow
    )
    {
        var found = ListPaging.Search<SupportTicketDto>(query.Search, t =>
            [
                t.TicketCode,
                t.TicketSubject,
                t.TicketDescription,
                CustomerOf(t),
                t.TenantCode,
                t.Department,
                ServiceOf(t),
                t.AssignedEmployeeName,
            ]
        );
        var rows = visible.Where(t =>
            (string.IsNullOrEmpty(query.Status) || t.TicketStatus == query.Status)
            && (string.IsNullOrEmpty(query.Priority) || t.TicketPriority == query.Priority)
            && (string.IsNullOrEmpty(query.Department) || t.Department == query.Department)
            && found(t)
        );
        var (items, total, page) = ListPaging.Cut(
            rows,
            query,
            query.Sort switch
            {
                "subject" => t => t.TicketSubject,
                "customer" => CustomerOf,
                "place" => place,
                "priority" => t => PriorityOrder.IndexOf(t.TicketPriority),
                "status" => t => StatusOrder.IndexOf(t.TicketStatus),
                "created" => t => t.CreatedAt,
                _ => null,
            }
        );
        return new SupportTicketPage(
            items.ConvertAll(t => toRow(t)),
            total,
            page,
            ListPaging.PageSize,
            visible.GroupBy(t => t.TicketStatus).ToDictionary(g => g.Key, g => g.Count()),
            visible.Select(t => t.Department).Where(d => !string.IsNullOrEmpty(d)).Distinct().ToList()
        );
    }

    public async Task<SupportTicketDto?> GetByIdAsync(
        int ticketId,
        int currentEmployeeId = 0,
        CancellationToken cancellationToken = default
    )
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);

            var ticket = await FindTicketAsync(ticketId, cancellationToken);
            if (ticket is null)
                return null;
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

    public async Task<SupportTicketDto?> GetByIdForDirectorAsync(
        int ticketId,
        int directorId,
        CancellationToken cancellationToken = default
    )
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var ticket = await FindTicketAsync(ticketId, cancellationToken);
            return ticket is null ? null : CloneTicketWithViewer(ticket, DirectorRole, directorId, null, "/api/internal/director/tickets");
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
        return dbTicket != null && stateTicket != null ? MergeTickets([dbTicket], [stateTicket]).FirstOrDefault() : stateTicket ?? dbTicket;
    }

    public async Task<SupportTicketDto?> GetByIdForCustomerAsync(
        int ticketId,
        int tenantId,
        string tenantCode,
        int employeeId,
        CancellationToken cancellationToken = default
    )
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var ticket = await FindTicketAsync(ticketId, cancellationToken);
            if (ticket is null)
                return null;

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

    public async Task<IReadOnlyList<SupportServiceItemDto>> GetAvailableServicesAsync(CancellationToken cancellationToken = default)
    {
        var defaultServices = new List<SupportServiceItemDto>
        {
            new()
            {
                ServiceId = 1,
                ServiceName = "Phần mềm quản lý hợp đồng",
                Description = "Phần mềm quản lý hợp đồng toàn diện",
            },
        };

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<MasterDbContext>();
            if (db == null)
                return defaultServices;

            var dbServices = await db
                .Services.AsNoTracking()
                .Where(s => s.ServiceStatus == 1)
                .OrderBy(s => s.ServiceId)
                .Select(s => new SupportServiceItemDto
                {
                    ServiceId = s.ServiceId,
                    ServiceName = s.ServiceName ?? $"Dịch vụ #{s.ServiceId}",
                    Description = s.ServiceMetadescription ?? s.ServiceUnitname,
                })
                .ToListAsync(cancellationToken);

            foreach (var def in defaultServices)
            {
                if (
                    !dbServices.Any(x =>
                        x.ServiceId == def.ServiceId || string.Equals(x.ServiceName, def.ServiceName, StringComparison.OrdinalIgnoreCase)
                    )
                )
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

    private static IEnumerable<SupportTicketDto> ApplyFilters(
        IEnumerable<SupportTicketDto> query,
        string? status,
        string? priority,
        string? department,
        string? keyword
    )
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
                || t.Department.Contains(kw, StringComparison.OrdinalIgnoreCase)
            );
        }

        return query;
    }
}
