using System;
using System.Collections.Generic;

namespace ContractManagement.Domain.Entities.Master;

public partial class ContractDocument
{
    public long ContractDocumentId { get; set; }

    public long? ContractDocumentCurrentVersionId { get; set; }

    public string? TenantId { get; set; }

    public long? CustomerId { get; set; }

    public long EmployeeId { get; set; }

    public long ContractTemplateId { get; set; }

    public string? ContractDocumentCode { get; set; }

    public string ContractDocumentName { get; set; } = null!;

    public int ContractDocumentType { get; set; }

    public int ContractDocumentStatus { get; set; }

    public DateTime CreatedDate { get; set; }

    public DateTime? UpdatedDate { get; set; }

    /// <summary>Paper copies printed; null = not tracked (028-paper-copies.sql).</summary>
    public int? PrintedCopies { get; set; }

    /// <summary>Copies the customer must send back.</summary>
    public int? ExpectedReturnCopies { get; set; }

    public int SentCopies { get; set; }

    public DateOnly? SentDate { get; set; }

    public int ReturnedCopies { get; set; }

    public DateOnly? ReturnedDate { get; set; }

    /// <summary>Days after sending by which the copies are expected back; null = 7 (029-paper-return-deadline.sql).</summary>
    public int? ReturnDays { get; set; }

    /// <summary>Papers sent with the contract (stored as JSON).</summary>
    public List<ContractManagement.Domain.Internal.PaperItem>? PaperItems { get; set; }

    public byte[] RowVersion { get; set; } = null!;
}
