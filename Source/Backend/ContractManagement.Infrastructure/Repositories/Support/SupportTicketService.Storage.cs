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

/// <summary>Reading and saving: the TICKET_* tables, and the state file that keeps what they do not.</summary>
public sealed partial class SupportTicketService
{
    /// <summary>
    /// Saves one ticket action in one go. EF retries a dropped connection by itself; when it still fails nothing is kept and the user is
    /// told to try again. The save is not cancelled with the request: the store file must follow what the database has.
    /// </summary>
    private Task SaveTicketAsync(MasterDbContext db, object ticket) =>
        SaveTicketAsync(ticket, () => db.SaveChangesAsync(CancellationToken.None));

    private async Task<int> SaveTicketAsync(object ticket, Func<Task<int>> save)
    {
        try
        {
            return await save();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Không lưu được ticket {Ticket} vào database; thao tác bị hủy.", ticket);
            throw new InternalAppException(503, "Chưa lưu được yêu cầu hỗ trợ. Vui lòng thử lại sau ít phút.");
        }
    }

    private static void AddHistory(
        MasterDbContext db,
        long ticketId,
        int? employeeStart,
        int? employeeFinished,
        int? changedByUserId,
        string? oldStatus,
        string? newStatus,
        string? notes
    ) =>
        db.TicketHistories.Add(
            new TicketHistory
            {
                TicketSupportId = ticketId,
                EmployeeIdStart = employeeStart,
                EmployeeIdFinished = employeeFinished,
                ChangedByUserId = changedByUserId,
                OldStatus = oldStatus,
                NewStatus = newStatus,
                // The whole text is in the ticket message; the history column is short.
                Notes = notes is null ? null : TruncatePreview(notes, NoteLimits.MaxLength - 1),
                ChangedAt = DateTime.UtcNow,
            }
        );

