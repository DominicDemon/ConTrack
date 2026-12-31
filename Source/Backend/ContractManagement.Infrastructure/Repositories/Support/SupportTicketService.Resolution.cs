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

/// <summary>What ends a ticket or brings it back: the report, the result, reopening, the status, deletion.</summary>
public sealed partial class SupportTicketService
{
    public async Task<bool> DeleteByDirectorAsync(
        int ticketId,
        int directorId,
        string directorName,
        CancellationToken cancellationToken = default
    )
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var ticket = await FindTicketAsync(ticketId, cancellationToken);
            if (ticket is null)
                return false;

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
                AddHistory(db, ticketId, null, null, directorId, oldStatus, DeletedStatus, $"Giám đốc {directorName} xóa ticket.");
                await SaveTicketAsync(db, ticketId);
            }

            var state = await EnsureStateLoadedAsync(CancellationToken.None);
            state.DeletedTickets.Add(
                new DeletedSupportTicket
                {
                    Ticket = ticket,
                    DeletedAt = now,
                    DeletedByEmployeeId = directorId,
                    DeletedByName = directorName,
                }
            );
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

    public async Task<SupportTicketDto?> StaffCompleteAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        StaffCompleteTicketRequestDto request,
        CancellationToken cancellationToken = default
    )
    {
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var roleInfo = await ResolveEmployeeRoleInfoAsync(currentEmployeeId, cancellationToken);
            if (roleInfo.Role == "SYSADMIN")
                return null;

            var state = await EnsureStateLoadedAsync(cancellationToken);
            var ticket = state.Tickets.FirstOrDefault(t => t.TicketSupportId == ticketId)
                ?? await LoadSingleTicketFromDbAsync(ticketId, cancellationToken);
            if (ticket is null)
                return null;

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
                var isActiveAssignee =
                    ticket.AssignedEmployeeId == currentEmployeeId
                    || ticket.AssignedEmployeeIds.Contains(currentEmployeeId)
                    || ticket.Assignments.Any(a =>
                        a.EmployeeId == currentEmployeeId
                        && string.Equals(a.AssignmentRole, "ASSIGNEE", StringComparison.OrdinalIgnoreCase)
                        && a.UnassignedAt == null
                    );

                if (!isActiveAssignee)
                {
                    throw new ArgumentException("Yêu cầu này đã được chuyển giao cho nhân sự khác phụ trách. Bạn chỉ có thể xem lịch sử.");
                }
            }

            var isUnresolved =
                string.Equals(request.ReportType, "UNRESOLVED", StringComparison.OrdinalIgnoreCase)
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
                        CreatedAt = DateTime.UtcNow,
                    };
                    db.TicketMessages.Add(msg);

                    AddHistory(
                        db,
                        ticketId,
                        currentEmployeeId,
                        null,
                        currentEmployeeId,
                        "In_Progress",
                        newStatus,
                        isUnresolved
                            ? $"Nhân viên {currentEmployeeName} báo cáo chưa xử lý được / đề xuất chuyển người: {request.Resolution.Trim()}"
                            : $"Nhân viên {currentEmployeeName} gửi kết quả hoàn tất lên Trưởng phòng: {request.Resolution.Trim()}"
                    );
                    await SaveTicketAsync(db, ticketId);
                }
            }

            if (!isUnresolved)
            {
                ticket.TicketResolution = request.Resolution.Trim();
            }
            ticket.TicketStatus = newStatus;
            ticket.UpdatedAt = DateTime.UtcNow;

            ticket.Messages.Add(
                new SupportTicketMessageDto
                {
                    TicketMessageId = state.NextMessageId++,
                    TicketSupportId = ticketId,
                    SenderEmployeeId = currentEmployeeId,
                    SenderName = currentEmployeeName,
                    IsFromEmployee = true,
                    TicketMessageContent = msgContent,
                    TicketMessageType = msgType,
                    CreatedAt = DateTime.UtcNow,
                }
            );

            state.Tickets.RemoveAll(t => t.TicketSupportId == ticketId);
            state.Tickets.Insert(0, ticket);

            state.AdminNotifications.Insert(
                0,
                new AdminNotificationDto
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
                    CreatedAtUtc = DateTime.UtcNow,
                }
            );

            await SaveStateAsync(state, CancellationToken.None);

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
        CancellationToken cancellationToken = default
    )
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
            if (existingTicket is null)
                return null;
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
                    if (request.CloseTicket)
                        ticketEntity.TicketClosedAt = DateTime.UtcNow;
                    ticketEntity.UpdatedAt = DateTime.UtcNow;

                    var msg = new TicketMessage
                    {
                        TicketSupportId = ticketId,
                        TicketMessageSenderEmployeeId = currentEmployeeId,
                        TicketMessageType = "RESOLUTION",
                        TicketMessageContent = customerNotice,
                        CreatedAt = DateTime.UtcNow,
                    };
                    db.TicketMessages.Add(msg);

                    AddHistory(
                        db,
                        ticketId,
                        currentEmployeeId,
                        null,
                        currentEmployeeId,
                        oldStatus,
                        targetStatus,
                        $"{roleLabel} {currentEmployeeName} gửi kết quả cho khách hàng: {customerNotice}"
                    );
                    await SaveTicketAsync(db, ticketId);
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
                        ticket.Assignments.Add(
                            new TicketEmployeeAssignmentDto
                            {
                                TicketSupportEmployeeId = ticket.Assignments.Count + 1,
                                TicketSupportId = ticketId,
                                EmployeeId = currentEmployeeId,
                                EmployeeName = currentEmployeeName,
                                AssignmentRole = "ASSIGNEE",
                                AssignedAt = DateTime.UtcNow,
                                AssignedByEmployeeId = currentEmployeeId,
                                AssignedByName = currentEmployeeName,
                            }
                        );
                    }
                }

                ticket.TicketResolution = resolutionText;
                ticket.TicketStatus = targetStatus;
                ticket.TicketResolvedAt = DateTime.UtcNow;
                if (request.CloseTicket)
                    ticket.TicketClosedAt = DateTime.UtcNow;
                ticket.UpdatedAt = DateTime.UtcNow;

                ticket.Messages.Add(
                    new SupportTicketMessageDto
                    {
                        TicketMessageId = state.NextMessageId++,
                        TicketSupportId = ticketId,
                        SenderEmployeeId = currentEmployeeId,
                        SenderName = currentEmployeeName,
                        IsFromEmployee = true,
                        TicketMessageContent = customerNotice,
                        TicketMessageType = "RESOLUTION",
                        CreatedAt = DateTime.UtcNow,
                    }
                );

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
                        state.AdminNotifications.Insert(
                            0,
                            new AdminNotificationDto
                            {
                                NotificationId = state.NextNotificationId++,
                                Title = request.CloseTicket
                                    ? $"Yêu cầu [{ticket.TicketCode}] đã hoàn thành"
                                    : $"Yêu cầu [{ticket.TicketCode}] có cập nhật kết quả",
                                Body =
                                    $"{roleLabel} {currentEmployeeName} đã {(request.CloseTicket ? "gửi kết quả và đóng phiếu" : "cập nhật kết quả")}: {ticket.TicketSubject}",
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
                                CreatedAtUtc = DateTime.UtcNow,
                            }
                        );
                    }
                }

                TellHeadAboutDirector(
                    state,
                    ticket,
                    roleInfo.Role,
                    ticket.AssignedEmployeeIds,
                    $"Giám đốc đã gửi kết quả Ticket [{ticket.TicketCode}] cho khách",
                    $"Giám đốc {currentEmployeeName} đã {(request.CloseTicket ? "gửi kết quả và đóng phiếu" : "cập nhật kết quả")}: {ticket.TicketSubject}",
                    "director-resolved"
                );
                await SaveStateAsync(state, CancellationToken.None);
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

    /// <summary>
    /// The customer is not satisfied with the result: a closed (Resolved) ticket of theirs goes back to work. It returns to its
    /// assignees (In_Progress) or to the department head (Open); the reason is kept as a customer message and the head is notified.
    /// </summary>
    public async Task<SupportTicketDto?> ReopenByCustomerAsync(
        int ticketId,
        int customerId,
        string customerName,
        string? reason,
        CancellationToken cancellationToken = default
    )
    {
        if (customerId <= 0)
            throw new ArgumentException("Thiếu khách hàng mở lại yêu cầu.");
        var why = (reason ?? string.Empty).Trim();
        if (why.Length is < 5 or > NoteLimits.MaxLength)
            throw new ArgumentException($"Cho biết lý do mở lại yêu cầu (5–{NoteLimits.MaxLength} ký tự).");
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var state = await EnsureStateLoadedAsync(cancellationToken);
            var ticket = state.Tickets.FirstOrDefault(t => t.TicketSupportId == ticketId)
                ?? await LoadSingleTicketFromDbAsync(ticketId, cancellationToken);
            if (ticket is null || !BelongsToCustomerTenant(ticket, 0, string.Empty, customerId))
                return null;
            if (!string.Equals(NormalizeStatus(ticket.TicketStatus), "Resolved", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Chỉ mở lại được yêu cầu đã đóng.");
            var now = DateTime.UtcNow;
            var assigned = ticket.AssignedEmployeeIds is { Count: > 0 } || ticket.AssignedEmployeeId is > 0;
            var newStatus = assigned ? "In_Progress" : "Open";
            var content = "Khách hàng mở lại yêu cầu: " + why;

            using (var scope = _scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetService<MasterDbContext>();
                var entity = db is null
                    ? null
                    : await db.TicketSupports.FirstOrDefaultAsync(t => t.TicketSupportId == ticketId, cancellationToken);
                if (db is not null && entity is not null)
                {
                    var oldStatus = entity.TicketStatus;
                    entity.TicketStatus = newStatus;
                    entity.TicketResolvedAt = null;
                    entity.TicketClosedAt = null;
                    entity.UpdatedAt = now;
                    db.TicketMessages.Add(
                        new TicketMessage
                        {
                            TicketSupportId = ticketId,
                            TicketMessageSenderCustomerId = customerId,
                            TicketMessageContent = content,
                            TicketMessageType = "CUSTOMER_REPLY",
                            CreatedAt = now,
                        }
                    );
                    AddHistory(db, ticketId, null, null, null, oldStatus, newStatus, content);
                    await SaveTicketAsync(db, ticketId);
                }
            }

            ticket.TicketStatus = newStatus;
            ticket.TicketResolvedAt = null;
            ticket.TicketClosedAt = null;
            ticket.UpdatedAt = now;
            ticket.Messages.Add(
                new SupportTicketMessageDto
                {
                    TicketMessageId = state.NextMessageId++,
                    TicketSupportId = ticketId,
                    SenderCustomerId = customerId,
                    SenderName = customerName,
                    IsFromEmployee = false,
                    TicketMessageContent = content,
                    TicketMessageType = "CUSTOMER_REPLY",
                    CreatedAt = now,
                }
            );
            state.Tickets.RemoveAll(t => t.TicketSupportId == ticketId);
            state.Tickets.Insert(0, ticket);
            state.AdminNotifications.Insert(
                0,
                new AdminNotificationDto
                {
                    NotificationId = state.NextNotificationId++,
                    SubjectType = "SupportTicket",
                    SubjectId = ticket.TicketSupportId,
                    TicketCode = ticket.TicketCode,
                    TenantName = ticket.TenantName,
                    TenantCode = ticket.TenantCode,
                    Title = $"[{ticket.Department}] Khách hàng mở lại {ticket.TicketCode}",
                    Body = $"{customerName}: {TruncatePreview(why, 160)}",
                    Priority = ticket.TicketPriority,
                    DepartmentId = ticket.DepartmentId,
                    Department = ticket.Department,
                    TargetEmployeeId = ticket.DepartmentHeadEmployeeId ?? ticket.AssignedEmployeeId,
                    ActionKey = "customer-reopened-ticket",
                    CreatedAtUtc = now,
                }
            );
            await SaveStateAsync(state, CancellationToken.None);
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
        CancellationToken cancellationToken = default
    )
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
            if (ticket is null)
                return null;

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
                        if (!string.IsNullOrWhiteSpace(request.Resolution))
                            entity.TicketResolution = request.Resolution;
                        if (normalizedStatus == "Resolved")
                        {
                            entity.TicketResolvedAt = DateTime.UtcNow;
                            entity.TicketClosedAt = DateTime.UtcNow;
                        }
                        entity.UpdatedAt = DateTime.UtcNow;

                        AddHistory(
                            db,
                            ticketId,
                            null,
                            null,
                            systemAdminId > 0 ? systemAdminId : null,
                            oldStatus,
                            normalizedStatus,
                            request.Resolution
                        );
                        await SaveTicketAsync(db, ticketId);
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
                        "ticket-resolved"
                    );
                    shouldNotifyCustomer = true;
                    resolutionNotice = notice;
                }
            }
            ticket.UpdatedAt = DateTime.UtcNow;

            await SaveStateAsync(state, CancellationToken.None);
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
}
