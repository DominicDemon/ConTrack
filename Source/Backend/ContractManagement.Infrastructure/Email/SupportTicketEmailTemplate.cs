using System.Globalization;
using System.Net;
using ContractManagement.API.Domains.CustomerAccess;
using ContractManagement.API.Domains.Email;
using ContractManagement.Infrastructure.Branding;

namespace ContractManagement.API.Domains.Support;

public static class SupportTicketEmailTemplate
{
    public const string LogoContentId = CustomerOtpEmailTemplate.LogoContentId;

    public static EmailMessage BuildNewTicketEmail(
        string recipient,
        SupportTicketDto ticket,
        string senderDisplayName,
        string? attachmentSummary,
        string systemAdminTicketUrl
    )
    {
        var priorityLabel = GetPriorityLabel(ticket.TicketPriority);
        var subject =
            $"[{ApplicationBranding.Name} Support] Yêu cầu hỗ trợ mới #{ticket.TicketCode} ({priorityLabel}) - {ticket.TenantName}";
        var (vnTime, utcTime) = FormatTimestamps(ticket.CreatedAt);

        var textBody = $"""
            THÔNG BÁO YÊU CẦU HỖ TRỢ KHÁCH HÀNG MỚI
            Hệ thống Quản lý & Số hóa Hợp đồng Điện tử {ApplicationBranding.Name}

            Xin chào Người xử lý hỗ trợ,

            Hệ thống vừa tiếp nhận một yêu cầu hỗ trợ mới từ khách hàng/tổ chức Tenant:

            - Mã Ticket: {ticket.TicketCode}
            - Tổ chức / Khách hàng: {ticket.TenantName} ({ticket.TenantCode})
            - Người gửi: {senderDisplayName}
            - Phòng ban tiếp nhận: {ticket.Department}
            - Phân hệ: {ticket.Module ?? "Chung"}
            - Mức độ ưu tiên: {priorityLabel}
            - Thời gian gửi: {vnTime} GMT+7 ({utcTime} UTC)
            - Tiêu đề: {ticket.TicketSubject}
            {(string.IsNullOrWhiteSpace(attachmentSummary) ? "" : $"- Tệp đính kèm: {attachmentSummary}\n")}
            Nội dung chi tiết:
            {ticket.TicketDescription}

            Vui lòng truy cập trang Quản trị Hỗ trợ & Ticket để tiếp nhận và phản hồi khách hàng:
            {systemAdminTicketUrl}

            Trân trọng,
            Hệ thống Thông báo Tự động {ApplicationBranding.Name}
            """;

        var htmlBody = BuildHtmlLayout(
            subject: subject,
            bannerTitle: "YÊU CẦU HỖ TRỢ KHÁCH HÀNG MỚI",
            bannerSubtitle: $"Mã Ticket: #{ticket.TicketCode} • Mức độ ưu tiên: {priorityLabel}",
            greetingHtml: $"Xin chào <strong>Người xử lý hỗ trợ ({ApplicationBranding.HtmlName} Admin)</strong>,",
            introHtml: "Hệ thống vừa ghi nhận thông tin yêu cầu hỗ trợ từ khách hàng cần bạn kiểm tra và phân công xử lý:",
            ticket: ticket,
            senderDisplayName: senderDisplayName,
            messageTitle: "Nội dung mô tả sự cố / yêu cầu hỗ trợ",
            messageContent: ticket.TicketDescription,
            attachmentSummary: attachmentSummary,
            vnTime: vnTime,
            utcTime: utcTime,
            ctaText: "Mở Bàn Làm Việc Xử Lý Ticket",
            ctaUrl: systemAdminTicketUrl,
            footerNote: $"Email này được gửi tự động từ hệ thống <strong>{ApplicationBranding.HtmlName}</strong> khi khách hàng gửi yêu cầu hỗ trợ."
        );

        return new EmailMessage(recipient, subject, textBody, htmlBody, LogoContentId);
    }

