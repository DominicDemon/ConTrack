using ContractManagement.API.Common.Responses;
using ContractManagement.API.Common.Security;
using ContractManagement.API.Common.Enums;
using ContractManagement.API.Domains.DTOs.Requests.Contract;
using ContractManagement.Attributes;
using ContractManagement.Domains.DTOs.Requests.Quotation;
using ContractManagement.Domains.DTOs.Responses.Quotation;
using ContractManagement.Domains.Interfaces.Quotation;
using ContractManagement.Domains.Interfaces.Contract;
using ContractManagement.Filter;
using ContractManagement.Infrastructure.Persistence.Application;
using ContractManagement.Infrastructure.Persistence.Application.Models;
using ContractManagement.API.Domains.Email;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.API.Controllers.Quotation;

[ApiController]
[Route("api/quotations")]
[SessionAuthorize(RbacPermissions.QuotationManage)]
public sealed class QuotationWorkflowController(
    IQuotationWorkflowService service,
    DbDtctechContext db,
    IEmailTransport email,
    ILogger<QuotationWorkflowController> logger) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<QuotationWorkflowResponse>>.Ok(await service.ListAsync(ct)));

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id, CancellationToken ct) =>
        Ok(ApiResponse<QuotationWorkflowResponse>.Ok(await service.GetAsync(id, ct)));

    [HttpGet("{id:int}/versions")]
    public async Task<IActionResult> Versions(int id, CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<QuotationWorkflowResponse>>.Ok(await service.GetHistoryAsync(id, ct)));

    [HttpPost]
    public async Task<IActionResult> Create(SaveQuotationRequest request, CancellationToken ct)
    {
        var employeeId = HttpContext.Session.GetInt32("EmployeeId")
            ?? throw new UnauthorizedAccessException("KhÃ´ng xÃ¡c Ä‘á»‹nh Ä‘Æ°á»£c nhÃ¢n viÃªn Ä‘Äƒng nháº­p.");
        var result = await service.CreateAsync(request, employeeId, ct);
        return CreatedAtAction(nameof(Get), new { id = result.Id }, ApiResponse<QuotationWorkflowResponse>.Ok(result));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, SaveQuotationRequest request, CancellationToken ct) =>
        Ok(ApiResponse<QuotationWorkflowResponse>.Ok(await service.UpdateDraftAsync(id, request, ct)));

    [HttpPost("{id:int}/duplicate")]
    public async Task<IActionResult> Duplicate(int id, CancellationToken ct)
    {
        var employeeId = HttpContext.Session.GetInt32("EmployeeId")
            ?? throw new UnauthorizedAccessException("KhÃ´ng xÃ¡c Ä‘á»‹nh Ä‘Æ°á»£c nhÃ¢n viÃªn Ä‘Äƒng nháº­p.");
        return Ok(ApiResponse<QuotationWorkflowResponse>.Ok(await service.DuplicateAsync(id, employeeId, ct)));
    }

    [HttpPost("{id:int}/versions")]
    public async Task<IActionResult> CreateVersion(int id, CancellationToken ct)
    {
        var employeeId = HttpContext.Session.GetInt32("EmployeeId")
            ?? throw new UnauthorizedAccessException("KhÃ´ng xÃ¡c Ä‘á»‹nh Ä‘Æ°á»£c nhÃ¢n viÃªn Ä‘Äƒng nháº­p.");
        return Ok(ApiResponse<QuotationWorkflowResponse>.Ok(await service.CreateVersionAsync(id, employeeId, ct)));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteDraft(int id, CancellationToken ct)
    {
        await service.DeleteDraftAsync(id, ct);
        return NoContent();
    }

    [HttpPost("{id:int}/send")]
    public async Task<IActionResult> Send(int id, ShareQuotationRequest request, CancellationToken ct)
    {
        var result = await service.SendAsync(id, request, ct);
        return await DeliverAsync(id, result, ct);
    }

    [HttpPost("{id:int}/send/retry")]
    public async Task<IActionResult> RetrySend(int id, CancellationToken ct) =>
        await DeliverAsync(id, await service.RetrySendAsync(id, ct), ct);

    [HttpPost("{id:int}/revoke")]
    public async Task<IActionResult> Revoke(int id, CancellationToken ct)
    {
        await service.RevokeAsync(id, ct);
        return NoContent();
    }

    [HttpGet("{id:int}/export/docx")]
    public async Task<IActionResult> ExportDocx(int id, CancellationToken ct) =>
        File(await service.ExportDocxAsync(id, ct), "application/vnd.openxmlformats-officedocument.wordprocessingml.document", $"quotation-{id}.docx");

    [HttpGet("{id:int}/export/xlsx")]
    public async Task<IActionResult> ExportXlsx(int id, CancellationToken ct) =>
        File(await service.ExportXlsxAsync(id, ct), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"quotation-{id}.xlsx");

    private async Task<IActionResult> DeliverAsync(int id, QuotationShareResponse result, CancellationToken ct)
    {
        var link = $"{Request.Scheme}://{Request.Host}/public/quotations/{Uri.EscapeDataString(result.AccessUrl)}";
        var quotation = await service.GetAsync(id, ct);
        var address = await db.TblCustomers.AsNoTracking().Where(x => x.CustomerId == quotation.CustomerId)
            .Select(x => x.CustomerEmail).SingleOrDefaultAsync(ct);
        var delivered = false;
        string? deliveryError = null;
        if (!string.IsNullOrWhiteSpace(address))
        {
            try
            {
                var safeTitle = System.Net.WebUtility.HtmlEncode(quotation.Title);
                var safeLink = System.Net.WebUtility.HtmlEncode(link);
                await email.SendAsync(new EmailMessage(
                    address,
                    $"BÃ¡o giÃ¡ {quotation.Number} tá»« ConTrack",
                    $"KÃ­nh gá»­i QuÃ½ khÃ¡ch,\n\nMá»i QuÃ½ khÃ¡ch xem bÃ¡o giÃ¡ {quotation.Number} ({quotation.Title}) táº¡i: {link}\nLiÃªn káº¿t cÃ³ hiá»‡u lá»±c Ä‘áº¿n {result.ExpiresAtUtc:dd/MM/yyyy HH:mm} UTC.\n\nViá»‡c Ä‘á»“ng Ã½ bÃ¡o giÃ¡ khÃ´ng thay tháº¿ chá»¯ kÃ½ há»£p Ä‘á»“ng.",
                    $"<p>KÃ­nh gá»­i QuÃ½ khÃ¡ch,</p><p>Má»i QuÃ½ khÃ¡ch xem bÃ¡o giÃ¡ <strong>{safeTitle}</strong> táº¡i liÃªn káº¿t riÃªng dÆ°á»›i Ä‘Ã¢y:</p><p><a href=\"{safeLink}\">Xem bÃ¡o giÃ¡ {System.Net.WebUtility.HtmlEncode(quotation.Number)}</a></p><p>LiÃªn káº¿t cÃ³ hiá»‡u lá»±c Ä‘áº¿n {result.ExpiresAtUtc:dd/MM/yyyy HH:mm} UTC.</p><p>Viá»‡c Ä‘á»“ng Ã½ bÃ¡o giÃ¡ khÃ´ng thay tháº¿ chá»¯ kÃ½ há»£p Ä‘á»“ng.</p>"), ct);
                delivered = true;
            }
            catch (Exception exception)
            {
                deliveryError = exception.Message;
                logger.LogWarning(exception, "Quotation email delivery failed for quotation {QuotationId}", id);
            }
        }
        else deliveryError = "KhÃ¡ch hÃ ng chÆ°a cÃ³ email trong há»“ sÆ¡.";
        await service.RecordDeliveryAsync(result.AccessUrl, delivered, deliveryError, ct);
        var response = result with
        {
            AccessUrl = link,
            DeliveryStatus = delivered ? "Delivered" : "Failed",
            DeliveryError = deliveryError
        };
        return Ok(ApiResponse<QuotationShareResponse>.Ok(response,
            delivered ? "ÄÃ£ gá»­i email bÃ¡o giÃ¡ cho khÃ¡ch hÃ ng." : "ÄÃ£ táº¡o liÃªn káº¿t nhÆ°ng chÆ°a gá»­i Ä‘Æ°á»£c email; hÃ£y kiá»ƒm tra email khÃ¡ch hÃ ng vÃ  thá»­ gá»­i láº¡i."));
    }
}

