using System.Text.Json;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Sms;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ContractManagement.Infrastructure.Persistence.Master;

public sealed class ContractReviewRepository(
    MasterDbContext db,
    IInternalRepository drafts,
    ReviewLinkMailer mailer,
    IConfiguration config,
    InternalApprovalService approval,
    IOptions<EsmsOptions>? smsOptions = null,
    IHostEnvironment? environment = null,
    CustomerContractMailer? customerMail = null
) : IContractReviewRepository
{
    public const string InternalCheckWorkflow = "CONTRACT_INTERNAL_CHECK";
    private string PortalUrl => config["CustomerPortal:BaseUrl"] ?? "http://localhost:3000/portal";

    public async Task<ReviewSummary> SendReview(long documentId, SendReviewRequest request, InternalUser actor, CancellationToken ct)
    {
        long createdReviewId = 0;
        var quotation = false;
        var mail = await ReviewData.InTransaction<LinkMail?>(
            db,
            async () =>
            {
                var doc = await OwnedDocument(documentId, actor, ct);
                var customerId = doc.CustomerId ?? throw new InternalAppException(409, "Chọn khách hàng trước khi gửi báo giá.");
                var hasAccount = await ReviewData.HasAccount(db, customerId, ct);
                var now = DateTime.UtcNow;
                ReviewData.Expect(doc.RowVersion, request.RowVersion);
                var version = await db.ContractVersions.SingleAsync(v => v.ContractVersionId == doc.ContractDocumentCurrentVersionId, ct);
                ReviewData.Expect(version.ContractVersionRowversion, request.VersionRowVersion);

                var latest = await Latest(documentId, ct);
                var snapshot = await db.ContractDynamicValues.SingleAsync(
                    x =>
                        x.ContractDocumentId == documentId
                        && x.ContractVersionId == version.ContractVersionId
                        && x.FieldKey == InternalRepository.SnapshotKey,
                    ct
                );
                var content = JsonSerializer.Deserialize<DraftContent>(snapshot.FieldValue, InternalRepository.Json)!;
                quotation = QuotationDocumentService.IsQuotationKind(content.DocumentKind);
                var portalLoginRequired = hasAccount && !quotation;
                var expires = portalLoginRequired
                    ? DateTime.MaxValue
                    : ReviewLink.Expiry(request.LinkExpiresAt, now)
                        ?? throw new ArgumentException("Chọn thời gian hết hạn link sau thời điểm hiện tại.");
                if (quotation)
                    QuotationReviewLinkPolicy.ValidateExpiry(expires, now);
                if (quotation && !request.ContentConfirmed)
                    throw new InternalAppException(422, "Xác nhận đúng khách hàng và file báo giá trước khi gửi.");
                var directorOrigin = content.DirectorOrigin == true;
                var officeOrigin = !directorOrigin && await InternalRepository.IsOfficeOrigin(content, documentId, db, ct);
                if (directorOrigin)
                {
                    if (!InternalDraftService.DirectorOwns(actor, doc.EmployeeId, content))
                        throw new InternalAppException(403, "Chỉ Sếp tạo hồ sơ gia hạn này được gửi khách.");
                }
                else if (officeOrigin)
                {
                    if (!actor.CanCheck || actor.Id != doc.EmployeeId)
                        throw new InternalAppException(403, "Chỉ Hành chính phụ trách hợp đồng này được gửi khách.");
                    if (content.OfficeOrigin is null)
                    {
                        content.OfficeOrigin = true;
                        snapshot.FieldValue = JsonSerializer.Serialize(content, InternalRepository.Json);
                    }
                }
                else if (!quotation)
                {
                    if (!actor.CanWrite)
                        throw new InternalAppException(403, "Chỉ kinh doanh được gửi khách.");
                    await approval.RequireApproved(documentId, version.ContractVersionId, ct);
                }
                if (quotation && !actor.CanWrite && !actor.CanManageAll && actor.Username != "sysadmin")
                    throw new InternalAppException(403, "Not permitted to send quotation.");
                if (!quotation && (officeOrigin || directorOrigin) && content.TemplateSnapshot?.WordStorageKey != null)
                    await approval.VerifyWord(content.TemplateSnapshot, ct);
                if (!quotation)
                {
                    DraftValidation.RequireContractDates(content);
                    if (content.FormatVersion < 2)
                        throw new InternalAppException(422, "Mở nháp, bổ sung pháp nhân/lịch thanh toán và lưu lại trước khi gửi.");
                    DraftValidation.Prepare(
                        content,
                        content.TemplateSnapshot ?? throw new InternalAppException(409, "Thiếu bản chụp mẫu.")
                    );
                    var issues = DraftValidation.SendIssues(content);
                    if (issues.Count > 0)
                        throw new DraftValidationException(issues);
                    if (
                        content.CustomerBusinessId is { } business
                        && !await db.CustomerBusinesses.AnyAsync(b => b.CustomerId == customerId && b.CustomerBusinessId == business, ct)
                    )
                        throw new InternalAppException(422, "Pháp nhân không thuộc khách hàng.");
                    if (content.TemplateSnapshot!.IsImported && !request.ContentConfirmed)
                        throw new InternalAppException(422, "Cần xác nhận đã kiểm tra nội dung mẫu tải lên.");
                }
                if (
                    ContractReviewPolicy.CanSend(
                        doc.ContractDocumentStatus == ContractDocumentStatus.PendingApproval
                            ? ContractDocumentStatus.Draft
                            : doc.ContractDocumentStatus,
                        latest?.ContractReviewRequestStatus,
                        doc.ContractDocumentStatus == ContractDocumentStatus.PendingApproval ? false : version.ContractVersionIslocked,
                        content.MissingFields.Count
                    ) is
                    { } error
                )
                    throw new InternalAppException(409, error);
                var customer = await db.Customers.SingleOrDefaultAsync(c => c.CustomerId == customerId && c.CustomerStatus == 1, ct)
                    ?? throw new InternalAppException(409, "Khách hàng không còn hoạt động.");
                var phone = quotation
                    ? PhoneNumber.Normalize(customer.CustomerPersonalPhone)
                    : ReviewLink.ContactPhone(content.Fields, customer.CustomerPersonalPhone);
                var email = quotation ? customer.CustomerEmail?.Trim() : ReviewLink.ContactEmail(content.Fields, customer.CustomerEmail);
                if (string.IsNullOrWhiteSpace(phone))
                    throw new InternalAppException(409, "Khách hàng chưa có số điện thoại hợp lệ để xác minh.");
                if (email is null || !ReviewLink.IsValidEmailAddress(email))
                    throw new InternalAppException(409, "Khách hàng chưa có email hợp lệ để nhận báo giá.");
                version.ContractVersionIslocked = true;
                version.ContractVersionLockeddate = now;
                version.ContractVersionLockedbyemployeeid = checked((int)actor.Id);
                version.ContractVersionSnapshothash = quotation
                    ? await db
                        .FileStorages.AsNoTracking()
                        .Where(f => f.FileStorageObjecttype == "CONTRACT_VERSION" && f.FileStorageObjectid == version.ContractVersionId)
                        .OrderByDescending(f => f.FileStorageFileid)
                        .Select(f => f.FileStorageSha256)
                        .FirstOrDefaultAsync(ct)
                        ?? throw new InternalAppException(409, "Quotation workbook is missing.")
                    : SnapshotHash.Compute(snapshot.FieldValue);
                // REJECTED rows keep their status: CK_ReviewRequest_Followup only allows a follow-up decision on REJECTED.
                if (latest?.ContractReviewRequestStatus == ContractReviewStatus.ChangesRequested)
                {
                    latest.ContractReviewRequestStatus = ContractReviewStatus.Superseded;
                    latest.UpdatedAt = now;
                }
                var message = InternalDraftPolicy.Text(request.Message, NoteLimits.MaxLength);
                var review = new ContractReviewRequest
                {
                    ContractDocumentId = documentId,
                    ContractVersionId = version.ContractVersionId,
                    ContractReviewRequestDocumentHash = version.ContractVersionSnapshothash,
                    PreviousReviewRequestId = latest?.ContractReviewRequestId,
                    CustomerId = customerId,
                    ContractReviewRequestMessage = message.Length == 0 ? null : message,
                    SentByEmployeeId = actor.Id,
                    SentAt = now,
                    ContractReviewRequestStatus = ContractReviewStatus.Sent,
                    CreatedAt = now,
                };
                db.ContractReviewRequests.Add(review);
                doc.ContractDocumentStatus = ContractDocumentStatus.Negotiating;
                doc.UpdatedDate = now;
                await db.SaveChangesAsync(ct);
                createdReviewId = review.ContractReviewRequestId;
                foreach (
                    var comment in await db
                        .ContractNegotiationComments.Where(c =>
                            c.ContractDocumentId == documentId
                            && c.ContractVersionId == version.ContractVersionId
                            && c.ContractReviewRequestId == null
                        )
                        .ToListAsync(ct)
                )
                    comment.ContractReviewRequestId = review.ContractReviewRequestId;
                ReviewData.Audit(db, "SEND_REVIEW", "CONTRACT_REVIEW_REQUEST", review.ContractReviewRequestId, "EMPLOYEE", actor.Id, now);
                if (portalLoginRequired)
                {
                    await db.SaveChangesAsync(ct);
                    return null;
                }
                var token = await NewLink(documentId, version.ContractVersionId, phone, actor.Id, expires, now, ct);
                await db.SaveChangesAsync(ct);
                return new LinkMail(
                    review.ContractReviewRequestId,
                    email,
                    customer.CustomerDisplayName,
                    doc.ContractDocumentName,
                    token,
                    expires,
                    review.ContractReviewRequestMessage,
                    quotation
                );
            },
            ct
        );
        var sent = mail is not null
            ? await mailer.Send(mail, PortalUrl, ct)
            : customerMail is not null
                && await customerMail.Send(
                    documentId,
                    quotation ? "Có báo giá mới chờ bạn xem" : "Có hợp đồng mới chờ bạn xem",
                    $"Công ty đã gửi {(quotation ? "báo giá" : "hợp đồng")} để bạn xem và phản hồi. Đăng nhập Cổng khách hàng bằng số điện thoại và mật khẩu của bạn để xem, góp ý hoặc đồng ý."
                        + (
                            string.IsNullOrWhiteSpace(request.Message)
                                ? ""
                                : $"\nLời nhắn của nhân viên: {InternalDraftPolicy.Text(request.Message, NoteLimits.MaxLength)}"
                        ),
                    ct,
                    documentLabel: quotation ? "Báo giá" : "Hợp đồng",
                    requestedReviewId: createdReviewId
                );
        return (await Summaries(documentId, ct)).First() with { LinkEmailSent = sent };
    }

    /// <summary>Replaces the link of an open review: for a lost or failed email, or to give the customer a new deadline. The old link stops working.</summary>
    public async Task<ReviewSummary> ResendLink(long reviewId, ResendLinkRequest request, InternalUser actor, CancellationToken ct)
    {
        var mail = await ReviewData.InTransaction(
            db,
            async () =>
            {
                var now = DateTime.UtcNow;
                var expires = ReviewLink.Expiry(request.LinkExpiresAt, now)
                    ?? throw new ArgumentException("Chọn thời gian hết hạn link sau thời điểm hiện tại.");
                var review = await db.ContractReviewRequests.SingleOrDefaultAsync(r => r.ContractReviewRequestId == reviewId, ct)
                    ?? throw new InternalAppException(404, "Không tìm thấy lần gửi.");
                var doc = await OwnedDocument(review.ContractDocumentId, actor, ct);

                ReviewData.Expect(review.Rowversion, request.RowVersion);
                if (ReviewData.CanReissueLink(review.ContractReviewRequestStatus) is { } error)
                    throw new InternalAppException(409, error);
                var snapshot = await db
                    .ContractDynamicValues.AsNoTracking()
                    .SingleAsync(
                        x =>
                            x.ContractDocumentId == doc.ContractDocumentId
                            && x.ContractVersionId == review.ContractVersionId
                            && x.FieldKey == InternalRepository.SnapshotKey,
                        ct
                    );
                var content = JsonSerializer.Deserialize<DraftContent>(snapshot.FieldValue, InternalRepository.Json)!;
                var quotation = QuotationDocumentService.IsQuotationKind(content.DocumentKind);
                if (await ReviewData.HasAccount(db, review.CustomerId, ct) && !quotation)
                    throw new InternalAppException(409, "Khách đã có tài khoản: khách đăng nhập Cổng khách hàng để xem, không dùng link.");
                if (quotation)
                {
                    var latest = await Latest(doc.ContractDocumentId, ct);
                    var isCurrentVersion = doc.ContractDocumentCurrentVersionId == review.ContractVersionId;
                    if (
                        QuotationReviewLinkPolicy.CanResend(
                            review.ContractReviewRequestStatus,
                            latest?.ContractReviewRequestId == reviewId,
                            isCurrentVersion
                        ) is
                        { } quotationError
                    )
                        throw new InternalAppException(409, quotationError);
                    QuotationReviewLinkPolicy.ValidateExpiry(expires, now);
                }
                if (content.DirectorOrigin == true)
                {
                    if (!InternalDraftService.DirectorOwns(actor, doc.EmployeeId, content))
                        throw new InternalAppException(403, "Chỉ Sếp tạo hồ sơ gia hạn này được gửi lại link.");
                }
                else if (await InternalRepository.IsOfficeOrigin(content, doc.ContractDocumentId, db, ct))
                {
                    if (!actor.CanCheck || actor.Id != doc.EmployeeId)
                        throw new InternalAppException(403, "Chỉ Hành chính phụ trách hợp đồng này được gửi lại link.");
                }
                else if (!quotation)
                {
                    if (!actor.CanWrite)
                        throw new InternalAppException(403, "Chỉ kinh doanh được gửi lại link.");
                    await approval.RequireApproved(doc.ContractDocumentId, review.ContractVersionId, ct);
                }
                var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.CustomerId == review.CustomerId, ct);
                if (quotation && !actor.CanWrite && !actor.CanManageAll && actor.Username != "sysadmin")
                    throw new InternalAppException(403, "Not permitted to resend quotation.");
                var email = quotation ? customer.CustomerEmail?.Trim() : ReviewLink.ContactEmail(content.Fields, customer.CustomerEmail);
                var phone = quotation
                    ? PhoneNumber.Normalize(customer.CustomerPersonalPhone)
                    : ReviewLink.ContactPhone(content.Fields, customer.CustomerPersonalPhone);
                if (email is null || !ReviewLink.IsValidEmailAddress(email) || string.IsNullOrWhiteSpace(phone))
                    throw new InternalAppException(409, "Khách hàng cần có email hợp lệ và số điện thoại hợp lệ.");
                foreach (
                    var old in await db
                        .ContractAccessLinks.Where(l =>
                            l.ContractDocumentId == doc.ContractDocumentId
                            && l.ContractVersionId == review.ContractVersionId
                            && l.RevokedAt == null
                        )
                        .ToListAsync(ct)
                )
                {
                    old.RevokedAt = now;
                    old.RevokedByEmployeeId = actor.Id;
                    old.ContractAccessLinkRevocationReason = "Thay bằng link mới";
                }
                var token = await NewLink(doc.ContractDocumentId, review.ContractVersionId, phone, actor.Id, expires, now, ct);
                review.UpdatedAt = now;
                ReviewData.Audit(db, "RESEND_REVIEW_LINK", "CONTRACT_REVIEW_REQUEST", reviewId, "EMPLOYEE", actor.Id, now);
                await db.SaveChangesAsync(ct);
                return new LinkMail(
                    reviewId,
                    email,
                    customer.CustomerDisplayName,
                    doc.ContractDocumentName,
                    token,
                    expires,
                    review.ContractReviewRequestMessage,
                    quotation
                );
            },
            ct
        );
        // After commit on purpose: a failed email leaves the review open and the sale resends from the panel.
        var sent = await mailer.Send(mail, PortalUrl, ct);
        var documentId = await db
            .ContractReviewRequests.Where(r => r.ContractReviewRequestId == reviewId)
            .Select(r => r.ContractDocumentId)
            .SingleAsync(ct);
        return (await Summaries(documentId, ct)).Single(r => r.Id == reviewId) with { LinkEmailSent = sent };
    }

    /// <returns>The raw token, which exists only here and in the email. The phone is frozen with the link.</returns>
    private async Task<string> NewLink(
        long documentId,
        long versionId,
        string phone,
        long actor,
        DateTime expires,
        DateTime now,
        CancellationToken ct
    )
    {
        var verify = new ContractPhoneVerify
        {
            ContractDocumentId = documentId,
            ContractPhoneVerifyPhoneSource = "CONTRACT",
            ContractPhoneVerifyPhoneNumberNormalized = phone,
            ContractPhoneVerifyReason = "Xác nhận khách xem hồ sơ qua link email",
            CreatedByEmployeeid = actor,
            CreatedAt = now,
        };
        db.ContractPhoneVerifies.Add(verify);
        await db.SaveChangesAsync(ct);
        var token = ReviewLink.NewToken();
        db.ContractAccessLinks.Add(
            new ContractAccessLink
            {
                ContractDocumentId = documentId,
                ContractVersionId = versionId,
                ContractAccessLinkVerificationPhoneId = verify.ContractPhoneVerifyId,
                ContractAccessLinkTokenhash = ReviewLink.Hash(token),
                CreatedByEmployeeId = actor,
                CreatedAt = now,
                ExpiresAt = expires,
            }
        );
        return token;
    }

    public async Task<List<ReviewSummary>> Reviews(long documentId, InternalUser actor, CancellationToken ct)
    {
        await OwnedDocument(documentId, actor, ct);
        return await Summaries(documentId, ct);
    }

    public async Task<List<DraftVersionHistoryItem>> VersionHistory(long documentId, InternalUser actor, CancellationToken ct)
    {
        var doc = await OwnedDocument(documentId, actor, ct);
        var currentVersionId = doc.ContractDocumentCurrentVersionId;
        return await db
            .ContractVersions.AsNoTracking()
            .Where(v => v.ContractDocumentId == documentId)
            .OrderByDescending(v => v.ContractVersionVersionNo)
            .Select(v => new DraftVersionHistoryItem(
                v.ContractVersionId,
                v.ContractVersionVersionNo,
                ContractVersionNotes.Display(v.ContractVersionChangenote),
                v.ContractVersionCreatedDate,
                v.ContractVersionId == currentVersionId,
                v.ContractVersionIslocked,
                v.ContractVersionSnapshothash
            ))
            .ToListAsync(ct);
    }

    public async Task<InternalApprovalState?> InternalApproval(long documentId, InternalUser actor, CancellationToken ct)
    {
        await OwnedDocument(documentId, actor, ct);
        var request = await db
            .ContractApprovalRequests.AsNoTracking()
            .Where(x => x.ContractDocumentId == documentId && x.InternalStage == null && x.ContractReviewRequestId != null)
            .OrderByDescending(x => x.ContractApprovalRequestId)
            .Select(x => new
            {
                x.ContractApprovalRequestId,
                x.ContractApprovalRequestStatus,
                x.SubmittedAt,
                x.ContractApprovalRequestDecisioncomment,
                x.ApprovalWorkflowId,
            })
            .FirstOrDefaultAsync(ct);
        if (request is null)
            return null;
        var workflowName = await db
            .ApprovalWorkflows.AsNoTracking()
            .Where(x => x.ApprovalWorkflowId == request.ApprovalWorkflowId)
            .Select(x => x.ApprovalWorkflowName)
            .FirstOrDefaultAsync(ct)
            ?? "Kiểm tra nội bộ";
        var currentVersionId = await db
            .ContractDocuments.AsNoTracking()
            .Where(d => d.ContractDocumentId == documentId)
            .Select(d => d.ContractDocumentCurrentVersionId)
            .SingleAsync(ct);
        var signingStarted =
            currentVersionId.HasValue
            && await db
                .ContractElectronicSignatures.AsNoTracking()
                .AnyAsync(x => x.ContractDocumentId == documentId && x.ContractVersionId == currentVersionId.Value, ct);
        return new(
            request.ContractApprovalRequestId,
            request.ContractApprovalRequestStatus,
            request.SubmittedAt,
            workflowName,
            request.ContractApprovalRequestDecisioncomment,
            signingStarted
        );
    }

    public async Task<InternalApprovalState> ResolveInternalApproval(
        long documentId,
        InternalApprovalDecisionRequest request,
        InternalUser actor,
        CancellationToken ct
    )
    {
        var state = await ReviewData.InTransaction(
            db,
            async () =>
            {
                // Hành chính checks the version the customer agreed to; Sếp only signs afterwards.
                if (!actor.CanCheck)
                    throw new InternalAppException(403, "Chỉ Hành chính duyệt bản chốt sau khi khách đồng ý.");
                var doc = await OwnedDocument(documentId, actor, ct);
                var approval = await db
                    .ContractApprovalRequests.Where(x =>
                        x.ContractDocumentId == documentId && x.InternalStage == null && x.ContractReviewRequestId != null
                    )
                    .OrderByDescending(x => x.ContractApprovalRequestId)
                    .FirstOrDefaultAsync(ct)
                    ?? throw new InternalAppException(404, "Không tìm thấy yêu cầu phê duyệt.");
                if (approval.ContractApprovalRequestStatus != 0 || doc.ContractDocumentStatus != ContractDocumentStatus.PendingApproval)
                    throw new InternalAppException(409, "Yêu cầu phê duyệt đã được xử lý hoặc hồ sơ không còn chờ duyệt.");
                if (doc.ContractDocumentCurrentVersionId != approval.ContractVersionId)
                    throw new InternalAppException(409, "Yêu cầu phê duyệt không còn trên phiên bản hiện hành.");
                if (
                    approval.ContractReviewRequestId is not long reviewId
                    || !await db.ContractReviewRequests.AnyAsync(
                        r =>
                            r.ContractReviewRequestId == reviewId
                            && r.ContractDocumentId == documentId
                            && r.ContractVersionId == approval.ContractVersionId
                            && r.ContractReviewRequestStatus == ContractReviewStatus.Approved,
                        ct
                    )
                )
                    throw new InternalAppException(409, "Khách chưa đồng ý đúng phiên bản đang chờ phê duyệt.");

                var comment = InternalDraftPolicy.Text(request.Comment, NoteLimits.MaxLength);
                if (!request.Approve && comment.Length == 0)
                    throw new ArgumentException("Vui lòng ghi rõ lý do từ chối phê duyệt.");
                var now = DateTime.UtcNow;
                approval.ContractApprovalRequestStatus = request.Approve ? 1 : 2;
                approval.ContractApprovalRequestResolvedAt = now;
                approval.ResolvedByEmployeeId = actor.Id;
                approval.ContractApprovalRequestDecisioncomment = comment.Length == 0 ? null : comment;
                doc.ContractDocumentStatus = request.Approve ? ContractDocumentStatus.PendingSignature : ContractDocumentStatus.Negotiating;
                doc.UpdatedDate = now;
                if (!request.Approve)
                {
                    var version = await db.ContractVersions.SingleAsync(v => v.ContractVersionId == approval.ContractVersionId, ct);
                    version.ContractVersionIslocked = false;
                    version.ContractVersionLockeddate = null;
                    version.ContractVersionLockedbyemployeeid = null;
                    version.ContractVersionSnapshothash = null;
                }
                ReviewData.Audit(
                    db,
                    request.Approve ? "INTERNAL_APPROVAL_APPROVED" : "INTERNAL_APPROVAL_REJECTED",
                    "CONTRACT_APPROVAL_REQUEST",
                    approval.ContractApprovalRequestId,
                    "EMPLOYEE",
                    actor.Id,
                    now
                );
                await db.SaveChangesAsync(ct);
                if (request.Approve)
                    await ReviewData.Notify(
                        db,
                        doc,
                        $"final-check:{approval.ContractApprovalRequestId}:sign",
                        "READY_TO_SIGN",
                        "Hợp đồng chờ Sếp ký",
                        $"Hành chính đã duyệt bản chốt {doc.ContractDocumentCode} · {doc.ContractDocumentName}"
                            + (comment.Length > 0 ? $". Ghi chú: {comment}" : ""),
                        await ReviewData.WithPermission(db, "contract.approve", ct),
                        now,
                        ct
                    );
                var workflowName = await db
                    .ApprovalWorkflows.AsNoTracking()
                    .Where(x => x.ApprovalWorkflowId == approval.ApprovalWorkflowId)
                    .Select(x => x.ApprovalWorkflowName)
                    .FirstOrDefaultAsync(ct)
                    ?? "Kiểm tra nội bộ";
                return new InternalApprovalState(
                    approval.ContractApprovalRequestId,
                    approval.ContractApprovalRequestStatus,
                    approval.SubmittedAt,
                    workflowName,
                    approval.ContractApprovalRequestDecisioncomment,
                    false
                );
            },
            ct
        );
        // After the commit: tell the customer the company's decision on the version they agreed to.
        if (customerMail is not null)
            await customerMail.Send(
                documentId,
                state.Status == 1 ? "Hợp đồng đã được công ty duyệt, chuẩn bị ký" : "Hợp đồng cần chỉnh sửa thêm",
                state.Status == 1
                    ? "Công ty đã duyệt phiên bản bạn đồng ý. Hợp đồng chuyển sang bước ký; bạn sẽ nhận email khi đến lượt mình ký."
                    : "Công ty cần chỉnh sửa thêm phiên bản bạn đã đồng ý. Nhân viên sẽ gửi phiên bản mới để bạn xem lại.",
                ct
            );
        return state;
    }

    public async Task<DraftRecord> CreateVersion(long documentId, NewVersionRequest request, InternalUser actor, CancellationToken ct)
    {
        await ReviewData.InTransaction(
            db,
            async () =>
            {
                var doc = await OwnedDocument(documentId, actor, ct);
                await RequireDraftEditor(doc, actor, ct);
                ReviewData.Expect(doc.RowVersion, request.RowVersion);
                var current = await db
                    .ContractVersions.AsNoTracking()
                    .SingleAsync(v => v.ContractVersionId == doc.ContractDocumentCurrentVersionId, ct);
                var latest = await Latest(documentId, ct);
                if (
                    ContractReviewPolicy.CanCreateVersion(
                        doc.ContractDocumentStatus,
                        latest?.ContractReviewRequestStatus,
                        latest?.ContractReviewRequestFollowupDecision,
                        current.ContractVersionIslocked
                    ) is
                    { } error
                )
                    throw new InternalAppException(409, error);
                var now = DateTime.UtcNow;
                var note = InternalDraftPolicy.Text(request.ChangeNote, NoteLimits.MaxLength);
                var next = new ContractVersion
                {
                    ContractDocumentId = documentId,
                    ContractTemplateId = current.ContractTemplateId,
                    ContractVersionVersionNo =
                        await db
                            .ContractVersions.Where(v => v.ContractDocumentId == documentId)
                            .MaxAsync(v => v.ContractVersionVersionNo, ct) + 1,
                    ContractVersionChangenote = ContractVersionNotes.ForWorking(
                        note.Length == 0 ? "Phiên bản mới sau phản hồi của khách" : note
                    ),
                    ContractVersionSubtotal = current.ContractVersionSubtotal,
                    ContractVersionTotaldiscount = current.ContractVersionTotaldiscount,
                    ContractVersionTotalvat = current.ContractVersionTotalvat,
                    ContractVersionTotalamount = current.ContractVersionTotalamount,
                    ContractVersionCurrencycode = current.ContractVersionCurrencycode,
                    ContractVersionEffectiveDate = current.ContractVersionEffectiveDate,
                    ContractVersionExpireDate = current.ContractVersionExpireDate,
                    ContractVersionCreatedDate = now,
                };
                db.ContractVersions.Add(next);
                await db.SaveChangesAsync(ct);
                var from = current.ContractVersionId;
                foreach (
                    var x in await db
                        .ContractDocumentItems.AsNoTracking()
                        .Where(x => x.ContractDocumentId == documentId && x.ContractVersionId == from)
                        .ToListAsync(ct)
                )
                {
                    x.ContractDocumentItemId = 0;
                    x.ContractVersionId = next.ContractVersionId;
                    db.ContractDocumentItems.Add(x);
                }
                var termMap = new Dictionary<long, ContractTerm>();
                foreach (
                    var x in await db
                        .ContractTerms.AsNoTracking()
                        .Where(x => x.ContractDocumentId == documentId && x.ContractVersionId == from)
                        .ToListAsync(ct)
                )
                {
                    var oldId = x.ContractTermTermid;
                    x.ContractTermTermid = 0;
                    x.ContractVersionId = next.ContractVersionId;
                    x.CreatedAt = now;
                    x.UpdatedAt = null;
                    db.ContractTerms.Add(x);
                    termMap[oldId] = x;
                }
                await db.SaveChangesAsync(ct);
                foreach (
                    var x in await db
                        .ContractPaymentMilestones.AsNoTracking()
                        .Where(x => x.ContractDocumentId == documentId && x.ContractVersionId == from)
                        .ToListAsync(ct)
                )
                {
                    x.ContractPaymentMilestoneId = 0;
                    x.ContractVersionId = next.ContractVersionId;
                    x.ContractTermId = termMap[x.ContractTermId].ContractTermTermid;
                    x.InvoiceId = null;
                    x.ContractPaymentMilestonePaymentstatus = 0;
                    x.ContractPaymentMilestonePaidat = null;
                    x.ContractPaymentMilestonePaidbyemployeeid = null;
                    x.ContractPaymentMilestoneAnchordate = null;
                    if (x.ContractPaymentMilestoneDueanchor != 3)
                        x.ContractPaymentMilestoneDuedate = null;
                    x.CreatedAt = now;
                    x.UpdatedAt = null;
                    db.ContractPaymentMilestones.Add(x);
                }
                foreach (
                    var x in await db
                        .ContractNegotiationComments.AsNoTracking()
                        .Where(x =>
                            x.ContractDocumentId == documentId && x.ContractVersionId == from && x.ContractNegotiationCommentState == 0
                        )
                        .ToListAsync(ct)
                )
                {
                    db.ContractNegotiationComments.Add(
                        new()
                        {
                            ContractDocumentId = documentId,
                            ContractVersionId = next.ContractVersionId,
                            ContractNegotiationCommentTermid =
                                x.ContractNegotiationCommentTermid is { } oldTerm && termMap.TryGetValue(oldTerm, out var mapped)
                                    ? checked((int)mapped.ContractTermTermid)
                                    : null,
                            ContractNegotiationCommentCarriedforwardfromcommentid = checked((int)x.ContractNegotiationCommentId),
                            ContractNegotiationCommentCarriedforwardfromversionid = checked((int)from),
                            ContractNegotiationCommentSource = x.ContractNegotiationCommentSource,
                            ContractNegotiationCommentContent = x.ContractNegotiationCommentContent,
                            ContractNegotiationCommentSection = x.ContractNegotiationCommentSection,
                            AuthorCustomerId = x.AuthorCustomerId,
                            RecordedByEmployeeId = x.RecordedByEmployeeId,
                            CreatedAt = now,
                        }
                    );
                }
                foreach (
                    var x in await db
                        .ContractDynamicValues.AsNoTracking()
                        .Where(x => x.ContractDocumentId == documentId && x.ContractVersionId == from)
                        .ToListAsync(ct)
                )
                {
                    x.ContractDynamicValueId = 0;
                    x.ContractVersionId = next.ContractVersionId;
                    if (x.FieldKey == InternalRepository.SnapshotKey)
                    {
                        var content = JsonSerializer.Deserialize<DraftContent>(x.FieldValue, InternalRepository.Json)!;
                        content.UseTimesNewRoman = true;
                        x.FieldValue = JsonSerializer.Serialize(content, InternalRepository.Json);
                    }
                    db.ContractDynamicValues.Add(x);
                }
                doc.ContractDocumentCurrentVersionId = next.ContractVersionId;
                doc.UpdatedDate = now;
                ReviewData.Audit(db, "CREATE_VERSION", "CONTRACT_DOCUMENTS", documentId, "EMPLOYEE", actor.Id, now);
                await db.SaveChangesAsync(ct);
                return 0;
            },
            ct
        );
        return (await drafts.Draft(documentId, ct))!;
    }

    public Task<ReviewSummary> Followup(long reviewId, FollowupRequest request, InternalUser actor, CancellationToken ct) =>
        ReviewData.InTransaction(
            db,
            async () =>
            {
                var review = await db.ContractReviewRequests.SingleOrDefaultAsync(r => r.ContractReviewRequestId == reviewId, ct)
                    ?? throw new InternalAppException(404, "Không tìm thấy lần gửi.");
                var doc = await OwnedDocument(review.ContractDocumentId, actor, ct);
                await RequireDraftEditor(doc, actor, ct);
                ReviewData.Expect(review.Rowversion, request.RowVersion);
                if (doc.ContractDocumentStatus != ContractDocumentStatus.Rejected)
                    throw new InternalAppException(409, "Hồ sơ không ở trạng thái chờ quyết định sau khi khách từ chối.");
                int status;
                try
                {
                    status = ContractReviewPolicy.Followup(
                        review.ContractReviewRequestStatus,
                        review.ContractReviewRequestFollowupDecision,
                        request.Decision ?? ""
                    );
                }
                catch (InvalidOperationException e)
                {
                    throw new InternalAppException(409, e.Message);
                }
                var now = DateTime.UtcNow;
                var note = InternalDraftPolicy.Text(request.Note, NoteLimits.MaxLength);
                review.ContractReviewRequestFollowupDecision = request.Decision;
                review.ContractReviewRequestFollowupNote = note.Length == 0 ? null : note;
                review.FollowupDecidedByEmployeeId = actor.Id;
                review.FollowupDecidedAt = now;
                review.UpdatedAt = now;
                doc.ContractDocumentStatus = status;
                doc.UpdatedDate = now;
                ReviewData.Audit(db, "REVIEW_FOLLOWUP_" + request.Decision, "CONTRACT_REVIEW_REQUEST", reviewId, "EMPLOYEE", actor.Id, now);
                await db.SaveChangesAsync(ct);
                return (await Summaries(doc.ContractDocumentId, ct)).Single(r => r.Id == reviewId);
            },
            ct
        );

    public async Task<ReviewComment> EmployeeComment(long reviewId, CommentInput input, InternalUser actor, CancellationToken ct)
    {
        var review = await db.ContractReviewRequests.AsNoTracking().SingleOrDefaultAsync(r => r.ContractReviewRequestId == reviewId, ct)
            ?? throw new InternalAppException(404, "Không tìm thấy lần gửi.");
        await OwnedDocument(review.ContractDocumentId, actor, ct);
        var comment = await ReviewData.NewComment(db, review, input, ct);
        comment.RecordedByEmployeeId = actor.Id;
        comment.ContractNegotiationCommentSource = "InternalNote";
        await db.SaveChangesAsync(ct);
        var result = (await ReviewData.Comments(db, [reviewId], ct))[reviewId].Single(c => c.Id == comment.ContractNegotiationCommentId);
        // The customer sees staff comments on the portal; an email tells them there is an answer.
        if (customerMail is not null)
            await customerMail.Send(
                review.ContractDocumentId,
                input.ParentCommentId is null ? "Nhân viên có ghi chú mới về hợp đồng" : "Nhân viên đã trả lời góp ý của bạn",
                $"{(result.TermTitle is { } part ? part + ": " : "")}{(result.Content.Length > 500 ? result.Content[..500] + "…" : result.Content)}",
                ct
            );
        return result;
    }

    public async Task ResolveComment(long commentId, InternalUser actor, CancellationToken ct)
    {
        var comment = await db.ContractNegotiationComments.SingleOrDefaultAsync(c => c.ContractNegotiationCommentId == commentId, ct)
            ?? throw new InternalAppException(404, "Không tìm thấy góp ý.");
        await OwnedDocument(comment.ContractDocumentId, actor, ct);
        comment.ContractNegotiationCommentState = 1;
        comment.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A prospect gets a portal account only after both sides signed: login is the phone, the temporary password goes by email.</summary>
    public Task<ResetTemporaryPasswordResult> CreateCustomerAccount(long customerId, InternalUser actor, CancellationToken ct) =>
        IssuePassword(customerId, actor, true, ct);

    public Task<ResetTemporaryPasswordResult> ResetTemporaryPassword(long customerId, InternalUser actor, CancellationToken ct) =>
        IssuePassword(customerId, actor, false, ct);

    private async Task<ResetTemporaryPasswordResult> IssuePassword(long customerId, InternalUser actor, bool create, CancellationToken ct)
    {
        if (!actor.CanManageAll && !actor.CanCheck)
            throw new InternalAppException(403, "Chỉ phòng Hành chính - Pháp chế và Ban Giám Đốc mới có quyền cấp tài khoản khách hàng.");
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.CustomerId == customerId && c.CustomerStatus == 1, ct)
            ?? throw new InternalAppException(404, "Không tìm thấy khách hàng.");
        var hasAccount = await ReviewData.HasAccount(db, customerId, ct);
        if (create && hasAccount)
            throw new InternalAppException(409, "Khách đã có tài khoản. Dùng “Cấp lại mật khẩu tạm” nếu khách chưa đăng nhập được.");
        if (!create && !hasAccount)
            throw new InternalAppException(409, "Khách chưa có tài khoản. Tạo tài khoản sau khi hai bên đã ký hợp đồng.");
        // Also for a customer who set a password of their own and forgot it: they must change the new temporary one.
        customer.CustomerPersonalPhoneVerifiedAt = null;
        var docs = db.ContractDocuments.AsNoTracking().Where(d => d.CustomerId == customerId && d.TenantId == null);
        var signed = docs.Where(d =>
            d.ContractDocumentStatus == ContractDocumentStatus.Signed || d.ContractDocumentStatus == ContractDocumentStatus.Completed
        );
        if (
            create
            && !await signed.AnyAsync(ct)
            && !await db.ContractReviewRequests.AnyAsync(
                r => r.CustomerId == customerId && r.ContractReviewRequestStatus == ContractReviewStatus.Approved,
                ct
            )
        )
            throw new InternalAppException(409, "Khách cần đồng ý hợp đồng trước khi tạo tài khoản.");
        var phone = PhoneNumber.Normalize(customer.CustomerPersonalPhone)
            ?? throw new InternalAppException(409, "Khách hàng chưa có số điện thoại hợp lệ.");
        // Same address the contract emails went to: the latest (signed first) contract's customer email, else the customer's own.
        var latest = await (await signed.AnyAsync(ct) ? signed : docs)
            .OrderByDescending(d => d.UpdatedDate ?? d.CreatedDate)
            .Select(d => new { d.ContractDocumentId, d.ContractDocumentCurrentVersionId })
            .FirstOrDefaultAsync(ct);
        var snapshot = latest is null
            ? null
            : await db
                .ContractDynamicValues.AsNoTracking()
                .Where(v =>
                    v.ContractDocumentId == latest.ContractDocumentId
                    && v.ContractVersionId == latest.ContractDocumentCurrentVersionId
                    && v.FieldKey == InternalRepository.SnapshotKey
                )
                .Select(v => v.FieldValue)
                .FirstOrDefaultAsync(ct);
        var fields = snapshot is null ? [] : JsonSerializer.Deserialize<DraftContent>(snapshot, InternalRepository.Json)?.Fields ?? [];
        var email = ReviewLink.ContactEmail(fields, customer.CustomerEmail)
            ?? throw new InternalAppException(409, "Khách chưa có email hợp lệ để nhận tài khoản. Cập nhật email khách hàng trước.");
        var now = DateTime.UtcNow;
        var since = now.AddHours(-1);
        var key = customerId.ToString();
        if (
            await db.AuditLogs.CountAsync(
                a =>
                    a.EntityName == "CUSTOMER"
                    && a.EntityId == key
                    && a.CreatedAt > since
                    && (a.ActionType == ReviewData.AccountCreatedAction || a.ActionType == ReviewData.PasswordResetAction),
                ct
            ) >= 3
        )
            throw new InternalAppException(429, "Đã cấp mật khẩu tạm 3 lần trong 1 giờ. Thử lại sau.");
        var password = TemporaryPassword.Generate(); // never logged; only in the email (and shown in Development when the email fails)
        customer.CustomerPasswordHash = new PasswordHasher<Customer>().HashPassword(customer, password);
        customer.UpdatedAt = now;
        customer.UpdatedBy = actor.Id;
        ReviewData.Audit(
            db,
            create ? ReviewData.AccountCreatedAction : ReviewData.PasswordResetAction,
            "CUSTOMER",
            customerId,
            "EMPLOYEE",
            actor.Id,
            now
        );
        await db.SaveChangesAsync(ct);
        // After the save on purpose: a failed email leaves the account in place and staff use “Cấp lại mật khẩu tạm”.
        var sent =
            customerMail is not null
            && await customerMail.SendAccount(
                email,
                customer.CustomerDisplayName,
                phone,
                password,
                smsOptions?.Value.TemporaryPasswordHours ?? 24,
                create,
                ct
            );
        var disclose = environment?.IsDevelopment() == true && !sent;
        return new(sent, ReviewLink.MaskEmail(email), disclose ? phone : null, disclose ? password : null);
    }

    /// <summary>Someone who only approves and signs (the Sếp) changes a contract only when it is a renewal they made.</summary>
    private async Task RequireDraftEditor(ContractDocument doc, InternalUser actor, CancellationToken ct)
    {
        if (actor.CanWrite || actor.CanCheck || actor.CanManageTemplates)
            return;
        var raw = await db
            .ContractDynamicValues.AsNoTracking()
            .Where(x =>
                x.ContractDocumentId == doc.ContractDocumentId
                && x.ContractVersionId == doc.ContractDocumentCurrentVersionId
                && x.FieldKey == InternalRepository.SnapshotKey
            )
            .Select(x => x.FieldValue)
            .SingleOrDefaultAsync(ct);
        var content = raw is null ? null : JsonSerializer.Deserialize<DraftContent>(raw, InternalRepository.Json);
        if (content is null || !InternalDraftService.DirectorOwns(actor, doc.EmployeeId, content))
            throw new InternalAppException(403, "Bạn chỉ có quyền xem và duyệt hồ sơ.");
    }

    private async Task<ContractDocument> OwnedDocument(long id, InternalUser actor, CancellationToken ct)
    {
        var doc = await db.ContractDocuments.SingleOrDefaultAsync(d => d.ContractDocumentId == id && d.TenantId == null, ct)
            ?? throw new InternalAppException(404, "Không tìm thấy hồ sơ.");
        InternalDraftService.RequireAccess(actor, doc.EmployeeId);
        return doc;
    }

    private Task<ContractReviewRequest?> Latest(long documentId, CancellationToken ct) =>
        db
            .ContractReviewRequests.Where(r => r.ContractDocumentId == documentId)
            .OrderByDescending(r => r.ContractReviewRequestId)
            .FirstOrDefaultAsync(ct);

    private async Task<List<ReviewSummary>> Summaries(long documentId, CancellationToken ct)
    {
        var rows = await (
            from r in db.ContractReviewRequests.AsNoTracking()
            join v in db.ContractVersions on r.ContractVersionId equals v.ContractVersionId
            join e in db.Employees on r.SentByEmployeeId equals e.EmployeeId
            where r.ContractDocumentId == documentId
            orderby r.ContractReviewRequestId descending
            select new
            {
                r,
                v.ContractVersionVersionNo,
                e.EmployeeDisplayName,
            }
        ).ToListAsync(ct);
        var comments = await ReviewData.Comments(db, rows.Select(x => x.r.ContractReviewRequestId).ToList(), ct);
        var links = await db
            .ContractAccessLinks.AsNoTracking()
            .Where(l => l.ContractDocumentId == documentId && l.RevokedAt == null)
            .ToDictionaryAsync(l => l.ContractVersionId, l => l.ExpiresAt, ct);
        return rows.Select(x => new ReviewSummary(
                x.r.ContractReviewRequestId,
                x.r.ContractVersionId,
                x.ContractVersionVersionNo,
                x.r.ContractReviewRequestStatus,
                x.r.SentAt,
                x.EmployeeDisplayName,
                x.r.ContractReviewRequestMessage,
                x.r.FirstViewedAt,
                x.r.ContractReviewRequestCustomerNote,
                x.r.RespondedAt,
                x.r.ContractReviewRequestFollowupDecision,
                x.r.ContractReviewRequestFollowupNote,
                x.r.FollowupDecidedAt,
                Convert.ToBase64String(x.r.Rowversion),
                comments.GetValueOrDefault(x.r.ContractReviewRequestId) ?? [],
                links.TryGetValue(x.r.ContractVersionId, out var expires) ? expires : null
            ))
            .ToList();
    }
}