    public static EmailMessage BuildStaffAssignmentEmail(
        string recipient,
        SupportTicketDto ticket,
        string staffDisplayName,
        string headName,
        string? note,
        string systemAdminTicketUrl
    )
    {
        var priorityLabel = GetPriorityLabel(ticket.TicketPriority);
        var subject = $"[{ApplicationBranding.Name} Support] Bạn được phân công xử lý Ticket {ticket.TicketCode} ({priorityLabel})";
        var (vnTime, utcTime) = FormatTimestamps(DateTime.UtcNow);
        var safeNote = string.IsNullOrWhiteSpace(note) ? "Vui lòng tiếp nhận và xử lý yêu cầu hỗ trợ của khách hàng." : note.Trim();
        var customerLabel = string.IsNullOrWhiteSpace(ticket.TenantName)
            ? (ticket.CreatedByName ?? "Khách hàng")
            : $"{ticket.CreatedByName} ({ticket.TenantName})";

        var textBody = $"""
            THÔNG BÁO PHÂN CÔNG XỬ LÝ YÊU CẦU HỖ TRỢ
            Hệ thống Quản lý & Số hóa Hợp đồng Điện tử {ApplicationBranding.Name}

            Xin chào {staffDisplayName},

            {headName} vừa phân công bạn xử lý Ticket hỗ trợ #{ticket.TicketCode}:

            - Mã Ticket: {ticket.TicketCode}
            - Tiêu đề: {ticket.TicketSubject}
            - Khách hàng: {customerLabel}
            - Phòng ban: {ticket.Department}
            - Mức độ ưu tiên: {priorityLabel}
            - Thời gian phân công: {vnTime} GMT+7 ({utcTime} UTC)

            Nội dung chỉ đạo / Ghi chú:
            {safeNote}

            Vui lòng truy cập trang Quản trị Hỗ trợ để tiếp nhận và xử lý:
            {systemAdminTicketUrl}

            Trân trọng,
            Hệ thống Thông báo Tự động {ApplicationBranding.Name}
            """;

        var htmlBody = BuildHtmlLayout(
            subject: subject,
            bannerTitle: "PHÂN CÔNG XỬ LÝ TICKET HỖ TRỢ",
            bannerSubtitle: $"Mã Ticket: #{ticket.TicketCode} • Mức độ ưu tiên: {priorityLabel}",
            greetingHtml: $"Xin chào <strong>{WebUtility.HtmlEncode(staffDisplayName)}</strong>,",
            introHtml: $"<strong>{WebUtility.HtmlEncode(headName)}</strong> đã phân công bạn tiếp nhận và xử lý yêu cầu hỗ trợ sau:",
            ticket: ticket,
            senderDisplayName: customerLabel,
            messageTitle: "Nội dung chỉ đạo",
            messageContent: safeNote,
            attachmentSummary: null,
            vnTime: vnTime,
            utcTime: utcTime,
            ctaText: "Mở Ticket Được Phân Công",
            ctaUrl: systemAdminTicketUrl,
            footerNote: $"Email này được gửi tự động từ hệ thống <strong>{ApplicationBranding.HtmlName}</strong> khi bạn được phân công xử lý ticket."
        );

        return new EmailMessage(recipient, subject, textBody, htmlBody, LogoContentId);
    }

