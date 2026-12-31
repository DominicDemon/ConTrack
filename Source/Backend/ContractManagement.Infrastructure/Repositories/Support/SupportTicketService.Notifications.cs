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

/// <summary>The bells of employees and customers.</summary>
public sealed partial class SupportTicketService
{
    public async Task<(IReadOnlyList<AdminNotificationDto> Items, int UnreadCount)> GetAdminNotificationsAsync(
        int currentEmployeeId,
        string? status,
        int limit,
        CancellationToken cancellationToken = default
    )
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
            var scopedList = FilterNotificationsForEmployee(
                    state.AdminNotifications,
                    state.Tickets,
                    currentEmployeeId,
                    roleInfo.Role,
                    roleInfo.DepartmentId
                )
                .ToList();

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

    public async Task<bool> MarkAdminNotificationReadAsync(
        int currentEmployeeId,
        int notificationId,
        CancellationToken cancellationToken = default
    )
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);
            if (roleInfo.Role == "SYSADMIN")
                return false;

            var state = await EnsureStateLoadedAsync(cancellationToken);
            var scopedList = FilterNotificationsForEmployee(
                state.AdminNotifications,
                state.Tickets,
                currentEmployeeId,
                roleInfo.Role,
                roleInfo.DepartmentId
            );
            var notif = scopedList.FirstOrDefault(n => n.NotificationId == notificationId);
            if (notif is null)
                return false;

            notif.ReadAtUtc = DateTime.UtcNow;
            await SaveStateAsync(state, CancellationToken.None);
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
            if (roleInfo.Role == "SYSADMIN")
                return 0;

            var state = await EnsureStateLoadedAsync(cancellationToken);
            var scopedList = FilterNotificationsForEmployee(
                state.AdminNotifications,
                state.Tickets,
                currentEmployeeId,
                roleInfo.Role,
                roleInfo.DepartmentId
            );
            var count = 0;
            foreach (var n in scopedList.Where(n => n.ReadAtUtc == null))
            {
                n.ReadAtUtc = DateTime.UtcNow;
                count++;
            }
            if (count > 0)
            {
                await SaveStateAsync(state, CancellationToken.None);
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
        CancellationToken cancellationToken = default
    )
    {
        if (customerId <= 0)
            return ([], 0);
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var state = await EnsureStateLoadedAsync(cancellationToken);
            var scopedList = state
                .CustomerNotifications.Where(n => n.CustomerId == customerId)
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
        if (customerId <= 0)
            return 0;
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

    public async Task<bool> MarkCustomerNotificationReadAsync(
        int customerId,
        int notificationId,
        CancellationToken cancellationToken = default
    )
    {
        if (customerId <= 0)
            return false;
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var state = await EnsureStateLoadedAsync(cancellationToken);
            var notif = state.CustomerNotifications.FirstOrDefault(n => n.CustomerId == customerId && n.NotificationId == notificationId);
            if (notif is null)
                return false;

            if (notif.ReadAtUtc is null)
            {
                notif.ReadAtUtc = DateTime.UtcNow;
                await SaveStateAsync(state, CancellationToken.None);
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
        if (customerId <= 0)
            return 0;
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
                await SaveStateAsync(state, CancellationToken.None);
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
        string actionKey
    )
    {
        var customerId = ticket.CustomerId ?? ticket.CreatedByEmployeeId ?? 0;
        if (customerId <= 0)
            return;

        state.CustomerNotifications.Insert(
            0,
            new CustomerNotificationDto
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
                CreatedAtUtc = DateTime.UtcNow,
            }
        );
    }

    private static string TruncatePreview(string text, int maxLength)
    {
        var trimmed = (text ?? string.Empty).Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength] + "…";
    }

    /// <summary>The director acted on a department's ticket: its head must know, unless they are already told as one of the assignees.</summary>
    private static void TellHeadAboutDirector(
        SupportTicketStoreState state,
        SupportTicketDto ticket,
        string actorRole,
        IReadOnlyCollection<int> alreadyTold,
        string title,
        string body,
        string actionKey
    )
    {
        if (actorRole != DirectorRole || ticket.DepartmentHeadEmployeeId is not { } head || alreadyTold.Contains(head))
            return;
        state.AdminNotifications.Insert(
            0,
            new AdminNotificationDto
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
                CreatedAtUtc = DateTime.UtcNow,
            }
        );
    }

    private static IEnumerable<AdminNotificationDto> FilterNotificationsForEmployee(
        IEnumerable<AdminNotificationDto> notifications,
        IReadOnlyList<SupportTicketDto> tickets,
        int employeeId,
        string role,
        int? departmentId
    )
    {
        // The director handles any ticket but is only told about their own ones; new tickets go to the department heads.
        if (role == DirectorRole)
            return notifications.Where(n => n.TargetEmployeeId == employeeId);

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
                if (
                    n.TargetEmployeeId.HasValue
                    && n.TargetEmployeeId.Value != employeeId
                    && n.ActionKey is "assigned-ticket" or MovedAwayActionKey
                )
                {
                    return false;
                }

                if (n.TargetEmployeeId == employeeId)
                    return true;
                if (departmentId.HasValue && n.DepartmentId == departmentId.Value)
                    return true;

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
                if (n.TargetEmployeeId == employeeId)
                    return true;
                if (!n.TargetEmployeeId.HasValue && ticketDict.TryGetValue(n.SubjectId, out var ticket))
                {
                    return ticket.AssignedEmployeeId == employeeId
                        || ticket.Assignments.Any(a =>
                            a.EmployeeId == employeeId && a.AssignmentRole == "ASSIGNEE" && a.UnassignedAt == null
                        );
                }
                return false;
            });
        }

        return [];
    }
}
