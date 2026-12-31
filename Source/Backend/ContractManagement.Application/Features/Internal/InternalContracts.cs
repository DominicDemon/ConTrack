using ContractManagement.Application.Common.Paging;
using ContractManagement.Domain.Internal;

namespace ContractManagement.Application.Features.Internal;

public sealed record InternalUser(
    long Id,
    string Name,
    string Username,
    string[] Permissions,
    bool MustChangePassword = false,
    string? Department = null,
    bool IsManager = false
)
{
    public bool CanManageLegal => Permissions.Contains("legal.manage");
    public bool CanReviewLegal => CanCheck || CanManageLegal;
    public bool CanManageContractWorkflow => CanManageAll || CanManageLegal;
    public bool CanAccessCompanySigning => CanManageContractWorkflow || CanSignCompany;
    public bool CanSignCompany => CanApprove;
    public bool CanCheck => Permissions.Contains("contract.check");
    public bool CanApprove => Permissions.Contains("contract.approve");
    public bool CanManageTemplates => Permissions.Contains("template.manage");
    public bool CanManageAll => Permissions.Contains("draft.manage.all") || CanCheck || CanApprove;
    public bool CanWrite => Permissions.Contains("draft.write");

    public bool CanEditDraftTerms(long ownerId) => CanCheck || CanWrite && Id == ownerId;

    public bool CanManageEmployees => Permissions.Contains(EmployeeAdminRules.ManagePermission);
}

public sealed record EmployeeAdminRow(
    long Id,
    string Code,
    string Username,
    string Name,
    string? Email,
    string? Phone,
    string Status,
    bool MustChangePassword,
    DateTime? LastLoginAt,
    long? DepartmentId,
    bool IsManager
);

/// <summary>A department and the screens its staff / its manager get. StaffPermissions is null when the department has managers only (Ban Giám Đốc).</summary>
public sealed record DepartmentOption(
    long Id,
    string Code,
    string Name,
    string[]? StaffPermissions,
    string[] ManagerPermissions,
    long? ManagerId,
    string? ManagerName
);

public sealed record CreateEmployeeInput(
    string? Code,
    string? Username,
    string? Name,
    string? Email,
    string? Phone,
    long? DepartmentId,
    bool Manager
);

public sealed record EmployeePositionInput(long? DepartmentId, bool Manager);

public sealed record EmployeeStatusInput(bool Active);

public sealed record EmployeeChangePasswordInput(string? CurrentPassword, string? NewPassword);

/// <summary>The temporary password is returned once and never stored in clear text.</summary>
public sealed record TemporaryPasswordResult(EmployeeAdminRow Employee, string TemporaryPassword);

public interface IEmployeeAdmin
{
    Task<List<EmployeeAdminRow>> Employees(CancellationToken ct);
    Task<List<DepartmentOption>> Departments(CancellationToken ct);
    Task<TemporaryPasswordResult> Create(CreateEmployeeInput input, InternalUser actor, CancellationToken ct);
    Task<EmployeeAdminRow> SetPosition(long id, EmployeePositionInput input, InternalUser actor, CancellationToken ct);
    Task<EmployeeAdminRow> SetStatus(long id, EmployeeStatusInput input, InternalUser actor, CancellationToken ct);
    Task<TemporaryPasswordResult> ResetPassword(long id, InternalUser actor, CancellationToken ct);
    Task ChangePassword(long employeeId, EmployeeChangePasswordInput input, CancellationToken ct);
}

public static class EmployeeAdminRules
{
    public const string ManagePermission = "employee.manage";
    public const string Active = "ACTIVE",
        Locked = "LOCKED";
    public const string PasswordMessage = "Mật khẩu mới cần tối thiểu 8 ký tự, có cả chữ và số.";
    private static readonly System.Text.RegularExpressions.Regex UsernamePattern = new("^[a-z0-9._-]{3,100}$");
    private static readonly System.Text.RegularExpressions.Regex CodePattern = new("^[A-Z0-9_-]{1,30}$");

    public static bool IsValidPassword(string? password) =>
        password is { Length: >= 8 and <= 100 } && password.Any(char.IsLetter) && password.Any(char.IsDigit);