    public static EmailMessage BuildResolutionNoticeEmail(
        string recipient,
        SupportTicketDto ticket,
        string resolutionNotice,
        string senderName,
        string customerPortalTicketUrl,
        bool isClosed
    )
    {
        var subject = isClosed
            ? $"[{ApplicationBranding.Name} Support] Yêu cầu hỗ trợ {ticket.TicketCode} đã có kết quả xử lý"
            : $"[{ApplicationBranding.Name} Support] Cập nhật mới cho yêu cầu hỗ trợ {ticket.TicketCode}";
        var (vnTime, utcTime) = FormatTimestamps(DateTime.UtcNow);
        var customerName = string.IsNullOrWhiteSpace(ticket.CreatedByName) ? "Quý khách" : ticket.CreatedByName!;

        var textBody = $"""
            THÔNG BÁO KẾT QUẢ XỬ LÝ YÊU CẦU HỖ TRỢ
            Hệ thống Quản lý & Số hóa Hợp đồng Điện tử {ApplicationBranding.Name}

            Xin chào {customerName},

            {(
                isClosed
                    ? "Yêu cầu hỗ trợ của bạn đã được xử lý và gửi kết quả:"
                    : "Bộ phận phụ trách vừa cập nhật phản hồi/kết quả cho yêu cầu hỗ trợ của bạn:"
            )}

            - Mã Ticket: {ticket.TicketCode}
            - Tiêu đề: {ticket.TicketSubject}
            - Phòng ban xử lý: {ticket.Department}
            - Người phản hồi: {senderName}
            - Thời gian cập nhật: {vnTime} GMT+7 ({utcTime} UTC)

            Nội dung kết quả / phản hồi:
            {resolutionNotice}

            Vui lòng đăng nhập Cổng khách hàng {ApplicationBranding.Name} để xem chi tiết:
            {customerPortalTicketUrl}

            Trân trọng,
            Bộ phận Hỗ trợ Khách hàng {ApplicationBranding.Name}
            """;

        var htmlBody = BuildHtmlLayout(
            subject: subject,
            bannerTitle: isClosed ? "KẾT QUẢ XỬ LÝ YÊU CẦU HỖ TRỢ" : "PHẢN HỒI YÊU CẦU HỖ TRỢ",
            bannerSubtitle: $"Mã Ticket: #{ticket.TicketCode} • {ticket.Department}",
            greetingHtml: $"Xin chào <strong>{WebUtility.HtmlEncode(customerName)}</strong>,",
            introHtml: isClosed
                ? $"<strong>{WebUtility.HtmlEncode(senderName)}</strong> ({WebUtility.HtmlEncode(ticket.Department)}) đã hoàn tất xử lý và gửi kết quả cho yêu cầu hỗ trợ của bạn:"
                : $"<strong>{WebUtility.HtmlEncode(senderName)}</strong> ({WebUtility.HtmlEncode(ticket.Department)}) vừa cập nhật phản hồi mới cho yêu cầu hỗ trợ của bạn:",
            ticket: ticket,
            senderDisplayName: customerName,
            messageTitle: isClosed ? "Kết quả xử lý từ bộ phận phụ trách" : "Nội dung phản hồi",
            messageContent: resolutionNotice,
            attachmentSummary: null,
            vnTime: vnTime,
            utcTime: utcTime,
            ctaText: "Xem Chi Tiết Trên Cổng Khách Hàng",
            ctaUrl: customerPortalTicketUrl,
            footerNote: $"Email này được gửi tự động từ hệ thống <strong>{ApplicationBranding.HtmlName}</strong> khi bộ phận phụ trách phản hồi yêu cầu hỗ trợ của bạn.",
            accentBg: "#ecfdf5",
            accentBorder: "#10b981",
            accentTitle: "#065f46"
        );

        return new EmailMessage(recipient, subject, textBody, htmlBody, LogoContentId);
    }

