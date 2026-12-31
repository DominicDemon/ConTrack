using System.Globalization;
using System.Net;
using ContractManagement.API.Domains.Email;

namespace ContractManagement.Infrastructure.Persistence.Master;

public sealed record LinkMail(
    long ReviewId,
    string Recipient,
    string CustomerName,
    string ContractName,
    string Token,
    DateTime ExpiresAt,
    string? Message,
    bool IsQuotation = false
);

public sealed class ReviewLinkMailer(
    IEmailTransport email,
    IConfiguration config,
    IHostEnvironment environment,
    ILogger<ReviewLinkMailer> logger
)
{
    /// <returns>False when the email could not be sent; the review stays open and the sale can resend.</returns>
    public async Task<bool> Send(LinkMail mail, string portalUrl, CancellationToken ct)
    {
        var url = $"{portalUrl.TrimEnd('/')}/review/{mail.Token}";
        var itemLabel = mail.IsQuotation ? "báo giá" : "hợp đồng";
        var itemTitle = mail.IsQuotation ? "Báo giá" : "Hợp đồng";
        var actionLabel = mail.IsQuotation ? "Xem báo giá" : "Xem hợp đồng";
        if (environment.IsDevelopment() && config.GetValue<bool>("CustomerPortal:ConsoleDelivery"))
            Console.WriteLine($"[DEV] Link xem {itemLabel} (review {mail.ReviewId}): {url}");
        // Vietnam has no daylight saving, so a fixed offset is exact.
        var expires = mail.ExpiresAt.AddHours(7).ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture) + " (giờ Việt Nam)";
        var note = string.IsNullOrWhiteSpace(mail.Message) ? "" : $"Lời nhắn: {mail.Message}\n\n";
        var accessInstructions = mail.IsQuotation
            ? "Bạn không cần đăng ký hoặc đăng nhập. Mở link để xem, góp ý, đồng ý hoặc từ chối báo giá."
            : "Khi mở link, nhập số điện thoại đã đăng ký với công ty để nhận mã xác nhận qua email này.";
        var text =
            $"Kính gửi {mail.CustomerName},\n\nBạn có {itemLabel} \"{mail.ContractName}\" cần xem và phản hồi.\n\n{note}Mở link: {url}\nLink hết hạn lúc {expires}. {accessInstructions}";
        string H(string value) => WebUtility.HtmlEncode(value);
        var html =
            $"<p>Kính gửi {H(mail.CustomerName)},</p><p>Bạn có {itemLabel} <strong>{H(mail.ContractName)}</strong> cần xem và phản hồi.</p>"
            + (note.Length == 0 ? "" : $"<p style=\"white-space:pre-wrap\">Lời nhắn: {H(mail.Message!)}</p>")
            + $"<p><a href=\"{H(url)}\">{actionLabel}</a></p><p>Link hết hạn lúc {H(expires)}. {H(accessInstructions)}</p>";
        try
        {
            await email.SendAsync(
                new(mail.Recipient, itemTitle + " cần bạn xem: " + mail.ContractName.ReplaceLineEndings(" "), text, html),
                ct
            );
            return true;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(e, "Review {ReviewId} link email failed.", mail.ReviewId);
            return false;
        }
    }
}
