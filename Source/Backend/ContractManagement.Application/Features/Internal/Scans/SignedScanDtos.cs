using ContractManagement.Application.Common.Paging;
using ContractManagement.Domain.Internal.Scans;

namespace ContractManagement.Application.Features.Internal.Scans;

// The shapes of Frontend/services/scans/signed-scans/types.ts. Every status travels as text, so the
// web app does not depend on the numeric codes in the database.

public sealed record PersonRefDto(long EmployeeId, string DisplayName, string? RoleName);

public sealed record StoredScanKeywordDto(long KeywordId, string Type, string Value, int? Page, string Source);

public sealed record ScanKeywordStateDto(
    string Status,
    int? PagesRead,
    int? PageCount,
    string? LastErrorCode,
    DateTime? CompletedAt,
    IReadOnlyList<StoredScanKeywordDto> Items
);

/// <param name="Step">todo, review, upload, accepted, copies (sent and not all back), overdue or all.</param>
/// <param name="PartyType">PERSON or BUSINESS; null for both.</param>
public sealed record PaperContractQuery(
    string? Search = null,
    string? Step = null,
    string? PartyType = null,
    int Page = 1,
    string? Sort = null,
    bool Desc = false
) : ListQuery(Search, Page, Sort, Desc);

/// <summary>A row of the contract list.</summary>
public sealed record ContractListItemDto(
    long DocumentId,
    string? DocumentCode,
    string DocumentName,
    string CustomerName,
    string ContractStatus,
    decimal TotalAmount,
    long? VersionNo,
    bool SignedOnline,
    string? PaperEvidenceStatus,
    PaperCopiesDto? PaperCopies = null
)
{
    public static readonly string[] Steps = ["review", "resend", "upload", "accepted", "other"];

    /// <summary>Where the contract stands in paper signing: its copy waits to be checked, to be sent again, to be sent, or is accepted.</summary>
    public string Step =>
        PaperEvidenceStatus switch
        {
            "PendingReview" => "review",
            "Accepted" => "accepted",
            "Rejected" => "resend",
            // Signed by OTP, a person's contract still owes its copy with the red seal.
            _ => ContractStatus == "PendingSignature" || (SignedOnline && ContractStatus == "Signed") ? "upload" : "other",
        };

    /// <summary>BUSINESS (signs on paper) or PERSON (signs by OTP; listed once its stamped copy is filed).</summary>
    public string PartyType { get; init; } = ContractManagement.Domain.Internal.InternalDraftPolicy.Business;
}

/// <summary>Paper copies of a contract; null on the contract = not tracked. Also the body of POST paper-copies (totals so far).</summary>
/// <param name="ReturnDays">Days after <paramref name="SentDate"/> by which the copies are expected back.</param>
/// <param name="Items">Papers sent with the contract (invoice, power of attorney…), sent and returned with it.</param>
public sealed record PaperCopiesDto(
    int Printed,
    int ExpectedReturn,
    int Sent,
    DateOnly? SentDate,
    int Returned,
    DateOnly? ReturnedDate,
    int ReturnDays = ContractManagement.Domain.Internal.PaperCopyPolicy.DefaultReturnDays,
    IReadOnlyList<ContractManagement.Domain.Internal.PaperItem>? Items = null
);

/// <summary>A document attached to the contract (handover record, appendix…) with its own paper copies.</summary>
public sealed record AttachedPaperDto(
    long DocumentId,
    string? DocumentCode,
    string DocumentName,
    string ContractStatus,
    PaperCopiesDto? PaperCopies
);

public sealed record SignedVersionDto(long VersionId, long VersionNo, bool IsLocked, string? SignDate);

/// <summary>
/// F18 step 1: what OCR read on the paper compared with the contract. <paramref name="Result"/> is
/// Match, Mismatch, NotFound (nothing of that kind read) or Pending (OCR not done).
/// </summary>
public sealed record ContentCheckDto(string Field, string? Expected, IReadOnlyList<string> Found, string Result);

/// <summary>F18 steps 4 and 5: who checked the evidence, and the outcome.</summary>
public sealed record EvidenceReviewDto(string Result, string ReviewerName, DateTime At, string? Note);

