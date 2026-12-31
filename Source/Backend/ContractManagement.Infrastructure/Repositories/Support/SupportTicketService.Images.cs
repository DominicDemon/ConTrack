using ContractManagement.Application.Common.Files;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.API.Domains.Support;

/// <summary>
/// The pictures sent with a ticket: each is a file of the file store, named by its TICKET_ATTACHMENTS row, and has its own address, so
/// a ticket read every few seconds carries only links. Tickets sent before this keep their pictures as data URLs in the state file.
/// </summary>
public sealed partial class SupportTicketService
{
    /// <summary>Start of TICKET_ATTACHMENTS.file_name_1 when it is a key of the file store.</summary>
    private const string ImageFolder = "support-images/";

    /// <summary>How a stored picture is named inside this service; readers get an address instead (<see cref="AddressImages"/>).</summary>
    private const string ImageRef = "ticket-image:";

    private sealed record StoredImage(string StorageKey, string? Name, string ContentType);

    private async Task<List<StoredImage>> StoreImagesAsync(IReadOnlyList<string> dataUrls, IReadOnlyList<string>? names)
    {
        var stored = new List<StoredImage>();
        try
        {
            for (var i = 0; i < dataUrls.Count; i++)
            {
                var (bytes, contentType) = UploadedImages.DataImage(dataUrls[i], UploadedImages.MaxSupportImageBytes, "Hình ảnh đính kèm");
                var key = $"{ImageFolder}{DateTime.UtcNow:yyyyMM}/{Guid.NewGuid():N}.{contentType["image/".Length..]}";
                // Listed before it is written: a file cut short is removed too.
                stored.Add(new StoredImage(key, names?.ElementAtOrDefault(i), contentType));
                await _files.SaveAsync(key, bytes, CancellationToken.None);
            }
            return stored;
        }
        catch
        {
            await RemoveImagesAsync(stored);
            throw;
        }
    }

    private async Task RemoveImagesAsync(IEnumerable<StoredImage> images)
    {
        foreach (var image in images)
        {
            try
            {
                await _files.DeleteAsync(image.StorageKey, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không xóa được ảnh {Key} của yêu cầu chưa lưu.", image.StorageKey);
            }
        }
    }

    private static TicketAttachment AttachmentOf(long messageId, StoredImage image)
    {
        const int longest = 950;
        return new TicketAttachment
        {
            TicketMessageId = messageId,
            FileName1 = image.StorageKey,
            FileName2 = image.Name?.Length > longest ? image.Name[..longest] : image.Name,
            MimeType = image.ContentType,
            UploadedAt = DateTime.UtcNow,
        };
    }

    private static List<string> ImageRefs(IEnumerable<TicketAttachment> attachments) =>
        attachments
            .Where(a => a.FileName1?.StartsWith(ImageFolder, StringComparison.Ordinal) == true)
            .Select(a => ImageRef + a.TicketAttachmentId)
            .ToList();

    /// <summary>Turns the stored pictures of a ticket into addresses its reader can open; pictures kept as data URLs stay as they are.</summary>
    private static void AddressImages(SupportTicketDto ticket, string api)
    {
        string Address(string url) =>
            url.StartsWith(ImageRef, StringComparison.Ordinal) ? $"{api}/{ticket.TicketSupportId}/images/{url[ImageRef.Length..]}" : url;

        ticket.AttachmentUrls = ticket.AttachmentUrls.ConvertAll(Address);
        foreach (var message in ticket.Messages)
        {
            message.AttachmentUrls = message.AttachmentUrls.ConvertAll(Address);
            if (message.TicketMessageAttachmentUrl is { } first)
                message.TicketMessageAttachmentUrl = Address(first);
        }
    }

    public async Task<(byte[] Bytes, string ContentType)?> GetImageAsync(
        SupportTicketDto ticket,
        long imageId,
        CancellationToken cancellationToken = default
    )
    {
        // The ticket is as its reader sees it: only pictures of messages shown to them.
        var address = $"/{ticket.TicketSupportId}/images/{imageId}";
        if (!ticket.Messages.SelectMany(m => m.AttachmentUrls).Any(url => url.EndsWith(address, StringComparison.Ordinal)))
            return null;
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterDbContext>();
        var row = await db.TicketAttachments.AsNoTracking().FirstOrDefaultAsync(a => a.TicketAttachmentId == imageId, cancellationToken);
        if (row?.FileName1?.StartsWith(ImageFolder, StringComparison.Ordinal) != true)
            return null;
        var bytes = await _files.ReadAsync(row.FileName1, cancellationToken);
        if (bytes is null)
        {
            _logger.LogError("Mất tệp ảnh {Key} của ticket {Ticket}.", row.FileName1, ticket.TicketCode);
            return null;
        }
        return (bytes, UploadedImages.Detect(bytes) ?? "application/octet-stream");
    }
}
