namespace ContractManagement.Domain.Entities.Master;

/// <summary>TICKET_ATTACHMENTS: the picture sent with a ticket message. Large images are only named here; their bytes are in the ticket store file.</summary>
public class TicketAttachment
{
    public long TicketAttachmentId { get; set; }

    public long? TicketMessageId { get; set; }

    /// <summary>The link, or the file name when the image itself is too long for the column.</summary>
    public string? FileName1 { get; set; }

    public string? FileName2 { get; set; }

    public string? MimeType { get; set; }

    public DateTime? UploadedAt { get; set; }
}