public sealed class CustomerPortalRepository(MasterDbContext db, IOptions<EsmsOptions> options, CustomerContractMailer? accountMail = null)
    : ICustomerPortalRepository
{
    private static readonly PasswordHasher<Customer> Hasher = new();
    private static readonly Customer Dummy = new();
    private static readonly string DummyHash = Hasher.HashPassword(Dummy, Guid.NewGuid().ToString("N"));

    public async Task<CustomerSession?> Login(string phone, string password, CancellationToken ct)
    {
        var normalized = PhoneNumber.Normalize(phone);
        var customer = normalized is null
            ? null
            : await db.Customers.FirstOrDefaultAsync(c => c.CustomerPersonalPhone == normalized && c.CustomerStatus == 1, ct);
        if (customer is null)
        {
            Hasher.VerifyHashedPassword(Dummy, DummyHash, password);
            return null;
        } // same cost as a real check
        if (Hasher.VerifyHashedPassword(customer, customer.CustomerPasswordHash, password) == PasswordVerificationResult.Failed)
            return null;
        var now = DateTime.UtcNow;
        if (customer.CustomerPersonalPhoneVerifiedAt is null)
        {
            var issued = await ReviewData.PasswordIssuedAt(db, customer.CustomerId, ct);
            if (issued is null || issued < now.AddHours(-options.Value.TemporaryPasswordHours))
                throw new InternalAppException(403, "Mật khẩu tạm đã hết hạn, liên hệ nhân viên phụ trách.", "TEMP_PASSWORD_EXPIRED");
        }
        customer.CustomerLastLoginAt = now;
        await db.SaveChangesAsync(ct);
        return new(customer.CustomerId, customer.CustomerDisplayName, customer.CustomerPersonalPhoneVerifiedAt is null);
    }

    public async Task<ReviewLinkAccess> OpenLink(string? token, CancellationToken ct)
    {
        var hash = ReviewLink.IsToken(token) ? ReviewLink.Hash(token!) : null;
        // shortcut: CONTRACT_ACCESS_LINK has no index on the token hash, so this scans; add one if the table grows large.
        var row = hash is null
            ? null
            : await (
                from l in db.ContractAccessLinks.AsNoTracking()
                join p in db.ContractPhoneVerifies on l.ContractAccessLinkVerificationPhoneId equals p.ContractPhoneVerifyId
                join r in db.ContractReviewRequests
                    on new { l.ContractDocumentId, l.ContractVersionId } equals new { r.ContractDocumentId, r.ContractVersionId }
                join d in db.ContractDocuments on l.ContractDocumentId equals d.ContractDocumentId
                join c in db.Customers on r.CustomerId equals c.CustomerId
                where l.ContractAccessLinkTokenhash == hash && l.RevokedAt == null && d.TenantId == null && c.CustomerStatus == 1
                select new ReviewLinkAccess(
                    l.ContractAccessLinkId,
                    r.ContractReviewRequestId,
                    r.CustomerId,
                    p.ContractPhoneVerifyPhoneNumberNormalized,
                    l.ExpiresAt,
                    d.ContractDocumentType == QuotationDocumentService.DocumentType
                )
            ).FirstOrDefaultAsync(ct);
        if (row is null)
            throw new InternalAppException(404, "Link không hợp lệ hoặc đã được thay bằng link mới.", "LINK_INVALID");
        if (row.ExpiresAt <= DateTime.UtcNow)
            throw new InternalAppException(410, "Link đã hết hạn. Liên hệ nhân viên phụ trách để nhận link mới.", "LINK_EXPIRED");
        return row;
    }

    public async Task<ReviewLinkAccess> ActiveLink(long reviewId, InternalUser actor, CancellationToken ct)
    {
        var review = await db.ContractReviewRequests.AsNoTracking().SingleOrDefaultAsync(r => r.ContractReviewRequestId == reviewId, ct)
            ?? throw new InternalAppException(404, "Không tìm thấy lần gửi.");
        var owner = await db
            .ContractDocuments.AsNoTracking()
            .Where(d => d.ContractDocumentId == review.ContractDocumentId && d.TenantId == null)
            .Select(d => (long?)d.EmployeeId)
            .SingleOrDefaultAsync(ct)
            ?? throw new InternalAppException(404, "Không tìm thấy hồ sơ.");
        InternalDraftService.RequireAccess(actor, owner);
        if (ReviewData.CanReissueLink(review.ContractReviewRequestStatus) is { } error)
            throw new InternalAppException(409, error);
        var link = await (
            from l in db.ContractAccessLinks.AsNoTracking()
            join p in db.ContractPhoneVerifies on l.ContractAccessLinkVerificationPhoneId equals p.ContractPhoneVerifyId
            join d in db.ContractDocuments on l.ContractDocumentId equals d.ContractDocumentId
            where
                l.ContractDocumentId == review.ContractDocumentId && l.ContractVersionId == review.ContractVersionId && l.RevokedAt == null
            orderby l.ContractAccessLinkId descending
            select new ReviewLinkAccess(
                l.ContractAccessLinkId,
                reviewId,
                review.CustomerId,
                p.ContractPhoneVerifyPhoneNumberNormalized,
                l.ExpiresAt,
                d.ContractDocumentType == QuotationDocumentService.DocumentType
            )
        ).FirstOrDefaultAsync(ct);
        if (link is null || link.ExpiresAt <= DateTime.UtcNow)
            throw new InternalAppException(409, "Link của khách đã hết hạn. Bấm Gửi lại link để gửi link mới, rồi gửi lại mã nếu cần.");
        ReviewData.Audit(db, "RESEND_REVIEW_OTP", "CONTRACT_REVIEW_REQUEST", reviewId, "EMPLOYEE", actor.Id, DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        return link;
    }

    public Task<bool> LinkActive(long reviewId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return (
            from r in db.ContractReviewRequests
            join l in db.ContractAccessLinks
                on new { r.ContractDocumentId, r.ContractVersionId } equals new { l.ContractDocumentId, l.ContractVersionId }
            where r.ContractReviewRequestId == reviewId && l.RevokedAt == null && l.ExpiresAt > now
            select l
        ).AnyAsync(ct);
    }

    public async Task RecordLinkVerified(ReviewLinkAccess link, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var row = await db.ContractAccessLinks.SingleAsync(l => l.ContractAccessLinkId == link.LinkId, ct);
        row.ActivatedAt ??= now;
        ReviewData.Audit(db, "REVIEW_LINK_OTP_VERIFIED", "CONTRACT_REVIEW_REQUEST", link.ReviewId, "CUSTOMER", link.CustomerId, now);
        await db.SaveChangesAsync(ct);
    }

    public Task<CustomerSession?> Get(long customerId, CancellationToken ct) =>
        db
            .Customers.AsNoTracking()
            .Where(c => c.CustomerId == customerId && c.CustomerStatus == 1)
            .Select(c => new CustomerSession(c.CustomerId, c.CustomerDisplayName, c.CustomerPersonalPhoneVerifiedAt == null))
            .FirstOrDefaultAsync(ct);

    public async Task ChangePassword(long customerId, CustomerChangePasswordInput input, CancellationToken ct)
    {
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.CustomerId == customerId && c.CustomerStatus == 1, ct)
            ?? throw new InternalAppException(401, "Vui lòng đăng nhập.");
        if (
            string.IsNullOrEmpty(input.CurrentPassword)
            || input.CurrentPassword.Length > 200
            || Hasher.VerifyHashedPassword(customer, customer.CustomerPasswordHash, input.CurrentPassword)
                == PasswordVerificationResult.Failed
        )
            throw new ArgumentException("Mật khẩu hiện tại không đúng.");
        if (!CustomerPasswordRules.IsValid(input.NewPassword))
            throw new ArgumentException(CustomerPasswordRules.Message);
        if (input.NewPassword == input.CurrentPassword)
            throw new ArgumentException("Mật khẩu mới phải khác mật khẩu hiện tại.");
        var now = DateTime.UtcNow;
        customer.CustomerPasswordHash = Hasher.HashPassword(customer, input.NewPassword!);
        customer.CustomerPersonalPhoneVerifiedAt ??= now; // receiving the SMS proved phone ownership
        customer.UpdatedAt = now;
        ReviewData.Audit(db, "CHANGE_PASSWORD", "CUSTOMER", customerId, "CUSTOMER", customerId, now);
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<CustomerContractNotice>> Notices(long customerId, CancellationToken ct)
    {
        var since = DateTime.UtcNow.AddDays(-60);
        var reviews = await (
            from r in db.ContractReviewRequests.AsNoTracking()
            join d in db.ContractDocuments.AsNoTracking() on r.ContractDocumentId equals d.ContractDocumentId
            where r.CustomerId == customerId && d.TenantId == null
            select new
            {
                Id = r.ContractReviewRequestId,
                r.ContractDocumentId,
                r.ContractVersionId,
                Status = r.ContractReviewRequestStatus,
                r.SentAt,
                r.FirstViewedAt,
                d.ContractDocumentType,
                Name = (d.ContractDocumentCode ?? "") + " · " + d.ContractDocumentName,
            }
        ).ToListAsync(ct);
        if (reviews.Count == 0)
            return [];
        var ids = reviews.Select(r => r.Id).ToList();
        var docs = reviews.Select(r => r.ContractDocumentId).Distinct().ToList();
        var byId = reviews.ToDictionary(r => r.Id);
        var notices = new List<CustomerContractNotice>();

        // 1. A version waiting for the customer (the email with the link is sent too).
        foreach (var r in reviews.Where(r => r.Status is ContractReviewStatus.Sent or ContractReviewStatus.Viewed))
        {
            var quotation = r.ContractDocumentType == QuotationDocumentService.DocumentType;
            var item = quotation ? "Báo giá" : "Hợp đồng";
            notices.Add(
                new(
                    $"sent:{r.Id}",
                    quotation ? "NEW_QUOTATION" : "NEW_CONTRACT",
                    r.FirstViewedAt is null ? $"{item} mới cần xem" : $"{item} chờ bạn phản hồi",
                    r.Name,
                    r.Id,
                    r.SentAt
                )
            );
        }

        // 2. Staff comments and answers on the customer's reviews (copies carried to a new version are not new).
        foreach (
            var c in await db
                .ContractNegotiationComments.AsNoTracking()
                .Where(c =>
                    c.ContractReviewRequestId != null
                    && ids.Contains(c.ContractReviewRequestId.Value)
                    && c.RecordedByEmployeeId != null
                    && c.ContractNegotiationCommentCarriedforwardfromcommentid == null
                    && c.CreatedAt >= since
                )
                .Select(c => new
                {
                    c.ContractNegotiationCommentId,
                    Review = c.ContractReviewRequestId!.Value,
                    c.ContractNegotiationCommentContent,
                    c.ContractNegotiationCommentParentcommentid,
                    c.CreatedAt,
                })
                .ToListAsync(ct)
        )
            notices.Add(
                new(
                    $"reply:{c.ContractNegotiationCommentId}",
                    "STAFF_REPLY",
                    c.ContractNegotiationCommentParentcommentid is null ? "Nhân viên có ghi chú mới" : "Nhân viên đã trả lời góp ý của bạn",
                    $"{byId[c.Review].Name}: {(c.ContractNegotiationCommentContent.Length > 200 ? c.ContractNegotiationCommentContent[..200] + "…" : c.ContractNegotiationCommentContent)}",
                    c.Review,
                    c.CreatedAt
                )
            );

        // 3. The company's decision on the version the customer agreed to.
        foreach (
            var a in await db
                .ContractApprovalRequests.AsNoTracking()
                .Where(a =>
                    a.InternalStage == null
                    && a.ContractReviewRequestId != null
                    && ids.Contains(a.ContractReviewRequestId.Value)
                    && a.ContractApprovalRequestStatus != 0
                    && a.ContractApprovalRequestResolvedAt >= since
                )
                .Select(a => new
                {
                    a.ContractApprovalRequestId,
                    Review = a.ContractReviewRequestId!.Value,
                    a.ContractApprovalRequestStatus,
                    a.ContractApprovalRequestResolvedAt,
                })
                .ToListAsync(ct)
        )
            notices.Add(
                a.ContractApprovalRequestStatus == 1
                    ? new(
                        $"approved:{a.ContractApprovalRequestId}",
                        "COMPANY_APPROVED",
                        "Công ty đã duyệt hợp đồng, chuẩn bị ký",
                        byId[a.Review].Name,
                        a.Review,
                        a.ContractApprovalRequestResolvedAt!.Value
                    )
                    : new(
                        $"returned:{a.ContractApprovalRequestId}",
                        "COMPANY_RETURNED",
                        "Hợp đồng cần chỉnh sửa thêm",
                        byId[a.Review].Name + ". Nhân viên sẽ gửi phiên bản mới.",
                        a.Review,
                        a.ContractApprovalRequestResolvedAt!.Value
                    )
            );

        // 4. Signatures: the company signed (now the customer's turn), then the customer signed (done).
        var agreed = reviews
            .Where(r => r.Status == ContractReviewStatus.Approved)
            .GroupBy(r => (r.ContractDocumentId, r.ContractVersionId))
            .ToDictionary(g => g.Key, g => g.Max(r => r.Id));
        foreach (
            var s in await db
                .ContractElectronicSignatures.AsNoTracking()
                .Where(s => docs.Contains(s.ContractDocumentId) && s.ContractElectronicStatus == 1 && s.ContractElectronicSignedat >= since)
                .Select(s => new
                {
                    s.ContractElectronicSignatureId,
                    s.ContractDocumentId,
                    s.ContractVersionId,
                    s.ContractElectronicPartytype,
                    s.ContractElectronicSignedat,
                })
                .ToListAsync(ct)
        )
        {
            if (!agreed.TryGetValue((s.ContractDocumentId, s.ContractVersionId), out var review))
                continue;
            notices.Add(
                s.ContractElectronicPartytype == 1
                    ? new(
                        $"company-signed:{s.ContractElectronicSignatureId}",
                        "COMPANY_SIGNED",
                        "Công ty đã ký, mời bạn ký hợp đồng",
                        byId[review].Name,
                        review,
                        s.ContractElectronicSignedat!.Value
                    )
                    : new(
                        $"signed:{s.ContractElectronicSignatureId}",
                        "SIGNED",
                        "Hợp đồng đã ký xong",
                        byId[review].Name,
                        review,
                        s.ContractElectronicSignedat!.Value
                    )
            );
        }
        return notices.Where(n => n.At >= since || n.Code == "NEW_CONTRACT").OrderByDescending(n => n.At).Take(30).ToList();
    }

    public async Task<List<CustomerReviewSummary>> Reviews(long customerId, CancellationToken ct)
    {
        var signedVersions = CustomerSigningService.CompletedVersions(db);
        var rows = await (
            from r in db.ContractReviewRequests.AsNoTracking()
            join d in db.ContractDocuments on r.ContractDocumentId equals d.ContractDocumentId
            join v in db.ContractVersions
                on new { r.ContractDocumentId, r.ContractVersionId } equals new { v.ContractDocumentId, v.ContractVersionId }
            where r.CustomerId == customerId
            let signed = signedVersions.Any(s => s.ContractDocumentId == r.ContractDocumentId && s.ContractVersionId == r.ContractVersionId)
            let parentName = (
                from rel in db.ContractDocumentRelations
                join p in db.ContractDocuments on rel.ParentDocumentId equals p.ContractDocumentId
                where rel.ChildDocumentId == d.ContractDocumentId && rel.ContractDocumentRelationType == InternalRepository.ChildRelation
                select p.ContractDocumentName
            ).FirstOrDefault()
            orderby r.SentAt descending, r.ContractReviewRequestId descending
            select new CustomerReviewSummary(
                r.ContractReviewRequestId,
                d.ContractDocumentName,
                v.ContractVersionVersionNo,
                r.ContractReviewRequestStatus,
                r.SentAt,
                r.RespondedAt,
                r.FirstViewedAt,
                signed,
                parentName,
                d.ContractDocumentType,
                db.DocumentCategories.Where(c => c.DocumentCategoryId == d.ContractDocumentType)
                    .Select(c => c.DocumentCategoryName)
                    .FirstOrDefault()
            )
        ).ToListAsync(ct);
        return rows;
    }

    public async Task<CustomerReviewDetail> Review(long customerId, long reviewId, CancellationToken ct)
    {
        var review = await Own(customerId, reviewId, ct);
        if (review.ContractReviewRequestStatus == ContractReviewStatus.Sent)
        {
            review.ContractReviewRequestStatus = ContractReviewStatus.Viewed;
            review.FirstViewedAt = DateTime.UtcNow;
            review.UpdatedAt = review.FirstViewedAt;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                review = await Own(customerId, reviewId, ct);
            } // a parallel view or response won
        }
        return await Detail(review, ct);
    }

    public async Task<ReviewComment> Comment(long customerId, long reviewId, CommentInput input, CancellationToken ct)
    {
        var review = await Own(customerId, reviewId, ct);
        if (ContractReviewPolicy.CanRespond(review.ContractReviewRequestStatus) is { } error)
            throw new InternalAppException(409, error);
        var comment = await ReviewData.NewComment(db, review, input, ct);
        comment.AuthorCustomerId = customerId;
        comment.ContractNegotiationCommentSource = "ExternalFeedback";
        await db.SaveChangesAsync(ct);
        var result = (await ReviewData.Comments(db, [reviewId], ct))[reviewId].Single(c => c.Id == comment.ContractNegotiationCommentId);
        // The Sale in charge and Hành chính see the customer's comment straight away (both may revise the contract).
        var doc = await db.ContractDocuments.AsNoTracking().SingleAsync(d => d.ContractDocumentId == review.ContractDocumentId, ct);
        await ReviewData.Notify(
            db,
            doc,
            $"comment:{comment.ContractNegotiationCommentId}",
            "CUSTOMER_COMMENT",
            $"{await ReviewData.CustomerLabel(db, customerId, ct)} góp ý hợp đồng",
            $"{doc.ContractDocumentCode}{(result.TermTitle is { } part ? " · " + part : "")}: {(result.Content.Length > 300 ? result.Content[..300] + "…" : result.Content)}",
            await ReviewData.WithPermission(db, "contract.check", ct),
            DateTime.UtcNow,
            ct
        );
        return result;
    }

    public async Task<ReviewComment> EditComment(long customerId, long reviewId, long commentId, CommentInput input, CancellationToken ct)
    {
        var (review, comment) = await OwnComment(customerId, reviewId, commentId, ct);
        var content = InternalDraftPolicy.Text(input.Content, 4000);
        if (content.Length == 0)
            throw new ArgumentException("Nhập nội dung góp ý.");
        (comment.ContractNegotiationCommentTermid, comment.ContractNegotiationCommentSection) = await ReviewData.Target(
            db,
            review,
            input,
            ct
        );
        comment.ContractNegotiationCommentContent = content;
        ReviewData.Audit(db, "EDIT_COMMENT", "CONTRACT_NEGOTIATION_COMMENT", commentId, "CUSTOMER", customerId, DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        return (await ReviewData.Comments(db, [reviewId], ct))[reviewId].Single(c => c.Id == commentId);
    }

    public async Task DeleteComment(long customerId, long reviewId, long commentId, CancellationToken ct)
    {
        var (_, comment) = await OwnComment(customerId, reviewId, commentId, ct);
        db.ContractNegotiationComments.Remove(comment);
        ReviewData.Audit(db, "DELETE_COMMENT", "CONTRACT_NEGOTIATION_COMMENT", commentId, "CUSTOMER", customerId, DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The customer may still change a comment they wrote on this version while the review is open, as long as the staff
    /// have not replied to it or marked it handled (comments carried over from the previous version are not theirs to change).
    /// </summary>
    private async Task<(ContractReviewRequest Review, ContractNegotiationComment Comment)> OwnComment(
        long customerId,
        long reviewId,
        long commentId,
        CancellationToken ct
    )
    {
        var review = await Own(customerId, reviewId, ct);
        if (ContractReviewPolicy.CanRespond(review.ContractReviewRequestStatus) is { } error)
            throw new InternalAppException(409, error);
        var comment = await db.ContractNegotiationComments.SingleOrDefaultAsync(
            c =>
                c.ContractNegotiationCommentId == commentId
                && c.ContractReviewRequestId == reviewId
                && c.AuthorCustomerId == customerId
                && c.ContractNegotiationCommentCarriedforwardfromcommentid == null,
            ct
        ) ?? throw new InternalAppException(404, "Không tìm thấy góp ý của bạn trên phiên bản này.");
        if (comment.ContractNegotiationCommentState != 0)
            throw new InternalAppException(409, "Nhân viên đã xử lý góp ý này nên không sửa hoặc xóa được.");
        if (await db.ContractNegotiationComments.AnyAsync(c => c.ContractNegotiationCommentParentcommentid == (int)commentId, ct))
            throw new InternalAppException(409, "Nhân viên đã trả lời góp ý này nên không sửa hoặc xóa được.");
        return (review, comment);
    }

    public async Task<CustomerReviewDetail> Respond(
        long customerId,
        long reviewId,
        CustomerRespondInput input,
        string? ip,
        string? userAgent,
        CancellationToken ct
    )
    {
        var account = await ReviewData.InTransaction(
            db,
            async () =>
            {
                var review = await Own(customerId, reviewId, ct);
                ReviewData.Expect(review.Rowversion, input.RowVersion);
                if (input.DocumentHash != review.ContractReviewRequestDocumentHash)
                    throw new InternalAppException(409, "Nội dung hợp đồng đã thay đổi. Tải lại trang để xem bản mới nhất.");
                var note = InternalDraftPolicy.Text(input.Note, NoteLimits.MaxLength);
                (string Review, int Document) next;
                // Only what the customer wrote on this version: comments carried over from the previous one do not count.
                var hasComments = await db.ContractNegotiationComments.AnyAsync(
                    c =>
                        c.ContractReviewRequestId == reviewId
                        && c.AuthorCustomerId == customerId
                        && c.ContractNegotiationCommentCarriedforwardfromcommentid == null,
                    ct
                );
                try
                {
                    next = ContractReviewPolicy.Respond(review.ContractReviewRequestStatus, input.Decision ?? "", note, hasComments);
                }
                catch (InvalidOperationException e)
                {
                    throw new InternalAppException(409, e.Message);
                }
                var doc = await db.ContractDocuments.SingleAsync(d => d.ContractDocumentId == review.ContractDocumentId, ct);
                var now = DateTime.UtcNow;
                // CK_ReviewRequest_NoteRequired: a change request needs a note. When the customer only left comments by section,
                // the note says so (the comments themselves are the request).
                if (note.Length == 0 && next.Review == ContractReviewStatus.ChangesRequested)
                    note =
                        $"Khách yêu cầu sửa theo {await db.ContractNegotiationComments.CountAsync(c => c.ContractReviewRequestId == reviewId && c.AuthorCustomerId == customerId
                    && c.ContractNegotiationCommentCarriedforwardfromcommentid == null, ct)} góp ý theo mục.";
                review.ContractReviewRequestStatus = next.Review;
                review.ContractReviewRequestCustomerNote = note.Length == 0 ? null : note;
                review.RespondedByCustomerId = customerId;
                review.RespondedAt = now;
                review.UpdatedAt = now;
                review.RespondedIpAddress = ip is { Length: > 45 } ? ip[..45] : ip;
                review.RespondedUserAgent = userAgent is { Length: > 1000 } ? userAgent[..1000] : userAgent;
                doc.ContractDocumentStatus = next.Document;
                doc.UpdatedDate = now;
                var approved = next.Review == ContractReviewStatus.Approved;
                (string Email, string Name, string Phone, string Password)? credentials = null;
                var directSigning = false;
                var paperSigning = false;
                if (approved)
                {
                    var raw = await db
                        .ContractDynamicValues.Where(x =>
                            x.ContractDocumentId == doc.ContractDocumentId
                            && x.ContractVersionId == review.ContractVersionId
                            && x.FieldKey == InternalRepository.SnapshotKey
                        )
                        .Select(x => x.FieldValue)
                        .SingleAsync(ct);
                    var snapshot = JsonSerializer.Deserialize<DraftContent>(raw, InternalRepository.Json)!;
                    directSigning =
                        snapshot.DirectorOrigin == true
                        || await InternalRepository.IsOfficeOrigin(snapshot, doc.ContractDocumentId, db, ct);
                    paperSigning = snapshot.PartyType == "BUSINESS";
                    if (directSigning)
                        doc.ContractDocumentStatus = ContractDocumentStatus.PendingSignature;
                    // Serialize first-time account issuance across simultaneous approvals for one customer.
                    var customer = await db
                        .Customers.FromSqlInterpolated($"SELECT * FROM CUSTOMER WITH (UPDLOCK, ROWLOCK) WHERE customer_id = {customerId}")
                        .SingleAsync(ct);
                    if (!await ReviewData.HasAccount(db, customerId, ct))
                    {
                        var password = TemporaryPassword.Generate();
                        customer.CustomerPasswordHash = new PasswordHasher<Customer>().HashPassword(customer, password);
                        customer.UpdatedAt = now;
                        ReviewData.Audit(db, ReviewData.AccountCreatedAction, "CUSTOMER", customerId, "CUSTOMER", customerId, now);
                        credentials = (
                            customer.CustomerEmail ?? "",
                            customer.CustomerDisplayName,
                            customer.CustomerPersonalPhone,
                            password
                        );
                    }
                    var workflow = await db
                        .ApprovalWorkflows.Where(w =>
                            w.ApprovalWorkflowCode == ContractReviewRepository.InternalCheckWorkflow && w.ApprovalWorkflowIsactive
                        )
                        .Select(w => (long?)w.ApprovalWorkflowId)
                        .FirstOrDefaultAsync(ct)
                        ?? throw new InvalidOperationException(
                            "Missing CONTRACT_INTERNAL_CHECK workflow; seed it in the MASTER database script."
                        );
                    db.ContractApprovalRequests.Add(
                        new ContractApprovalRequest
                        {
                            ContractDocumentId = doc.ContractDocumentId,
                            ContractVersionId = review.ContractVersionId,
                            ApprovalWorkflowId = workflow,
                            SubmittedByEmployeeId = doc.EmployeeId,
                            SubmittedAt = now,
                            ContractApprovalRequestStatus = directSigning ? 1 : 0,
                            ContractApprovalRequestResolvedAt = directSigning ? now : null,
                            ContractApprovalRequestDecisioncomment = directSigning ? "Tự động chuyển sang ký sau khi khách đồng ý." : null,
                            ContractReviewRequestId = reviewId,
                        }
                    );
                }
                // The Sale in charge and Hành chính both hear of every customer answer: an agreed version is Hành chính's turn,
                // a change request may be revised by either of them.
                var who = await ReviewData.CustomerLabel(db, customerId, ct);
                var title = next.Review switch
                {
                    ContractReviewStatus.Approved => $"{who} đã đồng ý hợp đồng — "
                        + (
                            directSigning
                                ? paperSigning
                                    ? "chờ ký giấy"
                                    : "chờ Sếp ký"
                                : "chờ Hành chính duyệt bản chốt"
                        ),
                    ContractReviewStatus.ChangesRequested => $"{who} yêu cầu sửa hợp đồng",
                    _ => $"{who} từ chối hợp đồng",
                };
                await ReviewData.Notify(
                    db,
                    doc,
                    $"review:{reviewId}:{next.Review}",
                    "REVIEW_" + next.Review,
                    title,
                    $"{doc.ContractDocumentCode} · {doc.ContractDocumentName}"
                        + (note is { Length: > 0 } ? $". Ghi chú của khách: {note}" : ""),
                    await ReviewData.WithPermission(db, directSigning && !paperSigning ? "contract.approve" : "contract.check", ct),
                    now,
                    ct
                );
                ReviewData.Audit(db, "REVIEW_" + next.Review, "CONTRACT_REVIEW_REQUEST", reviewId, "CUSTOMER", customerId, now);
                await db.SaveChangesAsync(ct);
                return credentials;
            },
            ct
        );
        if (account is { } issued && accountMail is not null)
        {
            var delivered =
                !string.IsNullOrWhiteSpace(issued.Email)
                && await accountMail.SendAccount(
                    issued.Email,
                    issued.Name,
                    issued.Phone,
                    issued.Password,
                    options.Value.TemporaryPasswordHours,
                    true,
                    ct
                );
            if (!delivered)
            {
                var doc = await db.ContractDocuments.SingleAsync(
                    d =>
                        db.ContractReviewRequests.Any(r =>
                            r.ContractReviewRequestId == reviewId && r.ContractDocumentId == d.ContractDocumentId
                        ),
                    ct
                );
                await ReviewData.Notify(
                    db,
                    doc,
                    $"review:{reviewId}:account-email",
                    "ACCOUNT_EMAIL_FAILED",
                    "Chưa gửi được email tài khoản khách",
                    "Kiểm tra email khách hàng và dùng Cấp lại mật khẩu tạm.",
                    [],
                    DateTime.UtcNow,
                    ct
                );
                await db.SaveChangesAsync(ct);
            }
        }
        db.ChangeTracker.Clear();
        return await Detail(await Own(customerId, reviewId, ct), ct);
    }

    // Always scoped by the session's customer id; another customer's review is reported as missing.
    private async Task<ContractReviewRequest> Own(long customerId, long reviewId, CancellationToken ct) =>
        await db.ContractReviewRequests.SingleOrDefaultAsync(r => r.ContractReviewRequestId == reviewId && r.CustomerId == customerId, ct)
        ?? throw new InternalAppException(404, "Không tìm thấy hợp đồng.");

    private async Task<CustomerReviewDetail> Detail(ContractReviewRequest review, CancellationToken ct)
    {
        var doc = await db.ContractDocuments.AsNoTracking().SingleAsync(d => d.ContractDocumentId == review.ContractDocumentId, ct);
        var versionNo = await db
            .ContractVersions.Where(v => v.ContractVersionId == review.ContractVersionId)
            .Select(v => v.ContractVersionVersionNo)
            .SingleAsync(ct);
        var snapshot = await db
            .ContractDynamicValues.AsNoTracking()
            .SingleAsync(
                x =>
                    x.ContractDocumentId == review.ContractDocumentId
                    && x.ContractVersionId == review.ContractVersionId
                    && x.FieldKey == InternalRepository.SnapshotKey,
                ct
            );
        var content = JsonSerializer.Deserialize<DraftContent>(snapshot.FieldValue, InternalRepository.Json)!;
        content.CustomerId = 0;
        content.TemplateId = 0; // internal ids stay internal
        var comments = await ReviewData.Comments(db, [review.ContractReviewRequestId], ct);
        var signed = await CustomerSigningService
            .CompletedVersions(db)
            .AnyAsync(v => v.ContractDocumentId == review.ContractDocumentId && v.ContractVersionId == review.ContractVersionId, ct);
        return new(
            review.ContractReviewRequestId,
            doc.ContractDocumentName,
            versionNo,
            review.ContractReviewRequestStatus,
            review.SentAt,
            review.ContractReviewRequestMessage,
            review.ContractReviewRequestCustomerNote,
            review.RespondedAt,
            review.ContractReviewRequestDocumentHash,
            Convert.ToBase64String(review.Rowversion),
            content,
            comments.GetValueOrDefault(review.ContractReviewRequestId) ?? [],
            signed,
            await Related(review, ct)
        );
    }

    /// <summary>The contract this document belongs to and the documents attached to it, each with the customer's latest review of it.</summary>
    private async Task<List<CustomerRelatedDocument>> Related(ContractReviewRequest review, CancellationToken ct)
    {
        var id = review.ContractDocumentId;
        var links = await db
            .ContractDocumentRelations.AsNoTracking()
            .Where(r =>
                r.ContractDocumentRelationType == InternalRepository.ChildRelation && (r.ParentDocumentId == id || r.ChildDocumentId == id)
            )
            .Select(r => new { r.ParentDocumentId, r.ChildDocumentId })
            .ToListAsync(ct);
        if (links.Count == 0)
            return [];
        var parentId = links.Where(l => l.ChildDocumentId == id).Select(l => (long?)l.ParentDocumentId).FirstOrDefault();
        // Siblings too: a handover record opened from the portal shows its contract and the contract's other attachments.
        if (parentId is { } p)
            links.AddRange(
                await db
                    .ContractDocumentRelations.AsNoTracking()
                    .Where(r =>
                        r.ContractDocumentRelationType == InternalRepository.ChildRelation
                        && r.ParentDocumentId == p
                        && r.ChildDocumentId != id
                    )
                    .Select(r => new { r.ParentDocumentId, r.ChildDocumentId })
                    .ToListAsync(ct)
            );
        var ids = links
            .Select(l => l.ParentDocumentId == id || l.ParentDocumentId == parentId ? l.ChildDocumentId : l.ParentDocumentId)
            .Append(parentId ?? 0)
            .Where(x => x != 0 && x != id)
            .Distinct()
            .ToList();
        var docs = await db
            .ContractDocuments.AsNoTracking()
            .Where(d =>
                ids.Contains(d.ContractDocumentId)
                && d.CustomerId == review.CustomerId
                && d.ContractDocumentStatus != ContractDocumentStatus.Cancelled
            )
            .Select(d => new
            {
                d.ContractDocumentId,
                d.ContractDocumentName,
                d.ContractDocumentType,
            })
            .ToListAsync(ct);
        var signedVersions = CustomerSigningService.CompletedVersions(db);
        var reviews = await db
            .ContractReviewRequests.AsNoTracking()
            .Where(r => ids.Contains(r.ContractDocumentId) && r.CustomerId == review.CustomerId)
            .Select(r => new
            {
                r.ContractDocumentId,
                r.ContractReviewRequestId,
                r.ContractReviewRequestStatus,
                Signed = signedVersions.Any(s =>
                    s.ContractDocumentId == r.ContractDocumentId && s.ContractVersionId == r.ContractVersionId
                ),
            })
            .ToListAsync(ct);
        var typeNames = await db
            .DocumentCategories.AsNoTracking()
            .ToDictionaryAsync(x => x.DocumentCategoryId, x => x.DocumentCategoryName, ct);
        return docs.Select(d =>
            {
                var latest = reviews.Where(r => r.ContractDocumentId == d.ContractDocumentId).MaxBy(r => r.ContractReviewRequestId);
                return new CustomerRelatedDocument(
                    d.ContractDocumentId == parentId ? "PARENT" : "ATTACHMENT",
                    d.ContractDocumentName,
                    d.ContractDocumentType,
                    latest?.ContractReviewRequestId,
                    latest?.ContractReviewRequestStatus,
                    latest?.Signed ?? false,
                    typeNames.GetValueOrDefault(d.ContractDocumentType)
                );
            })
            .OrderBy(d => d.Relation == "PARENT" ? 0 : 1)
            .ThenBy(d => d.DocumentType)
            .ToList();
    }
}

internal static class ReviewData
{
    public const string AccountCreatedAction = "CREATE_CUSTOMER_ACCOUNT",
        PasswordResetAction = "RESET_TEMP_PASSWORD";

    /// <summary>
    /// A customer has a portal account once staff issued a temporary password (by SMS before, by email now) or they set their own.
    /// Before that they are a prospect: they read and sign through the emailed link only.
    /// </summary>
    public static async Task<bool> HasAccount(MasterDbContext db, long customerId, CancellationToken ct)
    {
        return await db.Customers.AnyAsync(c => c.CustomerId == customerId && c.CustomerPersonalPhoneVerifiedAt != null, ct)
            || await PasswordIssuedAt(db, customerId, ct) is not null;
    }

    /// <summary>When the latest temporary password was issued, or null if never.</summary>
    public static async Task<DateTime?> PasswordIssuedAt(MasterDbContext db, long customerId, CancellationToken ct)
    {
        var key = customerId.ToString();
        var byEmail = await db
            .AuditLogs.Where(a =>
                a.EntityName == "CUSTOMER"
                && a.EntityId == key
                && (a.ActionType == AccountCreatedAction || a.ActionType == PasswordResetAction)
            )
            .MaxAsync(a => (DateTime?)a.CreatedAt, ct);
        var bySms = await db
            .SmsOutboxes.Where(s => s.CustomerId == customerId && s.SmsOutboxPurpose == SmsPurpose.TemporaryPassword)
            .MaxAsync(s => (DateTime?)s.CreatedAt, ct);
        return byEmail > bySms || bySms is null ? byEmail : bySms;
    }

    /// <summary>"Khách tiềm năng An" or "Khách An", for staff notifications.</summary>
    public static async Task<string> CustomerLabel(MasterDbContext db, long customerId, CancellationToken ct) =>
        (await HasAccount(db, customerId, ct) ? "Khách " : "Khách tiềm năng ")
        + await db.Customers.Where(c => c.CustomerId == customerId).Select(c => c.CustomerDisplayName).SingleAsync(ct);

    /// <summary>A prospect also signs through the link, so it can be reissued after they agree, not only while the review is open.</summary>
    public static string? CanReissueLink(string reviewStatus) =>
        reviewStatus == ContractReviewStatus.Approved ? null : ContractReviewPolicy.CanRespond(reviewStatus);

    /// <summary>Active employees whose role grants the permission (e.g. contract.check = Hành chính, contract.approve = Sếp).</summary>
    public static Task<List<long>> WithPermission(MasterDbContext db, string permission, CancellationToken ct) =>
        (
            from er in db.EmployeeRoles
            join r in db.SystemRoles on er.SystemRoleId equals r.SystemRoleId
            join rp in db.SystemRolePermissions on r.SystemRoleId equals rp.SystemRoleId
            join p in db.SystemPermissions on rp.SystemPermissionId equals p.SystemPermissionId
            join e in db.Employees on er.EmployeeId equals e.EmployeeId
            where p.SystemPermissionCode == permission && r.SystemRoleStatus == "ACTIVE" && e.EmployeeStatus == "ACTIVE"
            select er.EmployeeId
        )
            .Distinct()
            .ToListAsync(ct);

    /// <summary>
    /// One bell notification about a contract (deduplicated by event key), for the given employees and, unless told otherwise,
    /// the person in charge; the employee who caused it is left out. The internal bell polls these rows, so they appear within seconds.
    /// </summary>
    public static async Task Notify(
        MasterDbContext db,
        ContractDocument doc,
        string eventKey,
        string eventCode,
        string title,
        string body,
        IEnumerable<long> recipients,
        DateTime now,
        CancellationToken ct,
        bool includeOwner = true,
        long? except = null
    )
    {
        var people = (includeOwner ? recipients.Append(doc.EmployeeId) : recipients).Where(e => e != except).Distinct().ToList();
        if (people.Count == 0)
            return;
        if (await db.Notifications.AnyAsync(n => n.NotificationEventkey == eventKey, ct))
            return;
        var notification = new Notification
        {
            NotificationEventkey = eventKey,
            NotificationModulecode = "CONTRACT",
            NotificationEventcode = eventCode,
            NotificationSubjecttype = "CONTRACT_DOCUMENT",
            NotificationSubjectid = doc.ContractDocumentId,
            NotificationTitle = title,
            NotificationBody = body.Length > 1000 ? body[..1000] : body,
            NotificationCreatedatutc = now,
        };
        db.Notifications.Add(notification);
        await db.SaveChangesAsync(ct);
        foreach (var employee in people)
            db.NotificationRecipients.Add(
                new NotificationRecipient
                {
                    NotificationId = notification.NotificationId,
                    EmployeeId = employee,
                    NotificationRecipientCreatedatutc = now,
                }
            );
        await db.SaveChangesAsync(ct);
    }

    public static async Task<T> InTransaction<T>(MasterDbContext db, Func<Task<T>> work, CancellationToken ct)
    {
        try
        {
            return await db
                .Database.CreateExecutionStrategy()
                .ExecuteAsync(async () =>
                {
                    db.ChangeTracker.Clear();
                    await using var tx = await db.Database.BeginTransactionAsync(ct);
                    var result = await work();
                    await tx.CommitAsync(ct);
                    return result;
                });
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new InternalAppException(409, "Dữ liệu vừa được cập nhật ở nơi khác. Tải lại rồi thử lại.");
        }
    }

    /// <summary>Client rowversion must match; EF then also checks the loaded value on save.</summary>
    public static void Expect(byte[] current, string? clientRowVersion)
    {
        if (clientRowVersion is null || clientRowVersion != Convert.ToBase64String(current))
            throw new InternalAppException(409, "Dữ liệu vừa được cập nhật ở nơi khác. Tải lại rồi thử lại.");
    }

    public static void Audit(MasterDbContext db, string action, string entity, long id, string actorType, long actor, DateTime now) =>
        db.AuditLogs.Add(
            new AuditLog
            {
                ActionType = action,
                EntityName = entity,
                EntityId = id.ToString(),
                ActorType = actorType,
                ActorId = actor,
                CreatedAt = now,
            }
        );

    /// <summary>What a comment is about: one negotiable term of this version, or one other section, never both (neither = general).</summary>
    public static async Task<(int? TermId, string? Section)> Target(
        MasterDbContext db,
        ContractReviewRequest review,
        CommentInput input,
        CancellationToken ct
    )
    {
        int? termId = null;
        if (!string.IsNullOrWhiteSpace(input.TermKey))
            termId = checked(
                (int)(
                    await db
                        .ContractTerms.Where(t =>
                            t.ContractDocumentId == review.ContractDocumentId
                            && t.ContractVersionId == review.ContractVersionId
                            && t.ContractTermTermcode == input.TermKey
                            && t.ContractTermIsnegotiable
                        )
                        .Select(t => (long?)t.ContractTermTermid)
                        .FirstOrDefaultAsync(ct)
                    ?? throw new ArgumentException("Điều khoản không thuộc phiên bản này hoặc không cho phép thương lượng.")
                )
            );
        var section = termId is null && !string.IsNullOrWhiteSpace(input.Section) ? input.Section.Trim() : null;
        if (section is not null && !ContractReviewPolicy.CommentSections.ContainsKey(section))
            throw new ArgumentException("Mục góp ý không hợp lệ.");
        return (termId, section);
    }

    public static async Task<ContractNegotiationComment> NewComment(
        MasterDbContext db,
        ContractReviewRequest review,
        CommentInput input,
        CancellationToken ct
    )
    {
        var content = InternalDraftPolicy.Text(input.Content, 4000);
        if (content.Length == 0)
            throw new ArgumentException("Nhập nội dung góp ý.");
        var (termId, section) = await Target(db, review, input, ct);
        int? parentId = null;
        if (input.ParentCommentId is { } parent)
        {
            if (
                !await db.ContractNegotiationComments.AnyAsync(
                    c => c.ContractNegotiationCommentId == parent && c.ContractReviewRequestId == review.ContractReviewRequestId,
                    ct
                )
            )
                throw new ArgumentException("Góp ý được trả lời không thuộc lần gửi này.");
            parentId = checked((int)parent);
        }
        var comment = new ContractNegotiationComment
        {
            ContractDocumentId = review.ContractDocumentId,
            ContractVersionId = review.ContractVersionId,
            ContractNegotiationCommentTermid = termId,
            ContractNegotiationCommentSection = section,
            ContractNegotiationCommentParentcommentid = parentId,
            ContractNegotiationCommentContent = content,
            ContractReviewRequestId = review.ContractReviewRequestId,
            ContractNegotiationCommentState = 0,
            CreatedAt = DateTime.UtcNow,
            ContractNegotiationCommentSource = "",
        };
        db.ContractNegotiationComments.Add(comment);
        return comment;
    }

    public static async Task<Dictionary<long, List<ReviewComment>>> Comments(MasterDbContext db, List<long> reviewIds, CancellationToken ct)
    {
        var rows = await (
            from c in db.ContractNegotiationComments.AsNoTracking()
            where c.ContractReviewRequestId != null && reviewIds.Contains(c.ContractReviewRequestId.Value)
            join t in db.ContractTerms on (long?)c.ContractNegotiationCommentTermid equals t.ContractTermTermid into terms
            from t in terms.DefaultIfEmpty()
            join e in db.Employees on c.RecordedByEmployeeId equals e.EmployeeId into employees
            from e in employees.DefaultIfEmpty()
            orderby c.ContractNegotiationCommentId
            select new
            {
                c,
                TermKey = t == null ? null : t.ContractTermTermcode,
                TermTitle = t == null ? null : t.ContractTermTermtitle,
                Employee = e == null ? null : e.EmployeeDisplayName,
            }
        ).ToListAsync(ct);
        return rows.GroupBy(x => x.c.ContractReviewRequestId!.Value)
            .ToDictionary(
                g => g.Key,
                g =>
                    g.Select(x => new ReviewComment(
                            x.c.ContractNegotiationCommentId,
                            x.TermKey,
                            x.TermTitle
                                ?? (
                                    x.c.ContractNegotiationCommentSection is { } section
                                        ? ContractReviewPolicy.CommentSections.GetValueOrDefault(section)
                                        : null
                                ),
                            x.c.ContractNegotiationCommentParentcommentid,
                            x.c.ContractNegotiationCommentContent,
                            x.c.AuthorCustomerId is null ? x.Employee ?? "Nhân viên" : "Khách hàng",
                            x.c.AuthorCustomerId is not null,
                            x.c.ContractNegotiationCommentState == 1,
                            x.c.CreatedAt,
                            x.c.ContractNegotiationCommentSection,
                            x.c.ContractNegotiationCommentCarriedforwardfromcommentid != null
                        ))
                        .ToList()
            );
    }
}