    /// <summary>A ticket is still worth showing without its picture, and the store file usually has it: only here a read error is not passed on.</summary>
    private async Task<List<TicketAttachment>> LoadTicketAttachmentsAsync(
        MasterDbContext db,
        IReadOnlyList<long> ticketIds,
        CancellationToken ct
    )
    {
        try
        {
            return await db
                .TicketAttachments.AsNoTracking()
                .Where(a =>
                    db.TicketMessages.Any(m =>
                        m.TicketMessageId == a.TicketMessageId && m.TicketSupportId != null && ticketIds.Contains(m.TicketSupportId.Value)
                    )
                )
                .OrderBy(a => a.TicketAttachmentId)
                .ToListAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "Không đọc được tệp đính kèm của {Count} ticket; ticket vẫn hiện với ảnh trong kho lưu.", ticketIds.Count);
            return [];
        }
    }

    // A database error here reaches the user as "try again": an empty or old list would look like the ticket is gone.
    /// <summary>Every ticket, or those of one customer, without messages and pictures: enough to filter, sort and count a list.</summary>
    private async Task<List<SupportTicketDto>> LoadTicketRowsAsync(int? customerId, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterDbContext>();
        var tickets = await db
            .TicketSupports.AsNoTracking()
            .Where(t => t.TicketStatus != DeletedStatus && (customerId == null || t.CustomerId == customerId))
            .ToListAsync(ct);
        return tickets.Count == 0 ? [] : await HydrateTicketDtosAsync(db, tickets, ct, messages: false);
    }

    private async Task<SupportTicketDto?> LoadSingleTicketFromDbAsync(int ticketId, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterDbContext>();
        var ticket = await db
            .TicketSupports.AsNoTracking()
            .FirstOrDefaultAsync(t => t.TicketSupportId == ticketId && t.TicketStatus != DeletedStatus, ct);
        return ticket == null ? null : (await HydrateTicketDtosAsync(db, [ticket], ct)).FirstOrDefault();
    }

    private async Task<List<SupportTicketDto>> HydrateTicketDtosAsync(
        MasterDbContext db,
        IReadOnlyList<TicketSupport> ticketEntities,
        CancellationToken ct,
        bool messages = true
    )
    {
        var ticketIds = ticketEntities.Select(t => t.TicketSupportId).ToList();

        var ticketMessages = messages
            ? await db
                .TicketMessages.AsNoTracking()
                .Where(m => m.TicketSupportId.HasValue && ticketIds.Contains(m.TicketSupportId.Value))
                .ToListAsync(ct)
            : [];

        var attachments = messages ? await LoadTicketAttachmentsAsync(db, ticketIds, ct) : [];

        var assignments = await db
            .TicketSupportEmployees.AsNoTracking()
            .Where(a => a.TicketSupportId.HasValue && ticketIds.Contains(a.TicketSupportId.Value))
            .ToListAsync(ct);

        var departments = await db.Departments.AsNoTracking().ToDictionaryAsync(d => d.DepartmentId, d => d.DepartmentName, ct);
        var employees = await db.Employees.AsNoTracking().ToDictionaryAsync(e => e.EmployeeId, ct);
        var services = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.ServiceId, s => s.ServiceName ?? string.Empty, ct);
        var customers = await db
            .Customers.AsNoTracking()
            .Where(c => db.TicketSupports.Any(t => t.CustomerId == c.CustomerId))
            .ToDictionaryAsync(c => c.CustomerId, ct);
        var messagesOf = ticketMessages.ToLookup(m => m.TicketSupportId!.Value);
        var assignmentsOf = assignments.ToLookup(a => a.TicketSupportId!.Value);
        var empDeptMap = await LoadEmployeeDepartmentMapAsync(db, ct);

        return ticketEntities
            .Select(e =>
            {
                var resolvedDeptId = (int?)e.DepartmentId;
                var ticketAssignments = assignmentsOf[e.TicketSupportId].ToList();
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
                    messagesOf[e.TicketSupportId].ToList(),
                    attachments,
                    ticketAssignments,
                    departments,
                    employees,
                    services,
                    customers
                );
            })
            .ToList();
    }

    /// <summary>Ticket times are stored in UTC, but SQL datetime loses that: without it the screens show them 7 hours early.</summary>
    private static DateTime? Utc(DateTime? value) => value is { } v ? DateTime.SpecifyKind(v, DateTimeKind.Utc) : null;

    private static SupportTicketDto MapEntityToDto(
        TicketSupport e,
        int? departmentId,
        IReadOnlyList<TicketMessage> messages,
        IReadOnlyList<TicketAttachment> attachments,
        IReadOnlyList<TicketSupportEmployee> assignments,
        Dictionary<long, string> departments,
        Dictionary<long, Employee> employees,
        Dictionary<long, string>? services = null,
        Dictionary<long, Customer>? customers = null
    )
    {
        var resolvedDeptId = departmentId ?? 2;
        var deptName = departments.TryGetValue(resolvedDeptId, out var dn) ? dn : GetDepartmentDisplayName(resolvedDeptId, null);

        string? serviceName = null;
        if (
            e.ServiceId.HasValue
            && services != null
            && services.TryGetValue(e.ServiceId.Value, out var sn)
            && !string.IsNullOrWhiteSpace(sn)
        )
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

        Employee? headEmp =
            headAssignment?.EmployeeId != null && employees.TryGetValue(headAssignment.EmployeeId.Value, out var h) ? h : null;
        Employee? staffEmp =
            staffAssignment?.EmployeeId != null && employees.TryGetValue(staffAssignment.EmployeeId.Value, out var s) ? s : null;

        var activeStaffIds = activeStaffAssignments
            .Where(a => a.EmployeeId.HasValue)
            .Select(a => (int)a.EmployeeId!.Value)
            .Distinct()
            .ToList();

        var activeStaffNames = activeStaffIds
            .Select(id =>
                employees.TryGetValue(id, out var emp) ? (emp.EmployeeDisplayName ?? emp.EmployeeUsername ?? $"NV #{id}") : $"NV #{id}"
            )
            .ToList();

        var attachmentDict = attachments
            .Where(a => a.TicketMessageId.HasValue)
            .GroupBy(a => a.TicketMessageId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var firstMessageId = messages.OrderBy(m => m.CreatedAt).FirstOrDefault(m => m.TicketMessageType == "INITIAL")?.TicketMessageId;
        var requestImages = firstMessageId is { } first ? attachmentDict.GetValueOrDefault(first) ?? [] : [];

        return new SupportTicketDto
        {
            TicketSupportId = (int)e.TicketSupportId,
            AttachmentUrls = ImageRefs(requestImages),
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
            AssignedEmployeeId =
                activeStaffIds.Count > 0
                    ? activeStaffIds[0]
                    : (staffEmp != null ? (int)staffEmp.EmployeeId : (int?)staffAssignment?.EmployeeId),
            AssignedEmployeeIds = activeStaffIds,
            AssignedEmployeeName =
                activeStaffNames.Count > 0
                    ? string.Join(", ", activeStaffNames)
                    : (staffEmp != null ? (staffEmp.EmployeeDisplayName ?? staffEmp.EmployeeUsername) : null),
            AssignedAt = Utc(staffAssignment?.TicketSupportEmployeeAssignedAt),
            Assignments = assignments
                .Select(a =>
                {
                    var emp = a.EmployeeId.HasValue ? employees.GetValueOrDefault(a.EmployeeId.Value) : null;
                    var assigner = a.TicketSupportEmployeeAssignedByEmployeeId.HasValue
                        ? employees.GetValueOrDefault(a.TicketSupportEmployeeAssignedByEmployeeId.Value)
                        : null;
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
                        AssignedByName = assigner?.EmployeeDisplayName ?? assigner?.EmployeeUsername,
                    };
                })
                .ToList(),
            Messages = messages
                .OrderBy(m => m.CreatedAt)
                .Select(m =>
                {
                    var msgAtts = attachmentDict.GetValueOrDefault(m.TicketMessageId);
                    var firstAtt = msgAtts?.FirstOrDefault();
                    var stored = ImageRefs(msgAtts ?? []);
                    var senderCust =
                        m.TicketMessageSenderCustomerId.HasValue
                        && customers != null
                        && customers.TryGetValue(m.TicketMessageSenderCustomerId.Value, out var sc)
                            ? sc
                            : cust;
                    return new SupportTicketMessageDto
                    {
                        TicketMessageId = (int)m.TicketMessageId,
                        TicketSupportId = (int)(m.TicketSupportId ?? e.TicketSupportId),
                        SenderCustomerId = (int?)m.TicketMessageSenderCustomerId,
                        SenderEmployeeId = (int?)m.TicketMessageSenderEmployeeId,
                        SenderName = m.TicketMessageSenderCustomerId.HasValue
                            ? (senderCust?.CustomerDisplayName ?? "Khách hàng")
                            : (
                                m.TicketMessageSenderEmployeeId.HasValue
                                && employees.TryGetValue(m.TicketMessageSenderEmployeeId.Value, out var se)
                                    ? (se.EmployeeDisplayName ?? se.EmployeeUsername ?? "Nhân viên hỗ trợ")
                                    : "Hệ thống hỗ trợ"
                            ),
                        IsFromEmployee = m.TicketMessageSenderEmployeeId.HasValue,
                        TicketMessageContent = m.TicketMessageContent ?? string.Empty,
                        TicketMessageType = m.TicketMessageType ?? "TEXT",
                        TicketMessageAttachmentUrl = stored.FirstOrDefault() ?? firstAtt?.FileName1,
                        AttachmentUrls = stored,
                        TicketMessageAttachmentName = firstAtt?.FileName2,
                        CreatedAt = Utc(m.CreatedAt) ?? DateTime.UtcNow,
                    };
                })
                .ToList(),
        };
    }

    private static List<SupportTicketDto> MergeTickets(List<SupportTicketDto> fromDb, List<SupportTicketDto> fromState)
    {
        var dict = new Dictionary<string, SupportTicketDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in fromState)
        {
            if (!string.IsNullOrWhiteSpace(t.TicketCode))
                dict[t.TicketCode] = t;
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
                            if (
                                (
                                    string.IsNullOrWhiteSpace(dbMsg.TicketMessageAttachmentUrl)
                                    || (
                                        !dbMsg.TicketMessageAttachmentUrl.StartsWith("data:image", StringComparison.OrdinalIgnoreCase)
                                        && !dbMsg.TicketMessageAttachmentUrl.StartsWith(ImageRef, StringComparison.Ordinal)
                                    )
                                ) && !string.IsNullOrWhiteSpace(stMsg.TicketMessageAttachmentUrl)
                            )
                            {
                                dbMsg.TicketMessageAttachmentUrl = stMsg.TicketMessageAttachmentUrl;
                            }
                            if (
                                string.IsNullOrWhiteSpace(dbMsg.TicketMessageAttachmentName)
                                && !string.IsNullOrWhiteSpace(stMsg.TicketMessageAttachmentName)
                            )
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

    private static string NormalizeStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
            return "Open";
        return status.Trim().ToLowerInvariant() switch
        {
            "in_progress" or "inprogress" or "pending_customer" or "inprocessing" => "In_Progress",
            "pendingheadapproval" or "pending_head_approval" => "PendingHeadApproval",
            "resolved" or "closed" or "completed" => "Resolved",
            _ => "Open",
        };
    }

    private static string NormalizePriority(string? priority)
    {
        if (string.IsNullOrWhiteSpace(priority))
            return "Medium";
        return priority.Trim().ToLowerInvariant() switch
        {
            "low" => "Low",
            "high" => "High",
            "urgent" => "Urgent",
            _ => "Medium",
        };
    }

    private async Task<SupportTicketStoreState> EnsureStateLoadedAsync(CancellationToken cancellationToken)
    {
        if (_cachedState is not null)
            return _cachedState;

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
            // Written beside and swapped in: a stop halfway must not break the only copy of the customers' images.
            var written = _storeFilePath + ".tmp";
            await File.WriteAllTextAsync(written, json, cancellationToken);
            File.Move(written, _storeFilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Không thể ghi file lưu trữ SupportTicket.");
        }
    }

    private static SupportTicketDto CloneTicketWithViewer(
        SupportTicketDto src,
        string viewerRole,
        int? viewerEmployeeId,
        int? viewerDepartmentId,
        string? imageApi = null
    )
    {
        var copy = CloneTicket(src);
        copy.ViewerRole = viewerRole;
        copy.ViewerEmployeeId = viewerEmployeeId;
        copy.ViewerDepartmentId = viewerDepartmentId;

        if (string.Equals(viewerRole, "STAFF", StringComparison.OrdinalIgnoreCase))
        {
            // Nhân viên được phân công không có phần nhắn tin với khách hàng: chỉ thấy INITIAL, ASSIGNMENT, STAFF_COMPLETION, STAFF_REPORT, RESOLUTION
            copy.Messages = copy
                .Messages.Where(m =>
                    !string.Equals(m.TicketMessageType, "CUSTOMER_REPLY", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(m.TicketMessageType, "STAFF_REPLY", StringComparison.OrdinalIgnoreCase)
                )
                .ToList();
        }
        else if (string.Equals(viewerRole, "CUSTOMER", StringComparison.OrdinalIgnoreCase))
        {
            // Khách hàng chỉ thấy tin nhắn trao đổi trực tiếp với Trưởng phòng & kết quả cuối cùng, không thấy trao đổi nội bộ
            copy.Messages = copy
                .Messages.Where(m =>
                    !string.Equals(m.TicketMessageType, "ASSIGNMENT", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(m.TicketMessageType, "STAFF_COMPLETION", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(m.TicketMessageType, "STAFF_REPORT", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(m.TicketMessageType, "INTERNAL_NOTE", StringComparison.OrdinalIgnoreCase)
                )
                .ToList();
        }

        AddressImages(copy, imageApi ?? (viewerRole == "CUSTOMER" ? "/api/customer/support/tickets" : "/api/internal/tickets"));
        return copy;
    }

    private static string? CleanMojibake(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return text;
        return text.Replace("HoÃ ng TrÆ°á»Ÿng PhÃ²ng Kinh Doanh", "Hoàng Trưởng Phòng Kinh Doanh")
            .Replace("HoÃ ng TrÆ°á»Ÿng PhÃ²ng Kinh Doanh", "Hoàng Trưởng Phòng Kinh Doanh")
            .Replace("Nháº­t bá»‘ cá»§a cÃ¡c loáº¡i bá»‘", "Nhật Bố")
            .Replace("Nh\u00E1\u00BA\u00ADt b\u00E1\u00BB\u2018 c\u00C3\u00A1c lo\u00E1\u00BA\u00A1i b\u00E1\u00BB\u2018", "Nhật Bố")
            .Replace("Nhật bố của các loại bố", "Nhật Bố")
            .Replace("VÅ© TrÆ°á»Ÿng PhÃ²ng HÃ nh ChÃ­nh - PhÃ¡p Cháº¿", "Vũ Trưởng Phòng Hành Chính - Pháp Chế")
            .Replace("BÃ¹i ChuyÃªn ViÃªn PhÃ¡p Cháº¿", "Bùi Chuyên Viên Pháp Chế");
    }

    private static SupportTicketDto CloneTicket(SupportTicketDto src) =>
        new()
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
            Assignments = src
                .Assignments.Select(a => new TicketEmployeeAssignmentDto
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
                    AssignedByName = CleanMojibake(a.AssignedByName),
                })
                .ToList(),
            Messages = src
                .Messages.Select(m => new SupportTicketMessageDto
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
                    CreatedAt = m.CreatedAt,
                })
                .ToList(),
        };
}