    /// <summary>Normalizes and validates the form; throws ArgumentException with a message the admin can act on.</summary>
    public static CreateEmployeeInput Normalize(CreateEmployeeInput input)
    {
        var code = input.Code?.Trim().ToUpperInvariant() ?? "";
        var username = input.Username?.Trim().ToLowerInvariant() ?? "";
        var name = input.Name?.Trim() ?? "";
        var email = string.IsNullOrWhiteSpace(input.Email) ? null : input.Email.Trim().ToLowerInvariant();
        var phone = string.IsNullOrWhiteSpace(input.Phone)
            ? null
            : PhoneNumber.Normalize(input.Phone) ?? throw new ArgumentException("Số điện thoại không hợp lệ.");
        if (!CodePattern.IsMatch(code))
            throw new ArgumentException("Mã nhân viên gồm 1–30 ký tự chữ in hoa, số, gạch dưới hoặc gạch ngang.");
        if (!UsernamePattern.IsMatch(username))
            throw new ArgumentException("Tên đăng nhập gồm 3–100 ký tự chữ thường, số, dấu chấm, gạch dưới hoặc gạch ngang.");
        if (name.Length is 0 or > 200)
            throw new ArgumentException("Họ tên bắt buộc, tối đa 200 ký tự.");
        if (email is not null && (email.Length > 100 || !System.Net.Mail.MailAddress.TryCreate(email, out _)))
            throw new ArgumentException("Email không hợp lệ.");
        return new(code, username, name, email, phone, DepartmentId(input.DepartmentId), input.Manager);
    }

    public static long DepartmentId(long? id) => id is > 0 ? id.Value : throw new ArgumentException("Chọn phòng ban.");

    /// <summary>Admins act on other accounts only, so the acting admin always keeps access and at least one admin remains.</summary>
    public static void RequireOther(InternalUser actor, long target)
    {
        if (actor.Id == target)
            throw new InternalAppException(409, "Không thể tự đổi phòng ban, khóa hoặc đặt lại mật khẩu cho chính mình.");
    }

    public static string TemporaryPassword() =>
        System.Security.Cryptography.RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz", 8)
        + System.Security.Cryptography.RandomNumberGenerator.GetString("23456789", 4);
}

public sealed record CustomerLookupResult(CustomerOption Customer, long? BusinessId, string? BusinessName);

public sealed record CustomerOption(long Id, string Name, string Phone, Dictionary<string, string> Fields, long? BusinessId = null);

/// <summary>Name, Phone, Email: the customer account, which is the contact person (Người liên hệ) of a business or a group.
/// Company, TaxCode, Address, Representative, CompanyPhone, CompanyEmail: its first legal entity, the one a contract names.
/// PartyType PERSON, BUSINESS or GROUP (tổng công ty, whose companies are its legal entities; needs GroupName).</summary>
public sealed record CustomerInput(
    string Name,
    string Phone,
    string? Email,
    string? Company,
    string? TaxCode,
    string? Address,
    string? PartyType = null,
    string? GroupName = null,
    string? ContactTitle = null,
    string? Representative = null,
    string? CompanyPhone = null,
    string? CompanyEmail = null,
    string? RepresentativeTitle = null,
    string? Fax = null,
    string? BankAccountNumber = null,
    string? BankName = null
);

public sealed record BusinessInput(
    string Name,
    string TaxCode,
    string Address,
    string Representative,
    string? Phone = null,
    string? Email = null,
    string? RepresentativeTitle = null,
    string? Fax = null,
    string? BankAccountNumber = null,
    string? BankName = null
);

public sealed record BusinessOption(
    long Id,
    string Name,
    string TaxCode,
    string Address,
    string Representative,
    string Phone = "",
    string Email = "",
    string RepresentativeTitle = "",
    string Fax = "",
    string BankAccountNumber = "",
    string BankName = ""
);

public sealed record ProductOption(long Id, string Name, decimal Price, string? Unit = null);

public sealed record EmployeeOption(long Id, string Name);

public sealed record DraftSummary(
    long Id,
    string Code,
    string Name,
    string CustomerName,
    long EmployeeId,
    string EmployeeName,
    DateTime UpdatedAt,
    int MissingCount,
    int Status,
    string? LatestReviewStatus,
    long TemplateId = 0,
    int DocumentType = 1
);

