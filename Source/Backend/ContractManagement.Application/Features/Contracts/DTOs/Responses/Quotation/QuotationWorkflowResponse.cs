using ContractManagement.Domains.DTOs.Requests.Quotation;

namespace ContractManagement.Domains.DTOs.Responses.Quotation;

public sealed record QuotationWorkflowResponse(
    int Id, string Number, long CustomerId, string? CustomerName,
    int VersionId, int VersionNumber, string Title, string? Description,
    DateTime IssueDate, DateTime ExpirationDate, string CurrencyCode,
    decimal Subtotal, decimal DiscountAmount, decimal TaxAmount, decimal GrandTotal,
    string Status, string? TermsAndConditions, string? InternalNotes,
    DateTime CreatedAtUtc, DateTime? SentAtUtc, DateTime? ViewedAtUtc,
    string? CustomerResponse, string? CustomerResponseReason, DateTime? RespondedAtUtc,
    IReadOnlyList<QuotationTableColumnRequest> Columns,
    IReadOnlyList<QuotationSectionRequest> Sections,
    IReadOnlyList<QuotationWorkflowItemResponse> Items,
    string? RelatedContractId = null,
    string? EmailDeliveryStatus = null,
    string? EmailDeliveryError = null,
    bool AccessLinkActive = false);

public sealed record QuotationWorkflowItemResponse(
    int Id, long? ProductId, long? ServiceId, string Name, string? ProductCode, string? SectionKey, string? GroupName, string? Description,
    decimal Quantity, string? Unit, decimal UnitPrice, decimal DiscountAmount,
    decimal TaxRate, decimal LineTotal, IReadOnlyDictionary<string, string> ColumnValues);

public sealed record PublicQuotationResponse(
    string Number, string? CustomerName, string Title, string? Description,
    DateTime IssueDate, DateTime ExpirationDate, string CurrencyCode,
    decimal Subtotal, decimal DiscountAmount, decimal TaxAmount, decimal GrandTotal,
    string Status, string? TermsAndConditions, IReadOnlyList<QuotationTableColumnRequest> Columns,
    IReadOnlyList<QuotationSectionRequest> Sections,
    IReadOnlyList<QuotationWorkflowItemResponse> Items);

public sealed record QuotationShareResponse(string AccessUrl, DateTime ExpiresAtUtc, string DeliveryStatus = "Pending", string? DeliveryError = null);
