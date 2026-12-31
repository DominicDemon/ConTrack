namespace ContractManagement.API.Domains.Support;

public sealed class SupportTicketStoreState
{
    public int NextMessageId { get; set; } = 1000;
    public int NextNotificationId { get; set; } = 100;
    public List<SupportTicketDto> Tickets { get; set; } = [];
    public List<AdminNotificationDto> AdminNotifications { get; set; } = [];
    public List<CustomerNotificationDto> CustomerNotifications { get; set; } = [];

    /// <summary>Deleted tickets, kept because the images of older tickets are only in this file.</summary>
    public List<DeletedSupportTicket> DeletedTickets { get; set; } = [];
}

public sealed class DeletedSupportTicket
{
    public SupportTicketDto Ticket { get; set; } = new();
    public DateTime DeletedAt { get; set; }
    public int DeletedByEmployeeId { get; set; }
    public string DeletedByName { get; set; } = string.Empty;
}