/// <param name="Step">waiting (for a signature), signed (at least one) or untracked (should have signature data and has none).</param>
/// <param name="PartyType">PERSON or BUSINESS (the contract's party in its current version); null for both.</param>
public sealed record SigningMonitorQuery(
    string? Search = null,
    string? Step = null,
    string? PartyType = null,
    int Page = 1,
    string? Sort = null,
    bool Desc = false
) : ListQuery(Search, Page, Sort, Desc);

public sealed record SigningMonitorEntry(
    long Id,
    string Code,
    string Name,
    string CustomerName,
    long EmployeeId,
    string EmployeeName,
    DateTime UpdatedAt,
    int Status,
    long VersionNo,
    int SignatureCount,
    int SignedCount,
    bool CompanySigned,
    bool CustomerSigned,
    string? LatestReviewStatus,
    DateTime? LastSignedAt,
    bool Paper = false
);

public sealed record SigningTimelineEvent(DateTime At, string Category, string Title, string? Detail, string State);

public sealed record SigningMonitorDetail(
    long Id,
    string Code,
    string Name,
    string CustomerName,
    string EmployeeName,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int Status,
    long VersionNo,
    bool VersionLocked,
    string? SnapshotHash,
    IReadOnlyList<SigningTimelineEvent> Timeline,
    IReadOnlyList<SigningSignerProgress> Signers,
    IReadOnlyList<SigningArtifactInfo> Artifacts
);

public sealed record SigningSignerProgress(
    long Id,
    long VersionNo,
    string Party,
    string Role,
    string Name,
    string? Title,
    string? Email,
    int Status,
    DateTime? SignedAt,
    string? DocumentHash,
    string? RejectReason
);

public sealed record SigningArtifactInfo(
    string FileName,
    string ContentType,
    long Size,
    string Sha256,
    int Role,
    bool Primary,
    DateTime AddedAt
);

public sealed record DraftRecord(
    long Id,
    string Code,
    long EmployeeId,
    string EmployeeName,
    string RowVersion,
    string VersionRowVersion,
    DateTime UpdatedAt,
    DraftContent Content,
    int Status,
    long VersionNo,
    bool Locked,
    bool CanEdit,
    string CustomerName,
    string CustomerPhoneMasked,
    string? LatestReviewStatus,
    string? SendBlockedReason,
    List<DraftIssue>? Issues = null,
    List<CarriedDraftComment>? CarriedComments = null,
    bool CustomerHasAccount = false,
    bool PaperEvidencePending = false,
    long? RenewalSourceId = null,
    string? RenewalSourceCode = null,
    int? PrintedCopies = null,
    int? ExpectedReturnCopies = null,
    /// <summary>A person's contract signed by OTP: its printed copy with the red seal, "PendingReview" or "Accepted"; null = not filed yet.</summary>
    string? StampedCopyStatus = null
);

/// <summary>One row of the template library (Tạo mẫu văn bản): every type, hidden ones included.</summary>
public sealed record TemplateSummary(
    long Id,
    string Name,
    int DocumentType,
    long? ParentTemplateId,
    string? ParentName,
    bool Active,
    bool Word,
    int ChildCount,
    int DocumentCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    List<TemplateFieldOption>? Fields = null
);

/// <summary>A document type and its sending rule. Builtin = one of the five original types; Locked = the contract type, never changed.</summary>
public sealed record DocumentCategoryRow(
    int Id,
    string Name,
    bool Active,
    bool Builtin,
    bool Locked,
    int TemplateCount,
    DocumentRule Rule,
    string? NumberCode = null
);

/// <param name="NumberCode">Code of the type in the company contract number (KD in DTC-KD-20261209-1).</param>
public sealed record DocumentCategoryInput(
    string? Name,
    string? EffectiveLabel,
    bool EffectiveRequired,
    bool ExpireShown,
    string? ExpireLabel,
    bool ExpireRequired,
    string? ItemsLabel,
    bool ItemsRequired,
    bool ItemPrices,
    bool AmountRequired,
    bool Milestones,
    bool? MilestonesRequired,
    bool ParentMilestone,
    bool Active = true,
    string? NumberCode = null
);

/// <summary>A field a document made from the template fills in; Required = it must be filled before sending.</summary>
public sealed record TemplateFieldOption(string Key, string Label, bool Required);

/// <param name="RequiredFields">Keys of the template's fields that must be filled before sending; null leaves them as they are.</param>
public sealed record TemplateInfoInput(string? Name, int DocumentType, long? ParentTemplateId, List<string>? RequiredFields = null);