    /// <summary>To the head of the department a wrongly addressed ticket was passed to.</summary>
    public static EmailMessage BuildTransferToHeadEmail(
        string recipient,
        SupportTicketDto ticket,
        string fromDepartment,
        string fromHeadName,
        string reason,
        string systemAdminTicketUrl
    )
    {
        var subject = $"[{ApplicationBranding.Name} Support] Ticket {ticket.TicketCode} được chuyển tới {ticket.Department}";
        var (vnTime, utcTime) = FormatTimestamps(DateTime.UtcNow);
        var headName = string.IsNullOrWhiteSpace(ticket.DepartmentHeadName) ? "Trưởng phòng" : ticket.DepartmentHeadName!;
        var customerLabel = ticket.CreatedByName ?? ticket.TenantName;
        var message = $"Lý do chuyển: {reason}\n\nNội dung khách hàng gửi:\n{ticket.TicketDescription}";

        var textBody = $"""
            YÊU CẦU HỖ TRỢ ĐƯỢC CHUYỂN TỚI PHÒNG BAN CỦA BẠN

            Xin chào {headName},

            {fromHeadName} ({fromDepartment}) đã chuyển yêu cầu hỗ trợ sau tới {ticket.Department}:

            - Mã Ticket: {ticket.TicketCode}
            - Tiêu đề: {ticket.TicketSubject}
            - Khách hàng: {customerLabel}
            - Mức độ ưu tiên: {GetPriorityLabel(ticket.TicketPriority)}
            - Thời gian chuyển: {vnTime} GMT+7 ({utcTime} UTC)

            {message}

            Vui lòng mở yêu cầu để phân công xử lý:
            {systemAdminTicketUrl}

            Trân trọng,
            Hệ thống Thông báo Tự động {ApplicationBranding.Name}
            """;

        var htmlBody = BuildHtmlLayout(
            subject: subject,
            bannerTitle: "YÊU CẦU ĐƯỢC CHUYỂN PHÒNG BAN",
            bannerSubtitle: $"Mã Ticket: #{ticket.TicketCode} • {fromDepartment} → {ticket.Department}",
            greetingHtml: $"Xin chào <strong>{WebUtility.HtmlEncode(headName)}</strong>,",
            introHtml: $"<strong>{WebUtility.HtmlEncode(fromHeadName)}</strong> ({WebUtility.HtmlEncode(fromDepartment)}) đã chuyển yêu cầu hỗ trợ sau tới phòng ban của bạn. Vui lòng phân công xử lý:",
            ticket: ticket,
            senderDisplayName: customerLabel,
            messageTitle: "Lý do chuyển và nội dung yêu cầu",
            messageContent: message,
            attachmentSummary: null,
            vnTime: vnTime,
            utcTime: utcTime,
            ctaText: "Mở Ticket Để Phân Công",
            ctaUrl: systemAdminTicketUrl,
            footerNote: $"Email này được gửi tự động từ hệ thống <strong>{ApplicationBranding.HtmlName}</strong> khi một yêu cầu hỗ trợ được chuyển phòng ban."
        );

        return new EmailMessage(recipient, subject, textBody, htmlBody, LogoContentId);
    }

    /// <summary>To the customer: where the ticket went, who has it now, and which department to choose next time.</summary>
    public static EmailMessage BuildTransferToCustomerEmail(
        string recipient,
        SupportTicketDto ticket,
        string fromDepartment,
        string reason,
        string customerPortalTicketUrl
    )
    {
        var subject = $"[{ApplicationBranding.Name} Support] Yêu cầu hỗ trợ {ticket.TicketCode} đã được chuyển sang {ticket.Department}";
        var (vnTime, utcTime) = FormatTimestamps(DateTime.UtcNow);
        var customerName = string.IsNullOrWhiteSpace(ticket.CreatedByName) ? "Quý khách" : ticket.CreatedByName!;
        var receiver = string.IsNullOrWhiteSpace(ticket.DepartmentHeadName)
            ? ticket.Department
            : $"Trưởng phòng {ticket.DepartmentHeadName} ({ticket.Department})";
        var message =
            $"Phòng ban bạn đã chọn: {fromDepartment}\nPhòng ban phụ trách: {ticket.Department}\nNgười tiếp nhận: {receiver}\nLý do chuyển: {reason}"
            + $"\n\nBạn không cần gửi lại yêu cầu. Lần sau với nội dung tương tự, vui lòng chọn {ticket.Department} để được xử lý nhanh hơn.";

        var textBody = $"""
            YÊU CẦU HỖ TRỢ ĐÃ ĐƯỢC CHUYỂN PHÒNG BAN

            Xin chào {customerName},

            Yêu cầu hỗ trợ {ticket.TicketCode} ({ticket.TicketSubject}) của bạn được gửi tới {fromDepartment}, nhưng nội dung này do {ticket.Department} phụ trách nên chúng tôi đã chuyển giúp bạn.

            {message}

            Xem chi tiết trên Cổng khách hàng {ApplicationBranding.Name}:
            {customerPortalTicketUrl}

            Trân trọng,
            Bộ phận Hỗ trợ Khách hàng {ApplicationBranding.Name}
            """;

        var htmlBody = BuildHtmlLayout(
            subject: subject,
            bannerTitle: "YÊU CẦU ĐÃ ĐƯỢC CHUYỂN PHÒNG BAN",
            bannerSubtitle: $"Mã Ticket: #{ticket.TicketCode} • {ticket.Department}",
            greetingHtml: $"Xin chào <strong>{WebUtility.HtmlEncode(customerName)}</strong>,",
            introHtml: $"Yêu cầu của bạn được gửi tới <strong>{WebUtility.HtmlEncode(fromDepartment)}</strong>, nhưng nội dung này do <strong>{WebUtility.HtmlEncode(ticket.Department)}</strong> phụ trách nên chúng tôi đã chuyển giúp bạn:",
            ticket: ticket,
            senderDisplayName: customerName,
            messageTitle: "Thông tin chuyển phòng ban",
            messageContent: message,
            attachmentSummary: null,
            vnTime: vnTime,
            utcTime: utcTime,
            ctaText: "Xem Chi Tiết Trên Cổng Khách Hàng",
            ctaUrl: customerPortalTicketUrl,
            footerNote: $"Email này được gửi tự động từ hệ thống <strong>{ApplicationBranding.HtmlName}</strong> khi yêu cầu hỗ trợ của bạn được chuyển phòng ban."
        );

        return new EmailMessage(recipient, subject, textBody, htmlBody, LogoContentId);
    }

