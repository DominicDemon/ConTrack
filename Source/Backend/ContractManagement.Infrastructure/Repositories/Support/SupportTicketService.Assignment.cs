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

/// <summary>The head assigns the ticket within the department, or passes it on to another one.</summary>
public sealed partial class SupportTicketService
{
    public async Task<IReadOnlyList<DepartmentEmployeeDto>> GetDepartmentStaffAsync(
        int ticketId,
        int currentEmployeeId,
        CancellationToken cancellationToken = default
    )
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetService<MasterDbContext>();
        if (db == null)
            return [];

        var deptId = (int?)
            await db
                .TicketSupports.AsNoTracking()
                .Where(t => t.TicketSupportId == ticketId)
                .Select(t => t.DepartmentId)
                .FirstOrDefaultAsync(cancellationToken);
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

        var dept = await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.DepartmentId == deptId.Value, cancellationToken);
        var deptName = dept?.DepartmentName ?? GetDepartmentDisplayName(deptId.Value, null);
        var deptManagerId = dept?.DepartmentManagerEmployeeId;

        var allActiveEmployees = await db
            .Employees.AsNoTracking()
            .Where(e => e.EmployeeStatus == "ACTIVE")
            .OrderBy(e => e.EmployeeDisplayName)
            .ToListAsync(cancellationToken);

        var empDeptMap = await LoadEmployeeDepartmentMapAsync(db, cancellationToken);
        // Workload: open tickets each employee is currently assigned to.
        var workload = await (
            from a in db.TicketSupportEmployees.AsNoTracking()
            join t in db.TicketSupports.AsNoTracking() on a.TicketSupportId equals t.TicketSupportId
            where
                a.TicketSupportEmployeeAssignmentRole == "ASSIGNEE"
                && a.TicketSupportEmployeeUnassignedAt == null
                && a.EmployeeId != null
                && t.TicketStatus != "Resolved"
                && t.TicketStatus != "RESOLVED"
                && t.TicketStatus != "Closed"
                && t.TicketStatus != DeletedStatus
            group a by a.EmployeeId!.Value into g
            select new { EmployeeId = g.Key, Count = g.Select(x => x.TicketSupportId).Distinct().Count() }
        ).ToDictionaryAsync(x => x.EmployeeId, x => x.Count, cancellationToken);

        var currentAssignees = await db
            .TicketSupportEmployees.AsNoTracking()
            .Where(a =>
                a.TicketSupportId == ticketId
                && a.TicketSupportEmployeeAssignmentRole == "ASSIGNEE"
                && a.TicketSupportEmployeeUnassignedAt == null
                && a.EmployeeId != null
            )
            .Select(a => a.EmployeeId!.Value)
            .ToListAsync(cancellationToken);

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

            filteredStaff.Add(
                new DepartmentEmployeeDto
                {
                    EmployeeId = (int)emp.EmployeeId,
                    EmployeeName = CleanMojibake(
                        !string.IsNullOrWhiteSpace(emp.EmployeeDisplayName) ? emp.EmployeeDisplayName : emp.EmployeeUsername
                    ) ?? string.Empty,
                    EmployeeCode = emp.EmployeeCode,
                    EmployeeEmail = emp.EmployeeEmail,
                    DepartmentId = deptId.Value,
                    DepartmentName = CleanMojibake(deptName) ?? deptName,
                    IsManager = isManager && !isDirector,
                    IsDirector = isDirector,
                    EmployeePhone = emp.EmployeePhone,
                    ActiveTicketCount = workload.GetValueOrDefault(emp.EmployeeId),
                }
            );
        }

        return filteredStaff.OrderBy(x => x.ActiveTicketCount).ThenBy(x => x.EmployeeName).ToList();
    }

    public async Task<SupportTicketDto?> AssignToStaffAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        AssignTicketToStaffRequestDto request,
        CancellationToken cancellationToken = default
    )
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
            if (existingStateTicket is null)
                return null;
            if (string.Equals(NormalizeStatus(existingStateTicket.TicketStatus), "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Yêu cầu hỗ trợ này đã hoàn thành và đóng, không thể phân công tiếp.");
            }
            EnsureStillInDepartment(existingStateTicket, currentEmployeeId, roleInfo.Role, roleInfo.DepartmentId);

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetService<MasterDbContext>();

            var assignedPriority = !string.IsNullOrWhiteSpace(request.Priority) ? NormalizePriority(request.Priority) : null;
            var priorityLabel = (assignedPriority ?? "Medium") switch
            {
                "Urgent" => "Khẩn cấp",
                "High" => "Cao",
                "Low" => "Thấp",
                _ => "Bình thường",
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
                selectedStaffEntities = await db
                    .Employees.AsNoTracking()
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

                    var activeDbAssignees = await db
                        .TicketSupportEmployees.Where(a =>
                            a.TicketSupportId == ticketId
                            && a.TicketSupportEmployeeAssignmentRole == "ASSIGNEE"
                            && a.TicketSupportEmployeeUnassignedAt == null
                        )
                        .ToListAsync(cancellationToken);

                    if (
                        activeDbAssignees.Any(a => a.EmployeeId is { } employeeId && !targetStaffIds.Contains((int)employeeId))
                        && string.IsNullOrWhiteSpace(request.Note)
                    )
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
                        var alreadyActive = activeDbAssignees.Any(a =>
                            a.EmployeeId == st.EmployeeId && a.TicketSupportEmployeeUnassignedAt == null
                        );
                        if (!alreadyActive)
                        {
                            db.TicketSupportEmployees.Add(
                                new TicketSupportEmployee
                                {
                                    TicketSupportId = ticketId,
                                    EmployeeId = st.EmployeeId,
                                    TicketSupportEmployeeAssignmentRole = "ASSIGNEE",
                                    TicketSupportEmployeeAssignedAt = now,
                                    TicketSupportEmployeeAssignedByEmployeeId = currentEmployeeId,
                                }
                            );
                        }
                    }

                    var staffNamesText = string.Join(
                        ", ",
                        selectedStaffEntities.Select(s => s.EmployeeDisplayName ?? s.EmployeeUsername ?? $"NV #{s.EmployeeId}")
                    );
                    var noteText = string.IsNullOrWhiteSpace(request.Note)
                        ? (
                            isSelfAssignOnly
                                ? $"{actorTitle} trực tiếp tiếp nhận và xử lý yêu cầu."
                                : (
                                    hadPreviousAssignee
                                        ? "Điều phối chuyển giao/bổ sung nhân sự tiếp nhận xử lý yêu cầu."
                                        : "Vui lòng tiếp nhận và xử lý yêu cầu của khách hàng."
                                )
                        )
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
                        CreatedAt = now,
                    };
                    db.TicketMessages.Add(msg);

                    AddHistory(
                        db,
                        ticketId,
                        currentEmployeeId,
                        targetStaffIds.FirstOrDefault(),
                        currentEmployeeId,
                        oldStatus,
                        "In_Progress",
                        historyNotes
                    );
                    await SaveTicketAsync(db, ticketId);
                }
            }

            var ticket = existingStateTicket;
            if (ticket != null)
            {
                var staffDict = selectedStaffEntities.ToDictionary(s => (int)s.EmployeeId);
                var staffNamesList = targetStaffIds
                    .Select(id =>
                        staffDict.TryGetValue(id, out var emp)
                            ? (emp.EmployeeDisplayName ?? emp.EmployeeUsername ?? $"Nhân viên #{id}")
                            : (id == currentEmployeeId ? currentEmployeeName : $"Nhân viên #{id}")
                    )
                    .ToList();
                var joinedNames = string.Join(", ", staffNamesList);

                var activeStateAssignees = ticket
                    .Assignments.Where(a =>
                        string.Equals(a.AssignmentRole, "ASSIGNEE", StringComparison.OrdinalIgnoreCase) && a.UnassignedAt == null
                    )
                    .ToList();

                if (
                    db == null
                    && activeStateAssignees.Any(a => !targetStaffIds.Contains(a.EmployeeId))
                    && string.IsNullOrWhiteSpace(request.Note)
                )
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
                    ? (
                        isSelfAssignOnly
                            ? $"{actorTitle} trực tiếp tiếp nhận và xử lý yêu cầu."
                            : (
                                hadPreviousAssignee
                                    ? "Điều phối chuyển giao/bổ sung nhân sự tiếp nhận xử lý yêu cầu."
                                    : "Vui lòng tiếp nhận và xử lý yêu cầu của khách hàng."
                            )
                    )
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
                        && a.UnassignedAt == null
                    );

                    if (!alreadyActive)
                    {
                        var emp = staffDict.GetValueOrDefault(targetId);
                        var empName = emp?.EmployeeDisplayName
                            ?? emp?.EmployeeUsername
                            ?? (targetId == currentEmployeeId ? currentEmployeeName : $"Nhân viên #{targetId}");
                        ticket.Assignments.Add(
                            new TicketEmployeeAssignmentDto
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
                                AssignedByName = currentEmployeeName,
                            }
                        );
                    }
                }

                ticket.Messages.Add(
                    new SupportTicketMessageDto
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
                        CreatedAt = now,
                    }
                );

                state.Tickets.RemoveAll(t => t.TicketSupportId == ticketId);
                state.Tickets.Insert(0, ticket);

                // Taking the ticket oneself is told too (once), so it stays in the bell and the mailbox like any other task.
                foreach (var targetId in targetStaffIds.Where(id => id != currentEmployeeId || !selfAlreadyAssigned))
                {
                    var isSelf = targetId == currentEmployeeId;
                    state.AdminNotifications.Insert(
                        0,
                        new AdminNotificationDto
                        {
                            NotificationId = state.NextNotificationId++,
                            Title = isSelf
                                ? $"Bạn đã nhận xử lý Ticket [{ticket.TicketCode}]"
                                : $"Bạn được phân công xử lý Ticket [{ticket.TicketCode}]",
                            Body = isSelf
                                ? $"Bạn tự phân công cho mình: {ticket.TicketSubject}"
                                : $"{actorTitle} {currentEmployeeName} đã giao việc cho bạn: {ticket.TicketSubject}",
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
                            CreatedAtUtc = now,
                        }
                    );

                    if (staffDict.TryGetValue(targetId, out var empToEmail))
                    {
                        staffToNotify.Add(empToEmail);
                    }
                }

                TellHeadAboutDirector(
                    state,
                    ticket,
                    roleInfo.Role,
                    targetStaffIds,
                    $"Giám đốc đã phân công Ticket [{ticket.TicketCode}]",
                    $"Giám đốc {currentEmployeeName} giao cho {joinedNames}: {ticket.TicketSubject}",
                    "director-assigned"
                );
                await SaveStateAsync(state, CancellationToken.None);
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
                await SendStaffAssignmentNotificationAsync(
                    assignedTicket,
                    staffMember,
                    $"{actorTitle} {currentEmployeeName}",
                    assignmentNote
                );
            }
        }

        return assignedTicket is null ? null : CloneTicketWithViewer(assignedTicket, roleForViewer, currentEmployeeId, deptForViewer);
    }

    /// <summary>Departments that handle tickets (see CanEmployeeViewTicket): Kỹ thuật and Hành chính.</summary>
    private static readonly long[] TicketDepartmentIds = [2, 5];

    public async Task<IReadOnlyList<TicketTransferTargetDto>?> GetTransferTargetsAsync(
        int ticketId,
        int currentEmployeeId,
        CancellationToken cancellationToken = default
    )
    {
        var ticket = await GetByIdAsync(ticketId, currentEmployeeId, cancellationToken);
        if (ticket is null)
            return null;

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterDbContext>();
        var departments = await db
            .Departments.AsNoTracking()
            .Where(d => TicketDepartmentIds.Contains(d.DepartmentId) && d.DepartmentId != ticket.DepartmentId)
            .OrderBy(d => d.DepartmentId)
            .ToListAsync(cancellationToken);

        var targets = new List<TicketTransferTargetDto>();
        foreach (var department in departments)
        {
            var head = await FindDepartmentHeadAsync(db, (int)department.DepartmentId, cancellationToken);
            targets.Add(
                new TicketTransferTargetDto
                {
                    DepartmentId = (int)department.DepartmentId,
                    DepartmentName = department.DepartmentName,
                    HeadName = head?.EmployeeDisplayName ?? head?.EmployeeUsername,
                }
            );
        }
        return targets;
    }

    public async Task<SupportTicketDto?> TransferToDepartmentAsync(
        int ticketId,
        int currentEmployeeId,
        string currentEmployeeName,
        TransferTicketDepartmentRequestDto request,
        CancellationToken cancellationToken = default
    )
    {
        var reason = (request.Reason ?? string.Empty).Trim();
        if (reason.Length is < 5 or > NoteLimits.MaxLength)
            throw new ArgumentException($"Nhập lý do chuyển phòng ban (5–{NoteLimits.MaxLength} ký tự).");
        if (!TicketDepartmentIds.Contains(request.DepartmentId))
            throw new ArgumentException("Phòng ban này không xử lý yêu cầu hỗ trợ.");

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
            if (ticket is null || !CanEmployeeViewTicket(ticket, currentEmployeeId, roleInfo.Role, roleInfo.DepartmentId))
                return null;
            if (!IsHeadOrDirector(roleInfo.Role))
                throw new ArgumentException("Chỉ Trưởng phòng mới được chuyển yêu cầu sang phòng ban khác.");

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MasterDbContext>();
            var entity = await db.TicketSupports.FirstOrDefaultAsync(t => t.TicketSupportId == ticketId, cancellationToken);
            if (entity is null)
                return null;
            if (NormalizeStatus(entity.TicketStatus) == "Resolved")
                throw new ArgumentException("Yêu cầu hỗ trợ này đã hoàn thành và đóng, không thể chuyển phòng ban.");
            if (request.DepartmentId == (ticket.DepartmentId ?? ResolveDepartmentIdFromInput(null, ticket.Department)))
                throw new ArgumentException("Yêu cầu đang ở phòng ban này rồi.");

            var department = await db
                .Departments.AsNoTracking()
                .FirstOrDefaultAsync(d => d.DepartmentId == request.DepartmentId, cancellationToken);
            var toDepartment = !string.IsNullOrWhiteSpace(department?.DepartmentName)
                ? department.DepartmentName
                : GetDepartmentDisplayName(request.DepartmentId, null);
            // Without a head nobody would be told and the ticket would be stuck again.
            newHead = await FindDepartmentHeadAsync(db, request.DepartmentId, cancellationToken)
                ?? throw new ArgumentException($"{toDepartment} chưa có Trưởng phòng đang hoạt động để tiếp nhận yêu cầu.");

            fromDepartment = ticket.Department;
            var now = DateTime.UtcNow;
            var newHeadName = newHead.EmployeeDisplayName ?? newHead.EmployeeUsername ?? "Trưởng phòng";
            var content =
                $"Yêu cầu được chuyển từ {fromDepartment} sang {toDepartment} (Trưởng phòng {newHeadName} tiếp nhận).\nLý do: {reason}";
            var oldStatus = entity.TicketStatus;

            // Department, status, who holds it and the message are saved together.
            entity.DepartmentId = request.DepartmentId;
            entity.TicketStatus = "Open";
            entity.TicketResolution = null;
            entity.TicketResolvedAt = null;
            entity.UpdatedAt = now;
            var activeRows = await db
                .TicketSupportEmployees.Where(a => a.TicketSupportId == ticketId && a.TicketSupportEmployeeUnassignedAt == null)
                .ToListAsync(cancellationToken);
            foreach (var row in activeRows)
                row.TicketSupportEmployeeUnassignedAt = now;
            db.TicketSupportEmployees.Add(
                new TicketSupportEmployee
                {
                    TicketSupportId = ticketId,
                    EmployeeId = newHead.EmployeeId,
                    TicketSupportEmployeeAssignmentRole = "DEPARTMENT_HEAD",
                    TicketSupportEmployeeAssignedAt = now,
                    TicketSupportEmployeeAssignedByEmployeeId = currentEmployeeId,
                }
            );
            db.TicketMessages.Add(
                new TicketMessage
                {
                    TicketSupportId = ticketId,
                    TicketMessageSenderEmployeeId = currentEmployeeId,
                    TicketMessageContent = content,
                    TicketMessageType = "TRANSFER",
                    CreatedAt = now,
                }
            );
            AddHistory(
                db,
                ticketId,
                currentEmployeeId,
                (int)newHead.EmployeeId,
                currentEmployeeId,
                oldStatus,
                "Open",
                $"{currentEmployeeName}: {content}"
            );
            await SaveTicketAsync(db, ticketId);

            var previousAssignees = ticket
                .Assignments.Where(a => a.AssignmentRole == "ASSIGNEE" && a.UnassignedAt == null && a.EmployeeId != currentEmployeeId)
                .Select(a => a.EmployeeId)
                .Distinct()
                .ToList();
            // The head who loses the ticket did not move it themselves this time.
            if (
                roleInfo.Role == DirectorRole
                && ticket.DepartmentHeadEmployeeId is { } formerHead
                && formerHead != newHead.EmployeeId
                && !previousAssignees.Contains(formerHead)
            )
                previousAssignees.Add(formerHead);
            foreach (var assignment in ticket.Assignments.Where(a => a.UnassignedAt == null))
                assignment.UnassignedAt = now;
            ticket.Assignments.Add(
                new TicketEmployeeAssignmentDto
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
                    AssignedByName = currentEmployeeName,
                }
            );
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
            ticket.Messages.Add(
                new SupportTicketMessageDto
                {
                    TicketMessageId = state.NextMessageId++,
                    TicketSupportId = ticketId,
                    SenderEmployeeId = currentEmployeeId,
                    SenderName = currentEmployeeName,
                    IsFromEmployee = true,
                    TicketMessageContent = content,
                    TicketMessageType = "TRANSFER",
                    CreatedAt = now,
                }
            );
            state.Tickets.RemoveAll(t => t.TicketSupportId == ticketId);
            state.Tickets.Insert(0, ticket);

            // Earlier employee notifications point to a ticket the old department can no longer open.
            state.AdminNotifications.RemoveAll(n => n.SubjectId == ticketId);
            foreach (var employeeId in previousAssignees)
            {
                state.AdminNotifications.Insert(
                    0,
                    TransferNotification(
                        employeeId,
                        fromDepartmentId,
                        fromDepartment,
                        MovedAwayActionKey,
                        $"Ticket [{ticket.TicketCode}] đã chuyển sang {toDepartment}",
                        "Bạn không cần xử lý yêu cầu này nữa."
                    )
                );
            }
            state.AdminNotifications.Insert(
                0,
                TransferNotification(
                    (int)newHead.EmployeeId,
                    request.DepartmentId,
                    toDepartment,
                    "transferred-ticket",
                    $"Yêu cầu được chuyển tới phòng bạn: [{ticket.TicketCode}]",
                    $"{(roleInfo.Role == DirectorRole ? $"Giám đốc {currentEmployeeName}" : $"{currentEmployeeName} ({fromDepartment})")} chuyển: {ticket.TicketSubject}. Lý do: {TruncatePreview(reason, 160)}"
                )
            );
            AddCustomerNotification(
                state,
                ticket,
                $"Yêu cầu [{ticket.TicketCode}] đã chuyển sang {toDepartment}",
                $"Bạn đã gửi tới {fromDepartment}, nhưng nội dung này do {toDepartment} phụ trách. Trưởng phòng {newHeadName} sẽ tiếp nhận, bạn không cần gửi lại. "
                    + $"Lần sau với nội dung tương tự, hãy chọn {toDepartment}.",
                "ticket-transferred"
            );

            await SaveStateAsync(state, CancellationToken.None);
            transferred = CloneTicket(ticket);

            AdminNotificationDto TransferNotification(
                int employeeId,
                int? departmentId,
                string departmentName,
                string actionKey,
                string title,
                string body
            ) =>
                new()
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
                    CreatedAtUtc = now,
                };
        }
        finally
        {
            StoreLock.Release();
        }

        await Task.WhenAll(
            SendTransferNoticeToHeadAsync(transferred, newHead, fromDepartment, currentEmployeeName, reason),
            SendTransferNoticeToCustomerAsync(transferred, fromDepartment, reason)
        );
        return CloneTicketWithViewer(transferred, roleInfo.Role, currentEmployeeId, roleInfo.DepartmentId);
    }

    private const string MovedAwayActionKey = "ticket-moved-away";

    /// <summary>A page left open after the ticket went to another department must not act on it any more.</summary>
    private static void EnsureStillInDepartment(SupportTicketDto? ticket, int employeeId, string role, int? departmentId)
    {
        if (ticket is not null && role == "DEPARTMENT_HEAD" && !CanEmployeeViewTicket(ticket, employeeId, role, departmentId))
            throw new ArgumentException("Yêu cầu này không còn thuộc phòng ban của bạn.");
    }
}
