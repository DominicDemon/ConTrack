using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ContractManagement.Domain.Internal;

public static class ContractDocumentStatus
{
    public const int Draft = 0,
        Negotiating = 1,
        PendingApproval = 2,
        PendingSignature = 3,
        Signed = 4,
        Completed = 5,
        Cancelled = 6,
        Rejected = 7;
}

public static class ContractReviewStatus
{
    public const string Sent = "SENT",
        Viewed = "VIEWED",
        Approved = "APPROVED",
        ChangesRequested = "CHANGES_REQUESTED",
        Rejected = "REJECTED",
        Revoked = "REVOKED",
        Superseded = "SUPERSEDED";
    public const string Negotiate = "NEGOTIATE",
        Close = "CLOSE";

    public static bool IsOpen(string? status) => status is Sent or Viewed;
}

/// <summary>Transition table 5.3 of CONTRACT-REVIEW-FLOW. Each check returns null when allowed, otherwise a Vietnamese reason.</summary>
public static class ContractReviewPolicy
{
    public static bool CanEdit(int documentStatus, bool versionLocked) =>
        documentStatus is ContractDocumentStatus.Draft or ContractDocumentStatus.Negotiating && !versionLocked;

    public static string? CanSend(int documentStatus, string? latestReviewStatus, bool versionLocked, int missingCount)
    {
        if (documentStatus == ContractDocumentStatus.Negotiating && ContractReviewStatus.IsOpen(latestReviewStatus))
            return "Hợp đồng đang chờ khách phản hồi.";
        if (documentStatus is not (ContractDocumentStatus.Draft or ContractDocumentStatus.Negotiating))
            return "Trạng thái hồ sơ không cho phép gửi khách.";
        if (versionLocked)
            return "Phiên bản hiện tại đã gửi khách. Tạo phiên bản mới để sửa và gửi lại.";
        if (missingCount > 0)
            return "Còn thiếu thông tin bắt buộc.";
        return null;
    }

    public static string? CanRespond(string reviewStatus) =>
        ContractReviewStatus.IsOpen(reviewStatus) ? null : "Lần gửi này đã được phản hồi hoặc không còn hiệu lực.";

    /// <summary>Contract sections a customer can comment on besides a term; a comment with neither is a general comment.</summary>
    public static readonly IReadOnlyDictionary<string, string> CommentSections = new Dictionary<string, string>
    {
        ["PARTIES"] = "Thông tin các bên",
        ["DATES"] = "Thời hạn hợp đồng",
        ["ITEMS"] = "Hạng mục và giá trị",
        ["PAYMENT"] = "Lịch thanh toán",
    };

    /// <param name="hasComments">The customer left comments by section in this review; they are the change request, so no extra note is needed.</param>
    /// <returns>(review status, document status) after the customer's decision.</returns>
    public static (string Review, int Document) Respond(string reviewStatus, string decision, string? note, bool hasComments = false)
    {
        if (CanRespond(reviewStatus) is { } error)
            throw new InvalidOperationException(error);
        var result = decision switch
        {
            "APPROVE" => (ContractReviewStatus.Approved, ContractDocumentStatus.PendingApproval),
            "REQUEST_CHANGES" => (ContractReviewStatus.ChangesRequested, ContractDocumentStatus.Negotiating),
            "REJECT" => (ContractReviewStatus.Rejected, ContractDocumentStatus.Rejected),
            _ => throw new ArgumentException("Quyết định không hợp lệ."),
        };
        if (decision == "REJECT" && string.IsNullOrWhiteSpace(note))
            throw new ArgumentException("Vui lòng nhập lý do từ chối.");
        // Agreeing and asking for changes exclude each other: comments on this version mean a change request.
        if (decision == "APPROVE" && hasComments)
            throw new ArgumentException("Bạn đã góp ý cho phiên bản này. Hãy bấm Gửi yêu cầu sửa để nhân viên chỉnh lại hợp đồng.");
        if (decision == "REQUEST_CHANGES" && string.IsNullOrWhiteSpace(note) && !hasComments)
            throw new ArgumentException("Thêm ít nhất một góp ý theo mục hoặc nhập nội dung cần sửa.");
        return result;
    }

    public static string? CanCreateVersion(
        int documentStatus,
        string? latestReviewStatus,
        string? followupDecision,
        bool currentVersionLocked
    )
    {
        if (documentStatus != ContractDocumentStatus.Negotiating || !currentVersionLocked)
            return "Hồ sơ không ở trạng thái cần tạo phiên bản mới.";
        return
            latestReviewStatus == ContractReviewStatus.ChangesRequested
            || (latestReviewStatus == ContractReviewStatus.Rejected && followupDecision == ContractReviewStatus.Negotiate)
            ? null
            : "Chỉ tạo phiên bản mới khi khách yêu cầu sửa hoặc đã chọn thương lượng tiếp.";
    }

    /// <returns>New document status for NEGOTIATE / CLOSE.</returns>
    public static int Followup(string reviewStatus, string? existingDecision, string decision)
    {
        if (reviewStatus != ContractReviewStatus.Rejected || existingDecision is not null)
            throw new InvalidOperationException("Lần gửi không ở trạng thái chờ quyết định sau khi từ chối.");
        return decision switch
        {
            ContractReviewStatus.Negotiate => ContractDocumentStatus.Negotiating,
            ContractReviewStatus.Close => ContractDocumentStatus.Cancelled,
            _ => throw new ArgumentException("Quyết định không hợp lệ."),
        };
    }
}

/// <summary>Email link that replaces the customer password login. Only the SHA-256 of the token is stored.</summary>
public static class ReviewLink
{
    public const string PhoneField = "CUSTOMER_CONTACT_PHONE",
        EmailField = "CUSTOMER_EMAIL";

