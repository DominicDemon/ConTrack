namespace ContractManagement.Domain.Entities.Master;

public sealed class ContractNumberCounter
{
    public int ContractYear { get; set; }

    /// <summary>The document type counted (026-document-number-code.sql); 0 is the old shared counter.</summary>
    public int DocumentType { get; set; }
    public long LastNumber { get; set; }
}