public sealed record CarriedDraftComment(
    long Id,
    string? TermKey,
    string Content,
    long? SourceCommentId,
    long? SourceVersionId,
    bool Resolved
);

/// <param name="ParentDocumentId">On create: attach the new document (appendix, handover record…) to this contract.</param>
public sealed record SaveDraftRequest(
    DraftContent Content,
    string? RowVersion,
    string? VersionRowVersion,
    string? WordPreviewToken = null,
    long? ParentDocumentId = null,
    long? RenewalSourceId = null,
    int? PrintedCopies = null,
    int? ExpectedReturnCopies = null
);

public sealed record RelatedDocument(long Id, string? Code, string Name, int DocumentType, int Status, long TemplateId, DateTime CreatedAt);

public sealed record ChildTemplateOption(long Id, string Name, int DocumentType);

/// <param name="Suggested">A child template of the contract's own template: listed first.</param>
public sealed record DependentTemplateOption(long Id, string Name, int DocumentType, string TypeName, bool Suggested);

/// <summary>What a document made after a signed contract can start from: the templates to choose and the contract's values (DependentDocuments.Keys).</summary>
public sealed record DependentSource(List<DependentTemplateOption> Templates, Dictionary<string, string> ParentValues);

/// <summary>A contract and the documents attached to it: its parent (for a child), its children, and the child templates of its template.</summary>
public sealed record DraftRelations(RelatedDocument? Parent, List<RelatedDocument> Children, List<ChildTemplateOption> ChildTemplates);

public sealed class InternalAppException(int status, string message, string? code = null) : Exception(message)
{
    public int Status { get; } = status;
    public string? Code { get; } = code;
}

public interface IInternalRepository
{
    Task<InternalUser?> Authenticate(string username, string password, CancellationToken ct);
    Task<InternalUser?> GetUser(long id, CancellationToken ct);
    Task<List<TemplateDefinition>> Templates(CancellationToken ct);
    Task<List<CustomerOption>> Customers(string? search, CancellationToken ct, long? owner = null);
    Task<CustomerOption?> Customer(long id, CancellationToken ct);
    Task<CustomerOption> CreateCustomer(CustomerInput input, long actor, CancellationToken ct);
    Task<List<BusinessOption>> Businesses(long customerId, CancellationToken ct);
    Task<BusinessOption> CreateBusiness(long customerId, BusinessInput input, long actor, CancellationToken ct);
    Task<List<ProductOption>> Products(string? search, CancellationToken ct);
    Task<bool> ProductsExist(IEnumerable<long> ids, CancellationToken ct);
    Task<List<EmployeeOption>> Employees(CancellationToken ct);

    /// <param name="partyType">PERSON or BUSINESS (the contract's party in its current version); null for both.</param>
    /// <param name="documentType">Only this type of document (1: contract); null for every type.</param>
    Task<List<DraftSummary>> Drafts(
        long? owner,
        string? search,
        int? status,
        CancellationToken ct,
        string? partyType = null,
        int? documentType = null
    );
    Task<ListPage<SigningMonitorEntry>> SigningMonitor(SigningMonitorQuery query, CancellationToken ct);
    Task<SigningMonitorDetail?> SigningMonitorDetail(long id, CancellationToken ct);
    Task<DraftRecord?> Draft(long id, CancellationToken ct);
    Task<DraftRecord> Save(long? id, SaveDraftRequest request, InternalUser actor, CancellationToken ct);

    /// <summary>The contract a document is attached to, if any.</summary>
    Task<long?> ParentDocument(long id, CancellationToken ct) => Task.FromResult<long?>(null);

    /// <summary>A signed contract's templates for the documents that follow it and the values they print from it.</summary>
    Task<DependentSource> DependentSource(long contractId, InternalUser actor, CancellationToken ct) => throw new NotSupportedException();
}

public sealed class InternalDraftService(IInternalRepository repository)
{
    public static void RequireAccess(InternalUser user, long owner)
    {
        if (
            (!user.CanWrite && !user.CanCheck && !user.CanApprove && !user.CanManageLegal)
            || (!user.CanManageContractWorkflow && user.Id != owner)
        )
            throw new InternalAppException(403, "Bạn không có quyền thao tác bản nháp này.");
    }

