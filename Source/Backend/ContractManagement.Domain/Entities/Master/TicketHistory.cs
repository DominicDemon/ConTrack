namespace ContractManagement.Domain.Entities.Master;

/// <summary>TICKET_HISTORY: who moved a support ticket from one status to another, and why.</summary>
public class TicketHistory
{
    public long TicketHistoryId { get; set; }

    public long? TicketSupportId { get; set; }

    public int? EmployeeIdStart { get; set; }

    public int? EmployeeIdFinished { get; set; }

    public int? ChangedByUserId { get; set; }

    public string? OldStatus { get; set; }

    public string? NewStatus { get; set; }

    public string? Notes { get; set; }

    public DateTime? ChangedAt { get; set; }
}