[ApiController]
[Route("api/quotations")]
[SessionAuthorize(RbacPermissions.QuotationManage)]
public sealed class QuotationContractController(
    IQuotationWorkflowService quotationService,
    IContractService contractService,
    DbDtctechContext db) : ControllerBase
{
    [HttpGet("contracts/{contractId:int}/quotation-origin")]
    public async Task<IActionResult> GetContractQuotationOrigin(int contractId, CancellationToken ct)
    {
        var origin = await (from link in db.QuotationContractOrigins.AsNoTracking()
                            join version in db.QuotationVersions.AsNoTracking() on link.QuotationVersionId equals version.Id
                            join quotation in db.QuotationRecords.AsNoTracking() on version.QuotationId equals quotation.Id
                            where link.ContractId == contractId
                            select new { quotation.Id, quotation.Number, VersionId = version.Id,
                                version.VersionNumber, version.GrandTotal, version.CurrencyCode, link.TermsSnapshot })
            .SingleOrDefaultAsync(ct);
        return origin is null
            ? NotFound(ApiResponse<object>.Fail("Hợp đồng này không được tạo từ báo giá."))
            : Ok(ApiResponse<object>.Ok(origin));
    }

    [HttpPost("{id:int}/contract")]
    public async Task<IActionResult> CreateContractFromQuotation(int id, CreateContractRequest request, CancellationToken ct)
    {
        var quote = await quotationService.GetAsync(id, ct);
        if (quote.Status != "Accepted") return Conflict(ApiResponse<object>.Fail("Chá»‰ cÃ³ thá»ƒ táº¡o há»£p Ä‘á»“ng tá»« bÃ¡o giÃ¡ Ä‘Ã£ Ä‘Æ°á»£c khÃ¡ch Ä‘á»“ng Ã½."));

        request.CustomerId = checked((int)quote.CustomerId);
        request.SourceQuotationVersionId = quote.VersionId;
        request.Items = quote.Items.Select((item, index) => new CreateContractItemRequest
        {
            ItemType = item.ProductId.HasValue ? ContractItemType.Product : ContractItemType.Service,
            SourceProductId = item.ProductId.HasValue ? checked((int)item.ProductId.Value) : null,
            SourceServiceId = item.ServiceId.HasValue ? checked((int)item.ServiceId.Value) : null,
            ItemName = item.Name,
            ItemDescription = item.Description,
            UnitName = item.Unit,
            Quantity = item.Quantity,
            UnitPrice = item.UnitPrice,
            DiscountMode = item.DiscountAmount > 0 ? ContractItemDiscountMode.FixedAmount : ContractItemDiscountMode.None,
            FixedDiscountAmount = item.DiscountAmount,
            IsTaxable = item.TaxRate > 0,
            VatPercent = item.TaxRate,
            DisplayOrder = index
        }).ToList();

        var employeeId = HttpContext.Session.GetInt32("EmployeeId")
            ?? throw new UnauthorizedAccessException("KhÃ´ng xÃ¡c Ä‘á»‹nh Ä‘Æ°á»£c nhÃ¢n viÃªn Ä‘Äƒng nháº­p.");
        var contract = await contractService.CreateAsync(request, employeeId);
        return Ok(ApiResponse<object>.Ok(new { contract.ContractId, quotationId = id, quotationVersionId = quote.VersionId }));
    }
}

[ApiController]
[Route("public/quotations/{token}")]
[PublicCustomerAccess]
[AllowWithoutTenant]
public sealed class PublicQuotationController(IQuotationWorkflowService service) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(string token, CancellationToken ct)
    {
        SetPrivateHeaders();
        return Ok(ApiResponse<PublicQuotationResponse>.Ok(await service.GetPublicAsync(token, ct)));
    }

    [HttpPost("response")]
    public async Task<IActionResult> Respond(string token, QuotationResponseRequest request, CancellationToken ct)
    {
        SetPrivateHeaders();
        await service.RespondAsync(token, request, ct);
        return NoContent();
    }

    private void SetPrivateHeaders()
    {
        Response.Headers.CacheControl = "no-store, no-cache";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["Referrer-Policy"] = "no-referrer";
    }
}