    private static string BuildHtmlLayout(
        string subject,
        string bannerTitle,
        string bannerSubtitle,
        string greetingHtml,
        string introHtml,
        SupportTicketDto ticket,
        string senderDisplayName,
        string messageTitle,
        string messageContent,
        string? attachmentSummary,
        string vnTime,
        string utcTime,
        string ctaText,
        string ctaUrl,
        string footerNote,
        string accentBg = "#fffbeb",
        string accentBorder = "#f59e0b",
        string accentTitle = "#92400e"
    )
    {
        var year = DateTime.UtcNow.Year;
        var priorityLabel = GetPriorityLabel(ticket.TicketPriority);
        var (priorityBg, priorityColor, priorityBorder) = GetPriorityColors(ticket.TicketPriority);

        var safeSubject = WebUtility.HtmlEncode(subject);
        var safeBannerTitle = WebUtility.HtmlEncode(bannerTitle);
        var safeBannerSubtitle = WebUtility.HtmlEncode(bannerSubtitle);
        var safeTicketCode = WebUtility.HtmlEncode(ticket.TicketCode);
        var safeTicketSubject = WebUtility.HtmlEncode(ticket.TicketSubject);
        var safeTenantName = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(ticket.TenantName) ? senderDisplayName : ticket.TenantName);
        var safeTenantCode = WebUtility.HtmlEncode(ticket.TenantCode);
        var safeSender = WebUtility.HtmlEncode(senderDisplayName);
        var safeDepartment = WebUtility.HtmlEncode(ticket.Department);
        var safeModule = WebUtility.HtmlEncode(ticket.Module ?? "Hỗ trợ chung");
        var safeMessageTitle = WebUtility.HtmlEncode(messageTitle);
        var safeMessageContent = WebUtility.HtmlEncode(messageContent).Replace("\n", "<br>");
        var safeAttachment = string.IsNullOrWhiteSpace(attachmentSummary) ? null : WebUtility.HtmlEncode(attachmentSummary);
        var safeUrl = WebUtility.HtmlEncode(ctaUrl);
        var safeCtaText = WebUtility.HtmlEncode(ctaText);
        var tenantCodeHtml = string.IsNullOrWhiteSpace(safeTenantCode)
            ? string.Empty
            : $" <span style=\"font-family: monospace; color: #64748b;\">({safeTenantCode})</span>";

        var attachmentHtml = safeAttachment is null
            ? string.Empty
            : $$"""
                <tr>
                  <td style="padding: 8px 0; font-size: 13px; color: #64748b; width: 150px;">Tệp đính kèm:</td>
                  <td style="padding: 8px 0; font-size: 13px; color: #2563eb; font-weight: 600;">📎 {{safeAttachment}}</td>
                </tr>
                """;