    /// <summary>The contact person of a business customer (its account): never in the Word, yet the one who gets the link and the OTP.</summary>
    public const string LiaisonName = "CUSTOMER_LIAISON_NAME",
        LiaisonTitle = "CUSTOMER_LIAISON_TITLE",
        LiaisonPhone = "CUSTOMER_LIAISON_PHONE",
        LiaisonEmail = "CUSTOMER_LIAISON_EMAIL";
    public static readonly string[] LiaisonKeys = [LiaisonName, LiaisonTitle, LiaisonPhone, LiaisonEmail];

    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    public static bool IsToken(string? token) => token is { Length: 64 } && token.All(Uri.IsHexDigit);

    /// <returns>The expiry in UTC, or null when it is missing or not in the future.</returns>
    public static DateTime? Expiry(DateTimeOffset? value, DateTime now) => value is { } v && v.UtcDateTime > now ? v.UtcDateTime : null;

    /// <summary>The contact person of a business wins, then the contract's own phone or email, then the customer record.</summary>
    public static string? ContactPhone(IReadOnlyDictionary<string, string> fields, string? customerPhone) =>
        PhoneNumber.Normalize(fields.GetValueOrDefault(LiaisonPhone))
        ?? PhoneNumber.Normalize(fields.GetValueOrDefault(PhoneField))
        ?? PhoneNumber.Normalize(customerPhone);

    public static string? ContactEmail(IReadOnlyDictionary<string, string> fields, string? customerEmail) =>
        new[]
        {
            fields.GetValueOrDefault(LiaisonEmail)?.Trim(),
            fields.GetValueOrDefault(EmailField)?.Trim(),
            customerEmail?.Trim(),
        }.FirstOrDefault(IsValidEmailAddress);

    public static bool IsValidEmailAddress(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && System.Net.Mail.MailAddress.TryCreate(value.Trim(), out var address)
        && address.Address == value.Trim();

    /// <summary>"an***@gmail.com": enough for staff to recognise the address without showing it in full.</summary>
    public static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        return at <= 0 ? email : email[..Math.Min(2, at)] + "***" + email[at..];
    }
}

public static class QuotationReviewLinkPolicy
{
    public const int MaximumLifetimeDays = 30;

    public static string? CanResend(string reviewStatus, bool isLatestReview, bool isCurrentVersion)
    {
        if (!isLatestReview || !isCurrentVersion)
            return "Chỉ gửi lại link cho lần gửi và phiên bản báo giá mới nhất.";
        return reviewStatus is ContractReviewStatus.Sent or ContractReviewStatus.Viewed
            ? null
            : "Chỉ gửi lại link khi báo giá đang chờ khách xem.";
    }

    public static void ValidateExpiry(DateTime expiresAtUtc, DateTime nowUtc)
    {
        if (expiresAtUtc > nowUtc.AddDays(MaximumLifetimeDays))
            throw new ArgumentException("Link xem báo giá không được có thời hạn quá 30 ngày.");
    }
}

public static class SnapshotHash
{
    public static string Compute(string draftJson)
    {
        if (!draftJson.TrimStart().StartsWith('{'))
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(draftJson))).ToLowerInvariant();
        using var document = System.Text.Json.JsonDocument.Parse(draftJson);
        if (document.RootElement.TryGetProperty("formatVersion", out var version) && version.GetInt32() >= 2)
        {
            using var stream = new MemoryStream();
            using (var writer = new System.Text.Json.Utf8JsonWriter(stream))
                Write(document.RootElement, writer);
            return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(draftJson))).ToLowerInvariant();
    }

    private static void Write(System.Text.Json.JsonElement value, System.Text.Json.Utf8JsonWriter writer)
    {
        if (value.ValueKind == System.Text.Json.JsonValueKind.Object)
        {
            writer.WriteStartObject();
            foreach (var p in value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                writer.WritePropertyName(p.Name);
                Write(p.Value, writer);
            }
            writer.WriteEndObject();
        }
        else if (value.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            writer.WriteStartArray();
            foreach (var item in value.EnumerateArray())
                Write(item, writer);
            writer.WriteEndArray();
        }
        else if (value.ValueKind == System.Text.Json.JsonValueKind.Number && value.TryGetDecimal(out var number))
            writer.WriteRawValue(number.ToString("G29", System.Globalization.CultureInfo.InvariantCulture));
        else
            value.WriteTo(writer);
    }
}

public static class PhoneNumber
{
    /// <returns>Vietnamese phone in 0xxxxxxxxx form, or null when invalid.</returns>
    public static string? Normalize(string? input)
    {
        var phone = Regex.Replace(input ?? "", @"[\s().-]", "");
        if (phone.StartsWith("+84"))
            phone = "0" + phone[3..];
        return Regex.IsMatch(phone, @"^0\d{9,10}$") ? phone : null;
    }

    public static string Mask(string phone) =>
        phone.Length <= 6 ? new string('*', phone.Length) : phone[..3] + new string('*', phone.Length - 6) + phone[^3..];
}

public static class TemporaryPassword
{
    private const string Letters = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ",
        Digits = "23456789";

    public static string Generate()
    {
        const string all = Letters + Digits;
        while (true)
        {
            var value = string.Create(10, 0, (span, _) =>
            {
                for (var i = 0; i < span.Length; i++)
                    span[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
            });
            if (value.Any(char.IsLetter) && value.Any(char.IsDigit))
                return value;
        }
    }
}

public static class CustomerPasswordRules
{
    public const string Message = "Mật khẩu mới cần tối thiểu 8 ký tự, có cả chữ và số.";

    public static bool IsValid(string? password) =>
        password is { Length: >= 8 and <= 100 } && password.Any(char.IsLetter) && password.Any(char.IsDigit);
}