public sealed record SignedEvidenceDto(
    long EvidenceId,
    long VersionId,
    long VersionNo,
    string Status,
    string SignDate,
    string FileName,
    string ContentType,
    long FileSizeBytes,
    int? PageCount,
    string Sha256,
    PersonRefDto UploadedBy,
    DateTime UploadedAt,
    long? SupersedesEvidenceId,
    string? SupersedeReason,
    DateTime? SupersededAt,
    string? SupersededByName,
    EvidenceReviewDto? Review,
    ScanKeywordStateDto Keywords,
    IReadOnlyList<ContentCheckDto> ContentChecks,
    bool NeedsNoteToAccept
);

public sealed record SignedEvidenceEventDto(DateTime At, string Kind, string? ActorName, long EvidenceId, string? Detail);

/// <summary>GET /api/contract-documents/{documentId}/signed-evidence</summary>
public sealed record SignedEvidenceOverviewDto(
    long DocumentId,
    string? DocumentCode,
    string DocumentName,
    string ContractStatus,
    string CustomerName,
    string? CustomerTaxCode,
    string? CustomerPhone,
    decimal TotalAmount,
    SignedVersionDto? CurrentVersion,
    bool SignedOnline,
    bool CanUpload,
    string? UploadBlockedReason,
    IReadOnlyList<SignedEvidenceDto> Evidences,
    IReadOnlyList<SignedEvidenceEventDto> History,
    /** Paper-signing steps done for the current version: TAX_CHECKED, PRINTED, SIGNED_ON_PAPER. */
    IReadOnlyList<string>? PaperSteps = null,
    PaperCopiesDto? PaperCopies = null,
    /** Documents attached to this contract, with their paper copies (only those the user may open). */
    IReadOnlyList<AttachedPaperDto>? Attachments = null
);

/// <summary>POST /api/contract-documents/{documentId}/paper-steps: ticks or unticks one paper-signing step.</summary>
public sealed record PaperStepRequest(string Step, bool Done);

public sealed record ScanSearchMatchDto(string Type, string Value, int? Page, string Source);

public sealed record ScanSearchResultDto(
    long DocumentId,
    string? DocumentCode,
    string DocumentName,
    string CustomerName,
    string ContractStatus,
    long EvidenceId,
    string EvidenceStatus,
    string SignDate,
    IReadOnlyList<ScanSearchMatchDto> Matches,
    IReadOnlyList<string> Emails
);

/// <summary>
/// A scan of an old paper contract (Hợp đồng giấy scan) whose keywords match. Found as soon as OCR has read it;
/// <see cref="ContractId"/> is set only when a contract was also made from it, which is optional.
/// </summary>
public sealed record ScannedSearchResultDto(
    long JobId,
    long FileId,
    string FileName,
    DateTime UploadedAt,
    string UploadedBy,
    long? ContractId,
    string? ContractCode,
    string? ContractName,
    string? CustomerName,
    IReadOnlyList<ScanSearchMatchDto> Matches,
    IReadOnlyList<string> Emails
);

/// <summary>
/// A contract made and signed online (CONTRACT_DOCUMENTS) found by its own data: code, name, the customer record and
/// the party details written in its current version (tax code, phone, email, company). No scan is involved.
/// </summary>
public sealed record OnlineContractSearchResultDto(
    long DocumentId,
    string? DocumentCode,
    string DocumentName,
    string CustomerName,
    string ContractStatus,
    long? VersionNo,
    DateTime UpdatedAt,
    IReadOnlyList<ScanSearchMatchDto> Matches,
    bool HasDraft = true
);

/// <summary>
/// <see cref="Items"/>: paper-signing evidence of contracts in the system; <see cref="Scans"/>: scanned old contracts;
/// <see cref="Contracts"/>: contracts made online, so one search covers paper and online contracts.
/// </summary>
public sealed record ScanSearchResponseDto(
    string Query,
    IReadOnlyList<ScanSearchResultDto> Items,
    IReadOnlyList<ScannedSearchResultDto> Scans,
    IReadOnlyList<OnlineContractSearchResultDto> Contracts
);

public sealed record SignedScanFileDto(string FileName, string ContentType, byte[] Content);