        return $$"""
            <!DOCTYPE html>
            <html lang="vi">
            <head>
              <meta charset="UTF-8">
              <meta name="viewport" content="width=device-width, initial-scale=1.0">
              <title>{{safeSubject}}</title>
            </head>
            <body style="margin: 0; padding: 0; background-color: #f1f5f9; font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif;">
              <table role="presentation" border="0" cellpadding="0" cellspacing="0" width="100%" style="background-color: #f1f5f9; padding: 32px 12px;">
                <tr>
                  <td align="center">
                    <table role="presentation" border="0" cellpadding="0" cellspacing="0" width="100%" style="max-width: 600px; background-color: #ffffff; border-radius: 16px; overflow: hidden; box-shadow: 0 4px 6px -1px rgba(0, 0, 0, 0.05); border: 1px solid #e2e8f0;">
                      
                      <!-- Header Banner -->
                      <tr>
                        <td style="background: linear-gradient(135deg, #0f172a 0%, #1e3a8a 100%); padding: 32px 28px; text-align: center;">
                          <img src="cid:{{LogoContentId}}" width="64" height="64" alt="{{ApplicationBranding.HtmlName}}" style="display: inline-block; width: 64px; height: 64px; object-fit: contain; margin-bottom: 12px; border: 0;">
                          <h1 style="margin: 0; font-size: 19px; font-weight: 700; color: #ffffff; letter-spacing: 0.5px; text-transform: uppercase;">
                            {{safeBannerTitle}}
                          </h1>
                          <p style="margin: 8px 0 0 0; font-size: 13px; color: #93c5fd; font-weight: 500;">
                            {{safeBannerSubtitle}}
                          </p>
                        </td>
                      </tr>

                      <!-- Main Content -->
                      <tr>
                        <td style="padding: 32px 28px 24px 28px;">
                          <p style="margin: 0 0 16px 0; font-size: 14px; line-height: 1.6; color: #334155;">
                            {{greetingHtml}}
                          </p>
                          <p style="margin: 0 0 20px 0; font-size: 14px; line-height: 1.6; color: #475569;">
                            {{introHtml}}
                          </p>

                          <!-- Ticket Metadata Box -->
                          <div style="background-color: #f8fafc; border: 1px solid #e2e8f0; border-radius: 12px; padding: 18px 20px; margin-bottom: 20px;">
                            <div style="font-size: 15px; font-weight: 700; color: #0f172a; margin-bottom: 12px; padding-bottom: 10px; border-bottom: 1px solid #e2e8f0;">
                              {{safeTicketSubject}}
                            </div>
                            <table role="presentation" border="0" cellpadding="0" cellspacing="0" width="100%">
                              <tr>
                                <td style="padding: 6px 0; font-size: 13px; color: #64748b; width: 150px;">Mã Ticket:</td>
                                <td style="padding: 6px 0; font-size: 13px; color: #1d4ed8; font-family: monospace; font-weight: 700;">{{safeTicketCode}}</td>
                              </tr>
                              <tr>
                                <td style="padding: 6px 0; font-size: 13px; color: #64748b;">Khách hàng:</td>
                                <td style="padding: 6px 0; font-size: 13px; color: #0f172a; font-weight: 600;">{{safeTenantName}}{{tenantCodeHtml}}</td>
                              </tr>
                              <tr>
                                <td style="padding: 6px 0; font-size: 13px; color: #64748b;">Người liên hệ:</td>
                                <td style="padding: 6px 0; font-size: 13px; color: #0f172a;">{{safeSender}}</td>
                              </tr>
                              <tr>
                                <td style="padding: 6px 0; font-size: 13px; color: #64748b;">Phòng ban tiếp nhận:</td>
                                <td style="padding: 6px 0; font-size: 13px; color: #0f172a; font-weight: 600;">{{safeDepartment}}</td>
                              </tr>
                              <tr>
                                <td style="padding: 6px 0; font-size: 13px; color: #64748b;">Phân hệ phần mềm:</td>
                                <td style="padding: 6px 0; font-size: 13px; color: #0f172a;">{{safeModule}}</td>
                              </tr>
                              <tr>
                                <td style="padding: 6px 0; font-size: 13px; color: #64748b;">Mức độ ưu tiên:</td>
                                <td style="padding: 6px 0; font-size: 13px;">
                                  <span style="display: inline-block; padding: 3px 10px; border-radius: 999px; font-size: 12px; font-weight: 700; background-color: {{priorityBg}}; color: {{priorityColor}}; border: 1px solid {{priorityBorder}};">
                                    {{priorityLabel}}
                                  </span>
                                </td>
                              </tr>
                              <tr>
                                <td style="padding: 6px 0; font-size: 13px; color: #64748b;">Thời gian ghi nhận:</td>
                                <td style="padding: 6px 0; font-size: 13px; color: #0f172a;">{{vnTime}} (GMT+7) <span style="color: #94a3b8; font-size: 11px;">/ {{utcTime}} UTC</span></td>
                              </tr>
                              {{attachmentHtml}}
                            </table>
                          </div>

                          <!-- Message Content Box -->
                          <div style="background-color: {{accentBg}}; border-left: 4px solid {{accentBorder}}; border-radius: 8px; padding: 16px 18px; margin-bottom: 24px;">
                            <div style="font-size: 12px; font-weight: 700; color: {{accentTitle}}; text-transform: uppercase; letter-spacing: 0.5px; margin-bottom: 8px;">
                              {{safeMessageTitle}}:
                            </div>
                            <div style="font-size: 14px; color: #1e293b; line-height: 1.6;">
                              {{safeMessageContent}}
                            </div>
                          </div>

                          <!-- CTA Button -->
                          <div style="text-align: center; margin: 28px 0 18px 0;">
                            <a href="{{safeUrl}}" target="_blank" style="display: inline-block; padding: 14px 32px; background: linear-gradient(135deg, #1e3a8a 0%, #2563eb 100%); color: #ffffff; font-size: 14px; font-weight: 600; text-decoration: none; border-radius: 8px;">
                              {{safeCtaText}}
                            </a>
                          </div>

                          <p style="margin: 24px 0 0 0; font-size: 13px; line-height: 1.6; color: #64748b;">
                            Trân trọng,<br>
                            <strong style="color: #1e293b;">Hệ thống Thông báo Hỗ trợ {{ApplicationBranding.HtmlName}}</strong>
                          </p>
                        </td>
                      </tr>

                      <!-- Footer -->
                      <tr>
                        <td style="background-color: #f8fafc; padding: 18px 28px; text-align: center; border-top: 1px solid #e2e8f0;">
                          <p style="margin: 0; font-size: 12px; color: #64748b;">
                            {{footerNote}}
                          </p>
                          <p style="margin: 6px 0 0 0; font-size: 11px; color: #94a3b8;">
                            &copy; {{year}} DTC.,Ltd. All rights reserved.
                          </p>
                        </td>
                      </tr>

                    </table>
                  </td>
                </tr>
              </table>
            </body>
            </html>
            """;
    }

    public static string GetPriorityLabel(string? priority) =>
        (priority ?? "Medium").ToLowerInvariant() switch
        {
            "urgent" => "Khẩn cấp",
            "high" => "Cao",
            "low" => "Thấp",
            _ => "Bình thường",
        };

    private static (string bg, string text, string border) GetPriorityColors(string? priority) =>
        (priority ?? "Medium").ToLowerInvariant() switch
        {
            "urgent" => ("#fef2f2", "#be123c", "#fecdd3"),
            "high" => ("#fffbeb", "#b45309", "#fde68a"),
            "low" => ("#f1f5f9", "#475569", "#cbd5e1"),
            _ => ("#eff6ff", "#1d4ed8", "#bfdbfe"),
        };

    private static (string vnTime, string utcTime) FormatTimestamps(DateTime time)
    {
        var utcTime = time.Kind == DateTimeKind.Utc ? time : time.ToUniversalTime();
        var vnTime = utcTime.AddHours(7).ToString("HH:mm:ss dd/MM/yyyy", CultureInfo.InvariantCulture);
        var utcTimeStr = utcTime.ToString("HH:mm:ss dd/MM/yyyy", CultureInfo.InvariantCulture);
        return (vnTime, utcTimeStr);
    }
}
