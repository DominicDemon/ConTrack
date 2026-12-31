namespace ContractManagement.Domain.Entities.Master;

/// <summary>TICKET_ATTACHMENTS: one picture sent with a ticket message.</summary>
public class TicketAttachment
{
    public long TicketAttachmentId { get; set; }

    public long? TicketMessageId { get; set; }

    /// <summary>Its key in the file store ("support-images/…"). Rows of older tickets have only the file name here; those bytes are in the ticket store file.</summary>
    public string? FileName1 { get; set; }

    public string? FileName2 { get; set; }

    public string? MimeType { get; set; }

    public DateTime? UploadedAt { get; set; }
}
