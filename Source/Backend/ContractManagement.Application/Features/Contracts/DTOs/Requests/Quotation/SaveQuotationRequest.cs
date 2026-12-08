using System.ComponentModel.DataAnnotations;

namespace ContractManagement.Domains.DTOs.Requests.Quotation;

public sealed class SaveQuotationRequest
{
    [Range(1, long.MaxValue)] public long CustomerId { get; set; }
    [Required, MaxLength(300)] public string Title { get; set; } = string.Empty;
    [MaxLength(4000)] public string? Description { get; set; }
    [Required, RegularExpression("^[A-Z]{3}$")] public string CurrencyCode { get; set; } = "VND";
    [Required] public DateTime ExpirationDate { get; set; }
    [MaxLength(4000)] public string? TermsAndConditions { get; set; }
    [MaxLength(4000)] public string? InternalNotes { get; set; }
    [Range(0, 100)] public decimal DiscountRate { get; set; }
    public List<QuotationTableColumnRequest> Columns { get; set; } = [];
    public List<QuotationSectionRequest> Sections { get; set; } = [];
    [MinLength(1)] public List<SaveQuotationItemRequest> Items { get; set; } = [];
}

public sealed record QuotationTableColumnRequest(string Key, string Label);

public sealed record QuotationSectionRequest(string Key, string Title, List<QuotationTableColumnRequest> Columns);

public sealed class SaveQuotationItemRequest
{
    public long? ProductId { get; set; }
    public long? ServiceId { get; set; }
    [MaxLength(50)] public string? ProductCode { get; set; }
    [MaxLength(36)] public string? SectionKey { get; set; }
    [Required, MaxLength(300)] public string Name { get; set; } = string.Empty;
    [MaxLength(200)] public string? GroupName { get; set; }
    [MaxLength(2000)] public string? Description { get; set; }
    [Range(typeof(decimal), "0.001", "999999999999999.999")] public decimal Quantity { get; set; }
    [MaxLength(50)] public string? Unit { get; set; }
    [Range(typeof(decimal), "0", "999999999999999.99")] public decimal UnitPrice { get; set; }
    [Range(0, 100)] public decimal TaxRate { get; set; }
    public Dictionary<string, string> ColumnValues { get; set; } = [];
}

public sealed class QuotationResponseRequest
{
    [Required] public string Response { get; set; } = string.Empty;
    [MaxLength(1000)] public string? Reason { get; set; }
}

public sealed class ShareQuotationRequest
{
    [Range(1, 365)] public int ExpiresInDays { get; set; } = 14;
}
