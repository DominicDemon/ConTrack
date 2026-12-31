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

/// <summary>The emails about a ticket.</summary>
public sealed partial class SupportTicketService
{
    private async Task SendNewTicketNotificationAsync(SupportTicketDto ticket, string senderName, Employee? head)
    {
        try
        {
            var headEmail = head?.EmployeeEmail;
            var fallbackEmail = _configuration["SupportTicket:HandlerEmail"];
            // Ưu tiên gửi tới email thực của Trưởng phòng; nếu là email mẫu @contrack.vn hoặc thiếu, fallback về HandlerEmail để luôn gửi mail thành công
            var recipient =
                (
                    headEmail != null
                    && SmtpEmailOptions.IsEmailAddress(headEmail)
                    && !headEmail.EndsWith("@contrack.vn", StringComparison.OrdinalIgnoreCase)
                )
                    ? headEmail
                    : (SmtpEmailOptions.IsEmailAddress(headEmail) ? headEmail : fallbackEmail);

            if (!SmtpEmailOptions.IsEmailAddress(recipient))
            {
                _logger.LogWarning(
                    "Bỏ qua gửi email ticket mới {Code}: Trưởng phòng (#{HeadId}) chưa có email hợp lệ.",
                    ticket.TicketCode,
                    head?.EmployeeId
                );
                return;
            }

            var attachmentSummary = ticket.AttachmentNames.Count > 0 ? string.Join(", ", ticket.AttachmentNames) : "Không có tệp đính kèm";
            var systemAdminUrl = BuildSystemAdminTicketUrl(ticket.TicketSupportId);
            var emailMsg = SupportTicketEmailTemplate.BuildNewTicketEmail(
                recipient!,
                ticket,
                senderName,
                attachmentSummary,
                systemAdminUrl
            );

            await _emailTransport.SendAsync(emailMsg, CancellationToken.None);
            _logger.LogInformation(
                "Đã gửi email thông báo ticket mới {Code} tới Trưởng phòng ({Recipient}).",
                ticket.TicketCode,
                recipient
            );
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
            var recipient =
                (
                    staffEmail != null
                    && SmtpEmailOptions.IsEmailAddress(staffEmail)
                    && !staffEmail.EndsWith("@contrack.vn", StringComparison.OrdinalIgnoreCase)
                )
                    ? staffEmail
                    : (SmtpEmailOptions.IsEmailAddress(staffEmail) ? staffEmail : fallbackEmail);

            if (!SmtpEmailOptions.IsEmailAddress(recipient))
            {
                _logger.LogWarning(
                    "Bỏ qua gửi email phân công ticket {Code}: Nhân viên #{EmpId} chưa có email hợp lệ.",
                    ticket.TicketCode,
                    staff.EmployeeId
                );
                return;
            }

            var systemAdminUrl = BuildSystemAdminTicketUrl(ticket.TicketSupportId);
            var emailMsg = SupportTicketEmailTemplate.BuildStaffAssignmentEmail(
                recipient!,
                ticket,
                staff.EmployeeDisplayName ?? staff.EmployeeUsername ?? "Nhân viên",
                headName,
                note,
                systemAdminUrl
            );

            await _emailTransport.SendAsync(emailMsg, CancellationToken.None);
            _logger.LogInformation(
                "Đã gửi email phân công ticket {Code} tới nhân viên #{EmpId} ({Recipient}).",
                ticket.TicketCode,
                staff.EmployeeId,
                recipient
            );
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Không thể gửi email phân công ticket {Code} cho nhân viên {EmpId}.",
                ticket.TicketCode,
                staff.EmployeeId
            );
        }
    }

    private async Task SendTransferNoticeToHeadAsync(
        SupportTicketDto ticket,
        Employee head,
        string fromDepartment,
        string fromHeadName,
        string reason
    )
    {
        try
        {
            var recipient = SmtpEmailOptions.IsEmailAddress(head.EmployeeEmail)
                ? head.EmployeeEmail
                : _configuration["SupportTicket:HandlerEmail"];
            if (!SmtpEmailOptions.IsEmailAddress(recipient))
            {
                _logger.LogWarning(
                    "Bỏ qua email chuyển phòng ban ticket {Code}: Trưởng phòng #{HeadId} chưa có email hợp lệ.",
                    ticket.TicketCode,
                    head.EmployeeId
                );
                return;
            }

            await _emailTransport.SendAsync(
                SupportTicketEmailTemplate.BuildTransferToHeadEmail(
                    recipient!,
                    ticket,
                    fromDepartment,
                    fromHeadName,
                    reason,
                    BuildSystemAdminTicketUrl(ticket.TicketSupportId)
                ),
                CancellationToken.None
            );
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

            await _emailTransport.SendAsync(
                SupportTicketEmailTemplate.BuildTransferToCustomerEmail(
                    recipient!,
                    ticket,
                    fromDepartment,
                    reason,
                    BuildCustomerPortalTicketUrl(ticket.TicketSupportId)
                ),
                CancellationToken.None
            );
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể gửi email chuyển phòng ban ticket {Code} cho khách hàng.", ticket.TicketCode);
        }
    }

    private async Task SendResolutionNoticeToCustomerAsync(
        SupportTicketDto ticket,
        string resolutionNotice,
        string senderName,
        bool isClosed
    )
    {
        var targetCustomerId = ticket.CustomerId ?? ticket.CreatedByEmployeeId;
        try
        {
            var recipient = await ResolveCustomerRecipientAsync(ticket);

            if (!SmtpEmailOptions.IsEmailAddress(recipient))
            {
                _logger.LogWarning(
                    "Bỏ qua gửi email kết quả ticket {Code} cho khách hàng #{CustomerId}: chưa có email hợp lệ.",
                    ticket.TicketCode,
                    targetCustomerId
                );
                return;
            }

            var portalUrl = BuildCustomerPortalTicketUrl(ticket.TicketSupportId);
            var emailMsg = SupportTicketEmailTemplate.BuildResolutionNoticeEmail(
                recipient!,
                ticket,
                resolutionNotice,
                senderName,
                portalUrl,
                isClosed
            );
            await _emailTransport.SendAsync(emailMsg, CancellationToken.None);
            _logger.LogInformation(
                "Đã gửi email kết quả/phản hồi ticket {Code} tới khách hàng ({Recipient}).",
                ticket.TicketCode,
                recipient
            );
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
                customerEmail = await db
                    .Customers.AsNoTracking()
                    .Where(c => c.CustomerId == customerId)
                    .Select(c => c.CustomerEmail)
                    .FirstOrDefaultAsync();
            }
        }

        var fallbackEmail = _configuration["SupportTicket:CustomerNotificationEmail"] ?? _configuration["SupportTicket:HandlerEmail"];

        var recipient = customerEmail;
        if (
            string.IsNullOrWhiteSpace(recipient)
            || !SmtpEmailOptions.IsEmailAddress(recipient)
            || recipient.EndsWith("@abc-corp.vn", StringComparison.OrdinalIgnoreCase)
            || recipient.EndsWith("@minhphat-group.vn", StringComparison.OrdinalIgnoreCase)
            || recipient.EndsWith("@vietstar.vn", StringComparison.OrdinalIgnoreCase)
            || recipient.EndsWith("@contrack.vn", StringComparison.OrdinalIgnoreCase)
        )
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
