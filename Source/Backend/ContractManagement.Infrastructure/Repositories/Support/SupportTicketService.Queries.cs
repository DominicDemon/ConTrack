using System.Text.Json;
using ContractManagement.API.Domains.Email;
using ContractManagement.Application.Common.Files;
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
    public async Task<IReadOnlyList<SupportTicketDto>> GetAllForAdminAsync(
        int currentEmployeeId,
        string? status,
        string? priority,
        string? department,
        string? keyword,
        CancellationToken cancellationToken = default
    )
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
        CancellationToken cancellationToken = default
    )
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
            return ticket is null ? null : CloneTicketWithViewer(ticket, DirectorRole, directorId, null);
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
