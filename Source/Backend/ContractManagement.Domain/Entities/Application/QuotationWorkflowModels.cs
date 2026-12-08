namespace ContractManagement.Infrastructure.Persistence.Application.Models;

/// <summary>Immutable business identity for a quotation and its version history.</summary>
public sealed class QuotationRecord
{
    public int Id { get; set; }
    public long CustomerId { get; set; }
    public string Number { get; set; } = string.Empty;
    public long CreatedByEmployeeId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public int? CurrentVersionId { get; set; }
    public ICollection<QuotationVersionRecord> Versions { get; set; } = new List<QuotationVersionRecord>();
}

/// <summary>Customer-facing quotation content is frozen once it is sent.</summary>
public sealed class QuotationVersionRecord
{
    public int Id { get; set; }
    public int QuotationId { get; set; }
    public int VersionNumber { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime IssueDate { get; set; }
    public DateTime ExpirationDate { get; set; }
    public string CurrencyCode { get; set; } = "VND";
    public decimal Subtotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal GrandTotal { get; set; }
    public string? TermsAndConditions { get; set; }
    public string? InternalNotes { get; set; }
    public string? TableColumnsJson { get; set; }
    public string? SectionsJson { get; set; }
    public string Status { get; set; } = "Draft";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }
    public DateTime? ViewedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public ICollection<QuotationItemSnapshot> Items { get; set; } = new List<QuotationItemSnapshot>();
    public ICollection<QuotationAccessLink> AccessLinks { get; set; } = new List<QuotationAccessLink>();
    public QuotationCustomerResponse? CustomerResponse { get; set; }
}

public sealed class QuotationItemSnapshot
{
    public int Id { get; set; }
    public int QuotationVersionId { get; set; }
    public long? ProductId { get; set; }
    public long? ServiceId { get; set; }
    public string? ProductCode { get; set; }
    public string? SectionKey { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? GroupName { get; set; }
    public string? Description { get; set; }
    public decimal Quantity { get; set; }
    public string? Unit { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TaxRate { get; set; }
    public decimal LineTotal { get; set; }
    public string? ColumnValuesJson { get; set; }
}

public sealed class QuotationAccessLink
{
    public int Id { get; set; }
    public int QuotationVersionId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public string DeliveryStatus { get; set; } = "Pending";
    public string? DeliveryError { get; set; }
}

public sealed class QuotationCustomerResponse
{
    public int Id { get; set; }
    public int QuotationVersionId { get; set; }
    public string Response { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public DateTime RespondedAtUtc { get; set; }
}

/// <summary>Optional provenance; contracts remain valid without a quotation.</summary>
public sealed class QuotationContractOrigin
{
    public int Id { get; set; }
    public int QuotationVersionId { get; set; }
    public long ContractId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string? TermsSnapshot { get; set; }
}
