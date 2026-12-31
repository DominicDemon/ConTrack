using ContractManagement.Application.Features.Internal;

namespace ContractManagement.API.Domains.Support;

public interface ISupportTicketService
{
    Task<IReadOnlyList<SupportTicketDto>> GetAllForAdminAsync(
        int currentEmployeeId,
        string? status,
        string? priority,
        string? department,
        string? keyword,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<SupportTicketDto>> GetAllForTenantAsync(
        int tenantId,
        string tenantCode,
        int employeeId,
        string? status,
        string? priority,
        string? keyword,
        CancellationToken cancellationToken = default
    );

    Task<SupportTicketDto?> GetByIdAsync(int ticketId, int currentEmployeeId = 0, CancellationToken cancellationToken = default);

    /// <summary>One page of the tickets an employee may see, with how many there are of each status. Messages and images are left out; the detail has them.</summary>
    Task<SupportTicketPage> GetPageForAdminAsync(
        int currentEmployeeId,
        SupportTicketListQuery query,
        CancellationToken cancellationToken = default
    );

    /// <summary>Ban Giám Đốc: one page of every ticket customers sent, whatever the department and age.</summary>
    Task<SupportTicketPage> GetPageForDirectorAsync(SupportTicketListQuery query, CancellationToken cancellationToken = default);

    /// <summary>A picture of a ticket. <paramref name="ticket"/> is the ticket as read by the same person, which is what allows them to open it.</summary>
    Task<(byte[] Bytes, string ContentType)?> GetImageAsync(
        SupportTicketDto ticket,
        long imageId,
        CancellationToken cancellationToken = default
    );

    /// <summary>Ban Giám Đốc: one ticket with all its messages, internal ones included.</summary>
    Task<SupportTicketDto?> GetByIdForDirectorAsync(int ticketId, int directorId, CancellationToken cancellationToken = default);

    /// <summary>Ban Giám Đốc deletes a ticket: nobody sees it any more, but its rows stay in the database with who deleted it and when.</summary>
    Task<bool> DeleteByDirectorAsync(int ticketId, int directorId, string directorName, CancellationToken cancellationToken = default);

    Task<SupportTicketDto?> GetByIdForCustomerAsync(
        int ticketId,
        int tenantId,
        string tenantCode,
        int employeeId,
        CancellationToken cancellationToken = default
    );

    Task<SupportTicketDto> CreateCustomerTicketAsync(
        int tenantId,
        string tenantCode,
        string tenantName,
        int employeeId,
        string senderName,
        CreateSupportTicketRequestDto request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<DepartmentEmployeeDto>> GetDepartmentStaffAsync(
        int ticketId,
        int currentEmployeeId,
        CancellationToken cancellationToken = default
    );

    Task<SupportTicketDto?> AssignToStaffAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        AssignTicketToStaffRequestDto request,
        CancellationToken cancellationToken = default
    );

    /// <summary>The other departments a ticket sent to the wrong one can go to, with the head who would receive it.</summary>
    Task<IReadOnlyList<TicketTransferTargetDto>?> GetTransferTargetsAsync(
        int ticketId,
        int currentEmployeeId,
        CancellationToken cancellationToken = default
    );

    /// <summary>The head of the department holding the ticket passes it on; the new head and the customer are both told.</summary>
    Task<SupportTicketDto?> TransferToDepartmentAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        TransferTicketDepartmentRequestDto request,
        CancellationToken cancellationToken = default
    );

    Task<SupportTicketDto?> StaffCompleteAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        StaffCompleteTicketRequestDto request,
        CancellationToken cancellationToken = default
    );

    Task<SupportTicketDto?> HeadResolveAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        HeadResolveTicketRequestDto request,
        CancellationToken cancellationToken = default
    );

    /// <summary>A customer reopens a closed ticket of theirs that did not solve the problem.</summary>
    Task<SupportTicketDto?> ReopenByCustomerAsync(
        int ticketId,
        int customerId,
        string customerName,
        string? reason,
        CancellationToken cancellationToken = default
    );
    Task<SupportTicketDto?> UpdateTicketStatusAsync(
        int ticketId,
        int systemAdminId,
        string adminFullName,
        UpdateTicketStatusRequestDto request,
        CancellationToken cancellationToken = default
    );

    Task<(IReadOnlyList<AdminNotificationDto> Items, int UnreadCount)> GetAdminNotificationsAsync(
        int currentEmployeeId,
        string? status,
        int limit,
        CancellationToken cancellationToken = default
    );

    Task<bool> MarkAdminNotificationReadAsync(int currentEmployeeId, int notificationId, CancellationToken cancellationToken = default);

    Task<int> MarkAllAdminNotificationsReadAsync(int currentEmployeeId, CancellationToken cancellationToken = default);

    Task<(IReadOnlyList<CustomerNotificationDto> Items, int UnreadCount)> GetCustomerNotificationsAsync(
        int customerId,
        string? status,
        int limit,
        CancellationToken cancellationToken = default
    );

    Task<int> GetCustomerUnreadNotificationCountAsync(int customerId, CancellationToken cancellationToken = default);

    Task<bool> MarkCustomerNotificationReadAsync(int customerId, int notificationId, CancellationToken cancellationToken = default);

    Task<int> MarkAllCustomerNotificationsReadAsync(int customerId, CancellationToken cancellationToken = default);

    Task<(string Role, int? DepartmentId, string? DepartmentName)> ResolveEmployeeRoleInfoAsync(
        int employeeId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<SupportServiceItemDto>> GetAvailableServicesAsync(CancellationToken cancellationToken = default);
}
