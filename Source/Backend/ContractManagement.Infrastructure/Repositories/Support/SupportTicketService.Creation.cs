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

/// <summary>A customer creates a ticket.</summary>
public sealed partial class SupportTicketService
{
    public async Task<SupportTicketDto> CreateCustomerTicketAsync(
        int tenantId,
        string tenantCode,
        string tenantName,
        int employeeId,
        string senderName,
        CreateSupportTicketRequestDto request,
        CancellationToken cancellationToken = default
    )
    {
        // employeeId ở luồng khách là CUSTOMER.customer_id của người gửi; không có khách thì không ghi thay cho khách 1.
        if (employeeId <= 0)
            throw new ArgumentException("Thiếu khách hàng gửi yêu cầu hỗ trợ.");
        // Pictures are checked here, not only in the browser: real PNG/JPG/GIF/WEBP data, at most 3 of 5 MB.
        request.AttachmentUrls = UploadedImages.SupportImages(request.AttachmentUrls);
        var images = await StoreImagesAsync(request.AttachmentUrls, request.AttachmentNames);
        var imageRefs = new List<string>();
        var saved = false;
        SupportTicketDto createdTicket;
        Employee? head = null;
        await StoreLock.WaitAsync(cancellationToken);
        try
        {
            var state = await EnsureStateLoadedAsync(cancellationToken);

            var resolvedDeptId = ResolveDepartmentIdFromInput(request.DepartmentId, request.Department);
            var departmentDisplayName = GetDepartmentDisplayName(resolvedDeptId, request.Department);
            var resolvedServiceId = request.ServiceId;
            var resolvedServiceName = !string.IsNullOrWhiteSpace(request.ServiceName) ? request.ServiceName.Trim() : request.Module?.Trim();
            Department? dept = null;
            var ticketCode = $"TK-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";
            int ticketId;

            using (var scope = _scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<MasterDbContext>();
                if (string.IsNullOrWhiteSpace(tenantName) || string.IsNullOrWhiteSpace(tenantCode))
                {
                    var customer = await db
                        .Customers.AsNoTracking()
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
                    var svc = await db
                        .Services.AsNoTracking()
                        .FirstOrDefaultAsync(s => s.ServiceId == resolvedServiceId.Value, cancellationToken);
                    if (svc != null && !string.IsNullOrWhiteSpace(svc.ServiceName))
                    {
                        resolvedServiceName = svc.ServiceName;
                    }
                }
                else if (!resolvedServiceId.HasValue && !string.IsNullOrWhiteSpace(resolvedServiceName))
                {
                    var svc = await db
                        .Services.AsNoTracking()
                        .FirstOrDefaultAsync(s => s.ServiceName == resolvedServiceName, cancellationToken);
                    if (svc != null)
                    {
                        resolvedServiceId = svc.ServiceId;
                    }
                }

                dept = await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.DepartmentId == resolvedDeptId, cancellationToken);
                if (dept != null && !string.IsNullOrWhiteSpace(dept.DepartmentName))
                {
                    departmentDisplayName = dept.DepartmentName;
                }

                // NGHIỆP VỤ: Tìm đúng TRƯỞNG PHÒNG của phòng ban mà khách hàng gửi yêu cầu (KHÔNG gửi cho sysadmin hay phòng ban khác)
                head = await FindDepartmentHeadAsync(db, resolvedDeptId, cancellationToken);

                // The ticket, who receives it, its first message, picture and history are saved together or not at all.
                ticketId = await SaveTicketAsync(ticketCode, () =>
                    db.ExecuteInTransactionAsync(
                        async () =>
                        {
                            var now = DateTime.UtcNow;
                            var entity = new TicketSupport
                            {
                                CustomerId = employeeId,
                                TenantId = tenantId > 0 ? tenantId : 1,
                                ProductId = request.ProductId,
                                ServiceId = resolvedServiceId,
                                DepartmentId = resolvedDeptId,
                                TicketCode = ticketCode,
                                TicketTitle = request.ResolvedSubject,
                                TicketDescription = request.ResolvedDescription,
                                TicketPriority = NormalizePriority(request.ResolvedPriority),
                                TicketStatus = "Open",
                                CreatedAt = now,
                            };
                            db.TicketSupports.Add(entity);
                            await db.SaveChangesAsync(CancellationToken.None);

                            // Lưu vào TICKET_SUPPORT_EMPLOYEE với role = DEPARTMENT_HEAD (chỉ Trưởng phòng của phòng ban này)
                            if (head != null)
                            {
                                db.TicketSupportEmployees.Add(
                                    new TicketSupportEmployee
                                    {
                                        TicketSupportId = entity.TicketSupportId,
                                        EmployeeId = head.EmployeeId,
                                        TicketSupportEmployeeAssignmentRole = "DEPARTMENT_HEAD",
                                        TicketSupportEmployeeAssignedAt = now,
                                    }
                                );
                            }

                            var firstMessage = new TicketMessage
                            {
                                TicketSupportId = entity.TicketSupportId,
                                TicketMessageSenderCustomerId = employeeId,
                                TicketMessageContent = request.ResolvedDescription,
                                TicketMessageType = "INITIAL",
                                CreatedAt = now,
                            };
                            db.TicketMessages.Add(firstMessage);
                            AddHistory(
                                db,
                                entity.TicketSupportId,
                                (int?)head?.EmployeeId,
                                null,
                                null,
                                null,
                                "Open",
                                $"Khởi tạo phiếu hỗ trợ bởi {senderName} gửi tới {departmentDisplayName}."
                            );
                            await db.SaveChangesAsync(CancellationToken.None);

                            var attachments = images.ConvertAll(image => AttachmentOf(firstMessage.TicketMessageId, image));
                            db.TicketAttachments.AddRange(attachments);
                            await db.SaveChangesAsync(CancellationToken.None);
                            imageRefs = ImageRefs(attachments);
                            return (int)entity.TicketSupportId;
                        },
                        CancellationToken.None
                    )
                );
                saved = true;
                _logger.LogInformation(
                    "Đã lưu Ticket {TicketCode} cho phòng ban #{DeptId} ({DeptName}), Trưởng phòng nhận: {HeadName}.",
                    ticketCode,
                    resolvedDeptId,
                    departmentDisplayName,
                    head?.EmployeeDisplayName ?? "Chưa xác định"
                );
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
                AttachmentUrls = [.. imageRefs],
                AttachmentNames = request.AttachmentNames?.Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? [],
                Assignments =
                    head != null
                        ?
                        [
                            new TicketEmployeeAssignmentDto
                            {
                                TicketSupportEmployeeId = 1,
                                TicketSupportId = ticketId,
                                EmployeeId = (int)head.EmployeeId,
                                EmployeeName = head.EmployeeDisplayName ?? head.EmployeeUsername ?? "Trưởng phòng",
                                EmployeeEmail = head.EmployeeEmail,
                                AssignmentRole = "DEPARTMENT_HEAD",
                                AssignedAt = DateTime.UtcNow,
                            },
                        ]
                        : [],
                Messages =
                [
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
                        TicketMessageAttachmentUrl = imageRefs.FirstOrDefault(),
                        AttachmentUrls = [.. imageRefs],
                        AttachmentNames = request.AttachmentNames?.Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? [],
                        CreatedAt = DateTime.UtcNow,
                    },
                ],
            };

            state.Tickets.RemoveAll(t =>
                t.TicketSupportId == ticketId || string.Equals(t.TicketCode, ticketCode, StringComparison.OrdinalIgnoreCase)
            );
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
                CreatedAtUtc = DateTime.UtcNow,
            };
            state.AdminNotifications.Insert(0, notification);

            await SaveStateAsync(state, CancellationToken.None);
            createdTicket = ticket;
        }
        finally
        {
            StoreLock.Release();
            if (!saved)
                await RemoveImagesAsync(images);
        }

        // Gửi email thông báo cho Trưởng phòng của phòng ban tiếp nhận (ngoài lock để không nghẽn xử lý khác)
        await SendNewTicketNotificationAsync(createdTicket, senderName, head);
        return CloneTicketWithViewer(createdTicket, "CUSTOMER", employeeId, null);
    }
}