    /// <summary>The Sếp working on a renewal they made: they edit it, send it and sign it themselves.</summary>
    public static bool DirectorOwns(InternalUser user, long owner, DraftContent content) =>
        content.DirectorOrigin == true && user.CanApprove && user.Id == owner;

    public static bool CanEditTerms(InternalUser user, long owner, DraftContent content) =>
        user.CanEditDraftTerms(owner) || DirectorOwns(user, owner, content);

    public async Task<DraftRecord> Get(long id, InternalUser user, CancellationToken ct)
    {
        var draft = await repository.Draft(id, ct) ?? throw new InternalAppException(404, "Không tìm thấy bản nháp.");
        RequireAccess(user, draft.EmployeeId);
        // A contract Hành chính created goes to the customer from that Hành chính employee, a renewal the Sếp made from the Sếp;
        // any other from Sale.
        var director = DirectorOwns(user, draft.EmployeeId, draft.Content);
        var blocked =
            draft.Content.DirectorOrigin == true
                ? director
                    ? draft.SendBlockedReason
                    : "Chỉ Sếp tạo hồ sơ gia hạn này được gửi khách."
                : draft.Content.OfficeOrigin == true
                    ? user.CanCheck && user.Id == draft.EmployeeId
                        ? draft.SendBlockedReason
                        : "Chỉ Hành chính phụ trách hợp đồng này được gửi khách."
                    : user.CanWrite
                        ? draft.SendBlockedReason
                        : "Chỉ kinh doanh được gửi khách.";
        return draft with { CanEdit = draft.CanEdit && (user.CanWrite || user.CanCheck || director), SendBlockedReason = blocked };
    }

    public async Task<DraftRecord> RenewalSource(long id, InternalUser user, CancellationToken ct)
    {
        if (!user.CanWrite && !user.CanCheck && !user.CanApprove)
            throw new InternalAppException(403, "Bạn không có quyền tạo nháp.");
        var source = await Get(id, user, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        if (
            source.Status is not (ContractDocumentStatus.Signed or ContractDocumentStatus.Completed)
            || source.Content.TemplateSnapshot?.DocumentType != 1
            || source.Content.ExpireDate is not DateOnly expiry
            || expiry > today.AddDays(30)
        )
            throw new InternalAppException(409, "Hợp đồng chưa đủ điều kiện gia hạn.");
        return source;
    }

    public async Task<DraftRecord> Save(long? id, SaveDraftRequest request, InternalUser user, CancellationToken ct)
    {
        // The Sếp drafts only renewals (and edits only those they made); Sale and Hành chính draft anything.
        var directorOnly = !user.CanWrite && !user.CanCheck;
        if (directorOnly && (!user.CanApprove || (!id.HasValue && !request.RenewalSourceId.HasValue)))
            throw new InternalAppException(403, "Bạn không có quyền sửa hợp đồng.");
        RequireAccess(user, user.Id);
        var content = request.Content ?? throw new ArgumentException("Thiếu nội dung bản nháp.");
        if (content.Fields is null || content.Terms is null || content.Items is null)
            throw new ArgumentException("Dữ liệu trường, điều khoản hoặc hạng mục không hợp lệ.");
        Dictionary<string, string>? parentValues = null;
        TemplateDefinition template;
        if (id.HasValue)
        {
            if (request.RenewalSourceId.HasValue)
                throw new ArgumentException("Chỉ chọn hợp đồng gốc khi tạo hồ sơ gia hạn.");
            var old = await Get(id.Value, user, ct);
            if (directorOnly && !DirectorOwns(user, old.EmployeeId, old.Content))
                throw new InternalAppException(403, "Bạn không có quyền sửa hợp đồng.");
            if (old.Content.TemplateId != content.TemplateId || old.Content.CustomerId != content.CustomerId)
                throw new ArgumentException("Không đổi mẫu hoặc khách hàng sau khi tạo nháp; hãy tạo nháp mới.");
            template = old.Content.TemplateSnapshot ?? throw new InternalAppException(409, "Nháp thiếu bản chụp mẫu.");
            parentValues = old.Content.ParentValues;
            var canEditTerms = CanEditTerms(user, old.EmployeeId, old.Content);
            if (request.WordPreviewToken != null && !canEditTerms)
                throw new InternalAppException(403, "Bạn không có quyền sửa Word.");
            if (
                (!canEditTerms || template.WordStorageKey is not null)
                && System.Text.Json.JsonSerializer.Serialize(old.Content.Terms) != System.Text.Json.JsonSerializer.Serialize(content.Terms)
            )
                throw new InternalAppException(
                    403,
                    "Bạn không thể sửa điều khoản qua thao tác này. Với mẫu Word, hãy mở trình sửa Word của nháp."
                );
        }
        else
        {
            var renewal = request.RenewalSourceId is long sourceId ? await RenewalSource(sourceId, user, ct) : null;
            if (
                renewal != null
                && (
                    request.ParentDocumentId != null
                    || content.TemplateId != renewal.Content.TemplateId
                    || content.CustomerId != renewal.Content.CustomerId
                    || content.CustomerBusinessId != renewal.Content.CustomerBusinessId
                    || content.EffectiveDate == null
                    || content.ExpireDate == null
                    || content.ExpireDate <= renewal.Content.ExpireDate
                )
            )
                throw new ArgumentException("Kiểm tra khách hàng, mẫu và thời hạn mới của hợp đồng gia hạn.");
            // The contract's values come from the contract, never from the page (and a document of an unsigned contract is refused there).
            if (request.ParentDocumentId is long attachTo)
                parentValues = (await repository.DependentSource(attachTo, user, ct)).ParentValues;
            template = renewal?.Content.TemplateSnapshot
                ?? (await repository.Templates(ct)).SingleOrDefault(t => t.Id == content.TemplateId)
                ?? throw new ArgumentException("Mẫu không tồn tại hoặc đã ngừng sử dụng.");
            var customer = await repository.Customer(content.CustomerId, ct) ?? throw new ArgumentException("Khách hàng không tồn tại.");
            if (template.WordStorageKey is not null)
                content.Terms = template.Terms.Select(t => t with { }).ToList();
            // Initial snapshot can be edited by the author; later profile changes never refresh it.
            // With a printed Word (WordPreviewToken) nothing is added: the token is for exactly these values, and a field added
            // here, even an empty one, made every save fail with "Thông tin hợp đồng đã thay đổi trong lúc lưu".
            if (request.WordPreviewToken is null)
                foreach (var pair in customer.Fields)
                    if (!content.Fields.ContainsKey(pair.Key))
                        content.Fields[pair.Key] = pair.Value;
        }
        content.ParentValues = parentValues is null ? null : new(parentValues);
        template = DraftCompletionPolicy.UpgradeTemplate(template);
        // Keys the template does not have (company defaults an editor filled in, an older client) are dropped, not refused:
        // they are never printed, and refusing them blocked a plain re-save.
        var known = template.Fields.Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var key in content.Fields.Keys.Where(k => !known.Contains(k)).ToList())
            content.Fields.Remove(key);
        content.FieldsEn = content.FieldsEn?.Where(p => known.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value);
        if (template.WordStorageKey is null)
            template = template with { Terms = content.Terms.Select(t => t with { Editable = true }).ToList() };
        DraftValidation.RequireContractDates(content, template);
        if (DocumentRules.For(template).ParentMilestone)
        {
            // A payment request names one instalment of its contract; the flag is the server's, never the client's.
            var parentId = id.HasValue ? await repository.ParentDocument(id.Value, ct) : request.ParentDocumentId;
            var milestones = parentId is long p ? (await repository.Draft(p, ct))?.Content.Milestones ?? [] : [];
            content.ParentMilestoneRequired = milestones.Count > 0 ? true : null;
            if (milestones.Count == 0)
                content.ParentMilestoneKey = null;
            else if (!string.IsNullOrWhiteSpace(content.ParentMilestoneKey) && milestones.All(m => m.Key != content.ParentMilestoneKey))
                throw new ArgumentException("Đợt thanh toán không thuộc hợp đồng này.");
            DependentDocuments.SetMilestone(content, milestones);
        }
        DraftValidation.Prepare(content, template);
        if (
            content.CustomerBusinessId.HasValue
            && !(await repository.Businesses(content.CustomerId, ct)).Any(b => b.Id == content.CustomerBusinessId)
        )
            throw new ArgumentException("Pháp nhân không thuộc khách hàng đã chọn.");
        if (!await repository.ProductsExist(content.Items.Where(i => i.ProductId.HasValue).Select(i => i.ProductId!.Value), ct))
            throw new ArgumentException("Sản phẩm được chọn không còn tồn tại.");
        return await repository.Save(id, request, user, ct);
    }
}
