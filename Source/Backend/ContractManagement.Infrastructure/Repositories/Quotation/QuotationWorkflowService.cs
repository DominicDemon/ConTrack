using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ContractManagement.Domains.DTOs.Requests.Quotation;
using ContractManagement.Domains.DTOs.Responses.Quotation;
using ContractManagement.Domains.Interfaces.Quotation;
using ContractManagement.Infrastructure.Persistence.Application;
using ContractManagement.Infrastructure.Persistence.Application.Models;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Domains.Services.Quotation;

public sealed class QuotationWorkflowService : IQuotationWorkflowService
{
    private static readonly QuotationTableColumnRequest[] DefaultQuotationColumns =
    [
        new("product", "Sản phẩm - Mã"), new("description", "Diễn giải"),
        new("specifications", "Thông số kỹ thuật"), new("origin", "Xuất xứ"),
        new("unit", "ĐVT"), new("quantity", "SL"), new("unitPrice", "Đơn giá"),
        new("lineTotal", "Thành tiền")
    ];

    private static readonly HashSet<string> BuiltInColumnKeys = new(StringComparer.Ordinal)
    { "product", "description", "specifications", "origin", "unit", "quantity", "unitPrice", "lineTotal", "taxRate", "discountAmount" };
    private static readonly string[] RequiredQuotationColumnKeys = ["product", "quantity", "unitPrice", "lineTotal"];

    private readonly IQuotationWorkflowStore db;

    public QuotationWorkflowService(DbDtctechContext context) : this(new ApplicationQuotationWorkflowStore(context)) { }
    public QuotationWorkflowService(IQuotationWorkflowStore store) => db = store;
    public async Task<IReadOnlyList<QuotationWorkflowResponse>> ListAsync(CancellationToken ct)
    {
        await RefreshExpiredStatusesAsync(ct);
        var roots = await db.Quotations.AsNoTracking()
            .Include(x => x.Versions).ThenInclude(x => x.Items)
            .Include(x => x.Versions).ThenInclude(x => x.AccessLinks)
            .Include(x => x.Versions).ThenInclude(x => x.CustomerResponse)
            .OrderByDescending(x => x.CreatedAtUtc).ToListAsync(ct);
        var customers = await db.CustomerNamesAsync(roots.Select(x => x.CustomerId), ct);
        return roots.Select(x => Map(x, Current(x), customers.GetValueOrDefault(x.CustomerId))).ToList();
    }

    public async Task<QuotationWorkflowResponse> GetAsync(int id, CancellationToken ct)
    {
        await RefreshExpiredStatusesAsync(ct);
        var root = await LoadRoot(id, ct);
        var customer = await db.CustomerNameAsync(root.CustomerId, ct);
        var result = Map(root, Current(root), customer);
        var versionIds = root.Versions.Select(x => x.Id).ToArray();
        var origin = await db.ContractOrigins.AsNoTracking()
            .Where(x => versionIds.Contains(x.QuotationVersionId))
            .OrderByDescending(x => x.CreatedAtUtc)
            .Select(x => (long?)x.ContractId).FirstOrDefaultAsync(ct);
        return result with { RelatedContractId = origin?.ToString() };
    }

    public async Task<IReadOnlyList<QuotationWorkflowResponse>> GetHistoryAsync(int id, CancellationToken ct)
    {
        await RefreshExpiredStatusesAsync(ct);
        var root = await LoadRoot(id, ct);
        var customer = await db.CustomerNameAsync(root.CustomerId, ct);
        return root.Versions.OrderByDescending(x => x.VersionNumber).Select(x => Map(root, x, customer)).ToList();
    }

    public async Task<QuotationWorkflowResponse> CreateAsync(SaveQuotationRequest request, long employeeId, CancellationToken ct)
    {
        ValidateRequest(request);
        await db.ValidateCatalogReferencesAsync(request, ct);
        if (!await db.CustomerExistsAsync(request.CustomerId, ct))
            throw new KeyNotFoundException("Không tìm thấy khách hàng.");

        var now = DateTime.UtcNow;
        var root = new QuotationRecord
        {
            CustomerId = request.CustomerId,
            Number = $"BG-{now:yyyyMMdd}-{Guid.NewGuid():N}"[..20].ToUpperInvariant(),
            CreatedByEmployeeId = employeeId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        var version = BuildVersion(request, now, 1);
        root.Versions.Add(version);
        db.Quotations.Add(root);
        await db.SaveChangesAsync(ct);
        root.CurrentVersionId = version.Id;
        await db.SaveChangesAsync(ct);
        return await GetAsync(root.Id, ct);
    }

    public async Task<QuotationWorkflowResponse> UpdateDraftAsync(int id, SaveQuotationRequest request, CancellationToken ct)
    {
        ValidateRequest(request);
        await db.ValidateCatalogReferencesAsync(request, ct);
        var root = await LoadRoot(id, ct);
        var version = Current(root);
        if (version.Status != "Draft") throw new InvalidOperationException("Chỉ có thể sửa phiên bản báo giá ở trạng thái Nháp.");
        if (request.CustomerId != root.CustomerId)
            throw new InvalidOperationException("Không thể đổi khách hàng của báo giá đã có lịch sử. Hãy nhân bản báo giá cho khách hàng khác.");

        root.UpdatedAtUtc = DateTime.UtcNow;
        ApplyRequest(version, request);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<QuotationWorkflowResponse> DuplicateAsync(int id, long employeeId, CancellationToken ct)
    {
        var source = await LoadRoot(id, ct);
        var current = Current(source);
        var now = DateTime.UtcNow;
        var duplicate = new QuotationRecord
        {
            CustomerId = source.CustomerId,
            Number = $"BG-{now:yyyyMMdd}-{Guid.NewGuid():N}"[..20].ToUpperInvariant(),
            CreatedByEmployeeId = employeeId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        var draft = CopyVersion(current, now, 1);
        duplicate.Versions.Add(draft);
        db.Quotations.Add(duplicate);
        await db.SaveChangesAsync(ct);
        duplicate.CurrentVersionId = draft.Id;
        await db.SaveChangesAsync(ct);
        return await GetAsync(duplicate.Id, ct);
    }

    public async Task<QuotationWorkflowResponse> CreateVersionAsync(int id, long employeeId, CancellationToken ct)
    {
        _ = employeeId;
        var root = await LoadRoot(id, ct);
        var current = Current(root);
        if (current.Status is "Draft" or "Expired") throw new InvalidOperationException("Chỉ báo giá đã gửi hoặc đã phản hồi mới tạo phiên bản mới.");
        var nextNumber = root.Versions.Max(x => x.VersionNumber) + 1;
        var previousVersionIds = root.Versions.Select(x => x.Id).ToArray();
        var previousLinks = await db.Links
            .Where(x => previousVersionIds.Contains(x.QuotationVersionId) && x.RevokedAtUtc == null)
            .ToListAsync(ct);
        foreach (var link in previousLinks) link.RevokedAtUtc = DateTime.UtcNow;
        var version = CopyVersion(current, DateTime.UtcNow, nextNumber);
        root.Versions.Add(version);
        root.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        root.CurrentVersionId = version.Id;
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task DeleteDraftAsync(int id, CancellationToken ct)
    {
        var root = await LoadRoot(id, ct);
        var current = Current(root);
        if (current.Status != "Draft" || current.SentAtUtc is not null || current.ViewedAtUtc is not null || current.CustomerResponse is not null
            || await db.Links.AnyAsync(x => x.QuotationVersionId == current.Id, ct)
            || await db.ContractOrigins.AnyAsync(x => x.QuotationVersionId == current.Id, ct))
            throw new InvalidOperationException("Chỉ có thể xóa bản Nháp hiện tại khi bản đó chưa từng gửi khách và chưa được dùng để lập hợp đồng.");

        if (root.Versions.Count == 1)
        {
            root.CurrentVersionId = null;
            await db.SaveChangesAsync(ct);
            db.Quotations.Remove(root);
            await db.SaveChangesAsync(ct);
            return;
        }

        var previous = root.Versions.Where(version => version.Id != current.Id)
            .OrderByDescending(version => version.VersionNumber).FirstOrDefault();
        if (previous is null)
            throw new InvalidOperationException("Không tìm thấy phiên bản trước để khôi phục.");

        // Remove only the unused draft and restore the last retained version as current.
        // Sent versions and their audit trail remain intact.
        root.CurrentVersionId = previous.Id;
        root.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        root.Versions.Remove(current);
        db.Versions.Remove(current);
        await db.SaveChangesAsync(ct);
    }

    public async Task<QuotationShareResponse> SendAsync(int id, ShareQuotationRequest request, CancellationToken ct)
    {
        var root = await LoadRoot(id, ct);
        var version = Current(root);
        if (version.Status != "Draft") throw new InvalidOperationException("Chỉ báo giá Nháp mới có thể gửi.");
        var now = DateTime.UtcNow;
        if (version.ExpirationDate.Date < now.Date) throw new InvalidOperationException("Ngày hết hạn phải từ hôm nay trở đi.");
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        db.Links.Add(new QuotationAccessLink
        {
            QuotationVersionId = version.Id,
            TokenHash = HashToken(token),
            CreatedAtUtc = now,
            ExpiresAtUtc = now.AddDays(request.ExpiresInDays)
        });
        version.Status = "Sent";
        version.SentAtUtc = now;
        root.UpdatedAtUtc = now;
        await db.SaveChangesAsync(ct);
        return new QuotationShareResponse(token, now.AddDays(request.ExpiresInDays));
    }

    public async Task<QuotationShareResponse> RetrySendAsync(int id, CancellationToken ct)
    {
        var root = await LoadRoot(id, ct);
        var version = Current(root);
        if (version.Status is not ("Sent" or "Viewed")
            || await db.Responses.AnyAsync(x => x.QuotationVersionId == version.Id, ct))
            throw new InvalidOperationException("Chỉ có thể gửi lại báo giá chưa được khách phản hồi.");
        var now = DateTime.UtcNow;
        var expiry = new[] { now.AddDays(14), version.ExpirationDate.Date.AddDays(1) }.Min();
        if (expiry <= now) throw new InvalidOperationException("Báo giá đã hết hạn.");
        var links = await db.Links.Where(x => x.QuotationVersionId == version.Id && x.RevokedAtUtc == null).ToListAsync(ct);
        foreach (var link in links) link.RevokedAtUtc = now;
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        db.Links.Add(new QuotationAccessLink
        {
            QuotationVersionId = version.Id, TokenHash = HashToken(token), CreatedAtUtc = now,
            ExpiresAtUtc = expiry, DeliveryStatus = "Pending"
        });
        await db.SaveChangesAsync(ct);
        return new QuotationShareResponse(token, expiry);
    }

    public async Task RevokeAsync(int id, CancellationToken ct)
    {
        var root = await LoadRoot(id, ct);
        var version = Current(root);
        if (version.Status is "Accepted" or "Rejected") throw new InvalidOperationException("Báo giá đã được khách phản hồi.");
        var now = DateTime.UtcNow;
        var links = await db.Links.Where(x => x.QuotationVersionId == version.Id && x.RevokedAtUtc == null).ToListAsync(ct);
        if (links.Count == 0) throw new InvalidOperationException("Không có liên kết đang hoạt động.");
        foreach (var link in links) link.RevokedAtUtc = now;
        await db.SaveChangesAsync(ct);
    }

    public async Task RecordDeliveryAsync(string token, bool delivered, string? error, CancellationToken ct)
    {
        var link = await db.Links.SingleAsync(x => x.TokenHash == HashToken(token), ct);
        link.DeliveryStatus = delivered ? "Delivered" : "Failed";
        link.DeliveryError = delivered ? null : error is null ? "Không có email khách hàng." : error[..Math.Min(error.Length, 1000)];
        await db.SaveChangesAsync(ct);
    }

    public async Task<PublicQuotationResponse> GetPublicAsync(string token, CancellationToken ct)
    {
        var link = await FindActiveLink(token, ct);
        if (link.ExpiresAtUtc <= DateTime.UtcNow) throw new InvalidOperationException("Liên kết báo giá đã hết hạn.");
        var version = await db.Versions.Include(x => x.Items).SingleAsync(x => x.Id == link.QuotationVersionId, ct);
        if (version.ExpirationDate.Date < DateTime.UtcNow.Date)
        {
            if (version.Status is "Sent" or "Viewed") { version.Status = "Expired"; await db.SaveChangesAsync(ct); }
            throw new InvalidOperationException("Báo giá đã hết hạn.");
        }
        if (version.Status is "Draft" or "Expired") throw new InvalidOperationException("Liên kết báo giá không còn hiệu lực.");
        if (version.Status == "Sent") { version.Status = "Viewed"; version.ViewedAtUtc = DateTime.UtcNow; await db.SaveChangesAsync(ct); }
        var root = await db.Quotations.AsNoTracking().SingleAsync(x => x.Id == version.QuotationId, ct);
        var customerName = await db.CustomerNameAsync(root.CustomerId, ct);
        var sections = ResolveStoredSections(version);
        var items = MapItems(version.Items, sections);
        return new PublicQuotationResponse(root.Number, customerName, version.Title, version.Description,
            version.IssueDate, version.ExpirationDate, version.CurrencyCode, version.Subtotal, version.DiscountAmount,
            version.TaxAmount, version.GrandTotal, version.Status, version.TermsAndConditions,
            sections[0].Columns, sections, items);
    }

    public async Task RespondAsync(string token, QuotationResponseRequest request, CancellationToken ct)
    {
        var response = request.Response.Trim();
        if (response is not ("Accepted" or "Rejected")) throw new ArgumentException("Phản hồi phải là Accepted hoặc Rejected.");
        var link = await FindActiveLink(token, ct);
        var version = await db.Versions.SingleAsync(x => x.Id == link.QuotationVersionId, ct);
        var now = DateTime.UtcNow;
        if (link.ExpiresAtUtc <= now || version.ExpirationDate.Date < now.Date)
        {
            version.Status = "Expired";
            await db.SaveChangesAsync(ct);
            throw new InvalidOperationException("Báo giá đã hết hạn.");
        }
        if (version.Status is not ("Sent" or "Viewed")) throw new InvalidOperationException("Phiên bản báo giá này không nhận phản hồi.");
        db.Responses.Add(new QuotationCustomerResponse
        {
            QuotationVersionId = version.Id,
            Response = response,
            Reason = request.Reason?.Trim(),
            RespondedAtUtc = now
        });
        version.Status = response;
        await db.SaveChangesAsync(ct);
    }

    public async Task<byte[]> ExportDocxAsync(int id, CancellationToken ct)
    {
        var quotation = await GetAsync(id, ct);
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document, true))
        {
            var main = document.AddMainDocumentPart();
            main.Document = new Document(new Body());
            var body = main.Document.Body!;
            var sections = quotation.Sections.Count > 0 ? quotation.Sections :
                [new QuotationSectionRequest("legacy", "Chi tiết báo giá", (quotation.Columns.Count > 0 ? quotation.Columns : DefaultQuotationColumns).ToList())];
            body.Append(WordParagraph("BÁO GIÁ", 30, true, JustificationValues.Center, "0", "160"));
            body.Append(WordParagraph($"Số báo giá: {quotation.Number}", 18, true, JustificationValues.Center, "0", "100"));
            body.Append(WordParagraph(quotation.Title, 24, true, JustificationValues.Center, "0", "160"));
            body.Append(WordParagraph($"Khách hàng: {quotation.CustomerName ?? quotation.CustomerId.ToString()}", 18, true, JustificationValues.Left, "0", "60"));
            body.Append(WordParagraph($"Ngày phát hành: {quotation.IssueDate:dd/MM/yyyy}    ·    Hiệu lực đến: {quotation.ExpirationDate:dd/MM/yyyy}", 16, false, JustificationValues.Left, "0", "120"));
            if (!string.IsNullOrWhiteSpace(quotation.Description)) body.Append(WordParagraph(quotation.Description, 16, false, JustificationValues.Left, "0", "180"));
            foreach (var section in sections)
            {
                body.Append(WordParagraph(section.Title, 22, true, JustificationValues.Left, "200", "80", keepNext: true));
                var columns = section.Columns;
                var widths = WordColumnWidths(columns);
                var table = new Table(new TableProperties(
                    new TableWidth { Width = "10000", Type = TableWidthUnitValues.Pct },
                    new TableLayout { Type = TableLayoutValues.Fixed },
                    new TableJustification { Val = TableRowAlignmentValues.Center },
                    new TableBorders(new TopBorder { Val = BorderValues.Single, Size = 4 }, new BottomBorder { Val = BorderValues.Single, Size = 4 },
                        new LeftBorder { Val = BorderValues.Single, Size = 4 }, new RightBorder { Val = BorderValues.Single, Size = 4 },
                        new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4 }, new InsideVerticalBorder { Val = BorderValues.Single, Size = 4 })));
                table.Append(new TableGrid(widths.Select(width => new GridColumn { Width = width.ToString(CultureInfo.InvariantCulture) })));
                var headerRow = new TableRow(new TableRowProperties(new TableHeader()));
                headerRow.Append(columns.Select((column, index) => WordCell(column.Label, widths[index], true, "087F98", JustificationValues.Center, "FFFFFF")));
                table.Append(headerRow);
                var sectionItems = quotation.Items.Where(item => item.SectionKey == section.Key).ToArray();
                foreach (var item in sectionItems)
                    table.Append(new TableRow(columns.Select((column, index) => WordCell(WordItemValue(item, column.Key, quotation.CurrencyCode), widths[index],
                        false, null, WordAlignment(column.Key)))));
                var totals = QuotationSectionPricing.Calculate(sectionItems);
                table.Append(WordSummaryRow("Tạm tính phần", totals.Subtotal, quotation.CurrencyCode, widths));
                table.Append(WordSummaryRow("Chiết khấu phân bổ", totals.Discount, quotation.CurrencyCode, widths));
                table.Append(WordSummaryRow("Cộng trước thuế", totals.Subtotal - totals.Discount, quotation.CurrencyCode, widths));
                foreach (var tax in totals.TaxBreakdown)
                    table.Append(WordSummaryRow(tax.Rate == 0 ? "VAT không chịu thuế" : $"VAT {tax.Rate:0.##}%", tax.Amount, quotation.CurrencyCode, widths));
                table.Append(WordSummaryRow("Tổng VAT", totals.Tax, quotation.CurrencyCode, widths));
                table.Append(WordSummaryRow("TỔNG PHẦN", totals.Total, quotation.CurrencyCode, widths, true));
                body.Append(table);
                body.Append(WordParagraph(string.Empty, 8, false, JustificationValues.Left, "0", "80"));
            }
            body.Append(WordParagraph("TỔNG HỢP BÁO GIÁ", 22, true, JustificationValues.Left, "240", "100"));
            var overallWidths = new[] { 9900, 4980 };
            var overall = new Table(new TableProperties(new TableWidth { Width = "10000", Type = TableWidthUnitValues.Pct },
                new TableLayout { Type = TableLayoutValues.Fixed },
                new TableBorders(new TopBorder { Val = BorderValues.Single, Size = 4 }, new BottomBorder { Val = BorderValues.Single, Size = 4 },
                    new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4 })));
            overall.Append(new TableGrid(overallWidths.Select(width => new GridColumn { Width = width.ToString(CultureInfo.InvariantCulture) })));
            overall.Append(WordSummaryRow("Tạm tính", quotation.Subtotal, quotation.CurrencyCode, overallWidths));
            overall.Append(WordSummaryRow("Chiết khấu", quotation.DiscountAmount, quotation.CurrencyCode, overallWidths));
            overall.Append(WordSummaryRow("Thuế VAT", quotation.TaxAmount, quotation.CurrencyCode, overallWidths));
            overall.Append(WordSummaryRow("TỔNG GIÁ TRỊ", quotation.GrandTotal, quotation.CurrencyCode, overallWidths, true));
            body.Append(overall);
            if (!string.IsNullOrWhiteSpace(quotation.TermsAndConditions))
            {
                body.Append(WordParagraph("ĐIỀU KHOẢN VÀ ĐIỀU KIỆN", 20, true, JustificationValues.Left, "240", "80", keepNext: true));
                body.Append(WordParagraph(quotation.TermsAndConditions, 16, false, JustificationValues.Left, "0", "120"));
            }
            body.Append(new SectionProperties(
                new PageSize { Width = 16838, Height = 11906, Orient = PageOrientationValues.Landscape },
                new PageMargin { Top = 540, Bottom = 540, Left = 480, Right = 480, Header = 240, Footer = 240 }));
            main.Document.Save();
        }
        return stream.ToArray();
    }

    public async Task<byte[]> ExportXlsxAsync(int id, CancellationToken ct)
    {
        var quotation = await GetAsync(id, ct);
        return QuotationWorkbookExporter.Export(quotation);
    }

    private async Task<QuotationAccessLink> FindActiveLink(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 128) throw new KeyNotFoundException("Liên kết báo giá không hợp lệ hoặc đã bị thu hồi.");
        var hash = HashToken(token);
        var link = await db.Links.SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (link is null || link.RevokedAtUtc is not null)
            throw new KeyNotFoundException("Liên kết báo giá không hợp lệ, đã hết hạn hoặc bị thu hồi.");
        return link;
    }

    private async Task RefreshExpiredStatusesAsync(CancellationToken ct)
    {
        var expired = await db.Versions
            .Where(x => (x.Status == "Sent" || x.Status == "Viewed") && x.ExpirationDate.Date < DateTime.UtcNow.Date)
            .ToListAsync(ct);
        if (expired.Count == 0) return;
        foreach (var version in expired) version.Status = "Expired";
        await db.SaveChangesAsync(ct);
    }

    private async Task<QuotationRecord> LoadRoot(int id, CancellationToken ct) =>
        await db.Quotations.Include(x => x.Versions).ThenInclude(x => x.Items)
            .Include(x => x.Versions).ThenInclude(x => x.AccessLinks)
            .Include(x => x.Versions).ThenInclude(x => x.CustomerResponse)
            .SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new KeyNotFoundException("Không tìm thấy báo giá.");

    private static QuotationVersionRecord Current(QuotationRecord root) =>
        root.Versions.SingleOrDefault(x => x.Id == root.CurrentVersionId)
        ?? root.Versions.OrderByDescending(x => x.VersionNumber).First();

    private static QuotationVersionRecord BuildVersion(SaveQuotationRequest request, DateTime now, int number)
    {
        var version = new QuotationVersionRecord { VersionNumber = number, IssueDate = now.Date, ExpirationDate = request.ExpirationDate.Date };
        ApplyRequest(version, request);
        version.CreatedAtUtc = now;
        return version;
    }

    private static void ApplyRequest(QuotationVersionRecord version, SaveQuotationRequest request)
    {
        version.Title = request.Title.Trim();
        version.Description = request.Description?.Trim();
        version.ExpirationDate = request.ExpirationDate.Date;
        version.CurrencyCode = request.CurrencyCode;
        version.TermsAndConditions = request.TermsAndConditions?.Trim();
        version.InternalNotes = request.InternalNotes?.Trim();
        var sections = ResolveRequestSections(request);
        version.SectionsJson = JsonSerializer.Serialize(sections);
        version.TableColumnsJson = JsonSerializer.Serialize(sections[0].Columns);
        version.Items.Clear();
        var grossAmounts = request.Items.Select(item => decimal.Round(item.Quantity * item.UnitPrice, 2, MidpointRounding.AwayFromZero)).ToArray();
        var subtotal = grossAmounts.Sum();
        var discountAmount = decimal.Round(subtotal * request.DiscountRate / 100m, 2, MidpointRounding.AwayFromZero);
        decimal allocatedDiscount = 0m;
        decimal taxAmount = 0m;
        for (var index = 0; index < request.Items.Count; index++)
        {
            var item = request.Items[index];
            var gross = grossAmounts[index];
            var itemDiscount = index == request.Items.Count - 1
                ? discountAmount - allocatedDiscount
                : subtotal == 0 ? 0 : decimal.Round(discountAmount * gross / subtotal, 2, MidpointRounding.AwayFromZero);
            allocatedDiscount += itemDiscount;
            var tax = decimal.Round((gross - itemDiscount) * item.TaxRate / 100m, 2, MidpointRounding.AwayFromZero);
            taxAmount += tax;
            version.Items.Add(new QuotationItemSnapshot
            {
                ProductId = item.ProductId, ServiceId = item.ServiceId, ProductCode = item.ProductCode?.Trim(),
                SectionKey = ResolveItemSectionKey(item, sections), Name = item.Name.Trim(), GroupName = item.GroupName?.Trim(),
                Description = item.Description?.Trim(), Quantity = item.Quantity, Unit = item.Unit?.Trim(),
                UnitPrice = item.UnitPrice, DiscountAmount = itemDiscount, TaxRate = item.TaxRate, LineTotal = gross - itemDiscount + tax,
                ColumnValuesJson = JsonSerializer.Serialize(item.ColumnValues ?? [])
            });
        }
        version.Subtotal = subtotal;
        version.DiscountAmount = discountAmount;
        version.TaxAmount = taxAmount;
        version.GrandTotal = Math.Max(0, subtotal - discountAmount + taxAmount);
    }

    private static QuotationVersionRecord CopyVersion(QuotationVersionRecord source, DateTime now, int number)
    {
        var copy = new QuotationVersionRecord
        {
            VersionNumber = number, Title = source.Title, Description = source.Description,
            IssueDate = now.Date, ExpirationDate = now.Date.AddDays(Math.Max(1, (source.ExpirationDate.Date - source.IssueDate.Date).Days)),
            CurrencyCode = source.CurrencyCode, Subtotal = source.Subtotal, DiscountAmount = source.DiscountAmount,
            TaxAmount = source.TaxAmount, GrandTotal = source.GrandTotal, TermsAndConditions = source.TermsAndConditions,
            InternalNotes = source.InternalNotes, TableColumnsJson = source.TableColumnsJson, SectionsJson = source.SectionsJson, Status = "Draft", CreatedAtUtc = now,
            Items = source.Items.Select(x => new QuotationItemSnapshot
            {
                ProductId = x.ProductId, ServiceId = x.ServiceId, ProductCode = x.ProductCode, SectionKey = x.SectionKey, Name = x.Name, GroupName = x.GroupName, Description = x.Description,
                Quantity = x.Quantity, Unit = x.Unit, UnitPrice = x.UnitPrice, DiscountAmount = x.DiscountAmount,
                TaxRate = x.TaxRate, LineTotal = x.LineTotal, ColumnValuesJson = x.ColumnValuesJson
            }).ToList()
        };
        return copy;
    }

    private static string FormatMoney(decimal amount, string currencyCode) =>
        amount.ToString(currencyCode.Equals("VND", StringComparison.OrdinalIgnoreCase) ? "N0" : "N2", CultureInfo.GetCultureInfo("vi-VN"));

    private const int WordContentWidthTwips = 15878;

    private static int[] WordColumnWidths(IReadOnlyList<QuotationTableColumnRequest> columns)
    {
        var weights = columns.Select(column => column.Key switch
        {
            "product" => 24, "description" => 30, "specifications" => 34, "origin" => 15,
            "unit" => 9, "quantity" => 8, "unitPrice" => 15, "lineTotal" => 16,
            "taxRate" => 11, "discountAmount" => 16, _ => 20
        }).ToArray();
        var totalWeight = weights.Sum();
        var widths = weights.Select(weight => (int)Math.Floor(WordContentWidthTwips * weight / (double)totalWeight)).ToArray();
        widths[^1] += WordContentWidthTwips - widths.Sum();
        return widths;
    }

    private static JustificationValues WordAlignment(string key) => key switch
    {
        "quantity" or "unit" or "taxRate" => JustificationValues.Center,
        "unitPrice" or "lineTotal" or "discountAmount" => JustificationValues.Right,
        _ => JustificationValues.Left
    };

    private static TableCell WordCell(string value, int width, bool bold = false, string? fill = null,
        JustificationValues? alignment = null, string fontColor = "17252B", int gridSpan = 1)
    {
        var properties = new TableCellProperties(new TableCellWidth { Width = width.ToString(CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa });
        if (gridSpan > 1) properties.Append(new GridSpan { Val = gridSpan });
        properties.Append(new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center },
            new TableCellMargin(
                new TopMargin { Width = "90", Type = TableWidthUnitValues.Dxa },
                new BottomMargin { Width = "90", Type = TableWidthUnitValues.Dxa },
                new StartMargin { Width = "110", Type = TableWidthUnitValues.Dxa },
                new EndMargin { Width = "110", Type = TableWidthUnitValues.Dxa }));
        if (fill is not null) properties.Append(new Shading { Val = ShadingPatternValues.Clear, Fill = fill });
        var paragraph = new Paragraph(new ParagraphProperties(
            new SpacingBetweenLines { Before = "0", After = "0", Line = "240", LineRule = LineSpacingRuleValues.Auto },
            new Justification { Val = alignment ?? JustificationValues.Left }));
        var runProperties = new RunProperties(new RunFonts { Ascii = "Arial", HighAnsi = "Arial" });
        if (bold) runProperties.Append(new Bold());
        runProperties.Append(new Color { Val = fontColor });
        runProperties.Append(new FontSize { Val = "16" });
        var run = new Run(runProperties);
        var lines = value.Replace("\r", string.Empty).Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            if (index > 0) run.Append(new Break());
            run.Append(new Text(lines[index]) { Space = SpaceProcessingModeValues.Preserve });
        }
        paragraph.Append(run);
        return new TableCell(properties, paragraph);
    }

    private static Paragraph WordParagraph(string text, int fontSize, bool bold, JustificationValues alignment,
        string before, string after, bool keepNext = false)
    {
        var properties = new ParagraphProperties(new SpacingBetweenLines { Before = before, After = after },
            new Justification { Val = alignment });
        if (keepNext) properties.Append(new KeepNext());
        var runProperties = new RunProperties(new RunFonts { Ascii = "Arial", HighAnsi = "Arial" });
        if (bold) runProperties.Append(new Bold());
        runProperties.Append(new Color { Val = "17252B" });
        runProperties.Append(new FontSize { Val = fontSize.ToString(CultureInfo.InvariantCulture) });
        var run = new Run(runProperties);
        var lines = text.Replace("\r", string.Empty).Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            if (index > 0) run.Append(new Break());
            run.Append(new Text(lines[index]) { Space = SpaceProcessingModeValues.Preserve });
        }
        return new Paragraph(properties, run);
    }

    private static TableRow WordSummaryRow(string label, decimal value, string currencyCode, IReadOnlyList<int> widths, bool grandTotal = false)
    {
        var labelWidth = widths.Take(widths.Count - 1).Sum();
        var labelCell = WordCell(label, labelWidth, grandTotal, grandTotal ? "E4F1F3" : null, JustificationValues.Right, gridSpan: widths.Count - 1);
        var amountCell = WordCell($"{FormatMoney(value, currencyCode)} {currencyCode}", widths[^1], grandTotal, grandTotal ? "E4F1F3" : null, JustificationValues.Right);
        return new TableRow(labelCell, amountCell);
    }

    private static string WordItemValue(QuotationWorkflowItemResponse item, string key, string currencyCode) => key switch
    {
        "product" => string.Join("\n", new[] { item.ProductCode, item.Name }.Where(x => !string.IsNullOrWhiteSpace(x))),
        "description" => item.Description ?? string.Empty,
        "unit" => item.Unit ?? string.Empty,
        "quantity" => item.Quantity.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")),
        "unitPrice" => FormatMoney(item.UnitPrice, currencyCode),
        "lineTotal" => FormatMoney(item.Quantity * item.UnitPrice, currencyCode),
        "discountAmount" => FormatMoney(item.DiscountAmount, currencyCode),
        "taxRate" => item.TaxRate == 0 ? "Không chịu thuế" : $"{item.TaxRate:0.##}%",
        _ => item.ColumnValues.TryGetValue(key, out var value) ? value : string.Empty
    };
    private static IReadOnlyList<QuotationTableColumnRequest> ResolveColumns(IReadOnlyList<QuotationTableColumnRequest>? columns) =>
        columns is { Count: > 0 } ? columns : DefaultQuotationColumns;

    private static void ValidateRequest(SaveQuotationRequest request)
    {
        if (request.ExpirationDate.Date < DateTime.UtcNow.Date) throw new ArgumentException("Ngày hết hạn phải từ hôm nay trở đi.");
        if (request.Items.Count == 0) throw new ArgumentException("Báo giá cần ít nhất một hạng mục.");
        var sections = ResolveRequestSections(request);
        if (sections.Count is < 1 or > 12 || sections.Any(section => section is null || string.IsNullOrWhiteSpace(section.Key) || section.Key.Length > 36
            || string.IsNullOrWhiteSpace(section.Title) || section.Title.Trim().Length > 200 || !AreColumnsValid(section.Columns))
            || sections.Select(section => section.Key).Distinct(StringComparer.Ordinal).Count() != sections.Count
            || sections.Select(section => section.Title.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != sections.Count)
            throw new ArgumentException("Báo giá cần từ 1 đến 12 bảng; mỗi bảng phải có tiêu đề và từ 4 đến 16 cột hợp lệ.");
        var sectionKeys = sections.Select(section => section.Key).ToHashSet(StringComparer.Ordinal);
        var columnKeysBySection = sections.ToDictionary(section => section.Key, section => section.Columns.Select(column => column.Key).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        if (request.Items.Any(item => item.ColumnValues is null || item.ColumnValues.Count > 16
            || item.ColumnValues.Any(value => value.Key.Length > 80 || value.Value is null || value.Value.Length > 2000)
            || item.SectionKey is not null && !sectionKeys.Contains(item.SectionKey)
            || item.ColumnValues.Keys.Any(key => !columnKeysBySection[ResolveItemSectionKey(item, sections)].Contains(key))))
            throw new ArgumentException("Giá trị cột tùy chỉnh không hợp lệ hoặc vượt quá độ dài cho phép.");
        if (request.Items.Any(x => (x.ProductId.HasValue == x.ServiceId.HasValue) || x.Quantity <= 0 || x.Quantity != decimal.Truncate(x.Quantity) || x.UnitPrice < 0 || (request.CurrencyCode.Equals("VND", StringComparison.OrdinalIgnoreCase) && x.UnitPrice != decimal.Truncate(x.UnitPrice)) || x.TaxRate is < 0 or > 100))
            throw new ArgumentException("Mỗi hạng mục phải tham chiếu đúng một sản phẩm/dịch vụ và có số lượng, giá, thuế hợp lệ.");
    }

    private static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    private static IReadOnlyList<QuotationWorkflowItemResponse> MapItems(IEnumerable<QuotationItemSnapshot> items, IReadOnlyList<QuotationSectionRequest> sections) => items.OrderBy(x => x.Id)
        .Select(x => new QuotationWorkflowItemResponse(x.Id, x.ProductId, x.ServiceId, x.Name, x.ProductCode,
            x.SectionKey ?? sections.FirstOrDefault(section => section.Title == x.GroupName)?.Key
                ?? sections.FirstOrDefault(section => section.Key == "legacy-other")?.Key ?? sections[0].Key, x.GroupName, x.Description, x.Quantity, x.Unit,
            x.UnitPrice, x.DiscountAmount, x.TaxRate, x.LineTotal,
            JsonSerializer.Deserialize<Dictionary<string, string>>(x.ColumnValuesJson ?? "{}") ?? new Dictionary<string, string>())).ToList();
    private static QuotationWorkflowResponse Map(QuotationRecord root, QuotationVersionRecord version, string? customer)
    {
        var sections = ResolveStoredSections(version);
        return new QuotationWorkflowResponse(root.Id, root.Number, root.CustomerId, customer, version.Id, version.VersionNumber, version.Title, version.Description,
            version.IssueDate, version.ExpirationDate, version.CurrencyCode, version.Subtotal, version.DiscountAmount, version.TaxAmount,
            version.GrandTotal, version.Status, version.TermsAndConditions, version.InternalNotes, root.CreatedAtUtc,
            version.SentAtUtc, version.ViewedAtUtc, version.CustomerResponse?.Response, version.CustomerResponse?.Reason,
            version.CustomerResponse?.RespondedAtUtc,
            sections[0].Columns, sections, MapItems(version.Items, sections), null,
            version.AccessLinks.OrderByDescending(x => x.CreatedAtUtc).FirstOrDefault()?.DeliveryStatus,
            version.AccessLinks.OrderByDescending(x => x.CreatedAtUtc).FirstOrDefault()?.DeliveryError,
            version.AccessLinks.Any(x => x.RevokedAtUtc == null && x.ExpiresAtUtc > DateTime.UtcNow));
    }

    private static IReadOnlyList<QuotationSectionRequest> ResolveStoredSections(QuotationVersionRecord version)
    {
        var stored = JsonSerializer.Deserialize<QuotationSectionRequest[]>(version.SectionsJson ?? "[]");
        if (stored is { Length: > 0 }) return stored;
        var columns = JsonSerializer.Deserialize<QuotationTableColumnRequest[]>(version.TableColumnsJson ?? "[]") ?? DefaultQuotationColumns;
        var groups = version.Items.Select(item => item.GroupName?.Trim()).Where(group => !string.IsNullOrWhiteSpace(group)).Distinct(StringComparer.Ordinal).ToArray();
        var hasUngroupedItems = version.Items.Any(item => string.IsNullOrWhiteSpace(item.GroupName));
        if (groups.Length == 0)
            return [new("section-default", "Chi tiết báo giá", columns.ToList())];
        var resolved = groups.Select((group, index) => new QuotationSectionRequest($"legacy-{index + 1}", group!, columns.ToList())).ToList();
        if (hasUngroupedItems) resolved.Add(new("legacy-other", "Chi tiết báo giá", columns.ToList()));
        return resolved;
    }

    private static IReadOnlyList<QuotationSectionRequest> ResolveRequestSections(SaveQuotationRequest request)
    {
        if (request.Sections is { Count: > 0 }) return request.Sections;
        var columns = ResolveColumns(request.Columns);
        var groups = request.Items.Select(item => item.GroupName?.Trim()).Where(group => !string.IsNullOrWhiteSpace(group)).Distinct(StringComparer.Ordinal).ToArray();
        if (groups.Length == 0) return [new("section-default", "Chi tiết báo giá", columns.ToList())];
        var resolved = groups.Select((group, index) => new QuotationSectionRequest($"legacy-{index + 1}", group!, columns.ToList())).ToList();
        if (request.Items.Any(item => string.IsNullOrWhiteSpace(item.GroupName))) resolved.Add(new("legacy-other", "Chi tiết báo giá", columns.ToList()));
        return resolved;
    }

    private static string ResolveItemSectionKey(SaveQuotationItemRequest item, IReadOnlyList<QuotationSectionRequest> sections) =>
        item.SectionKey ?? sections.FirstOrDefault(section => section.Title == item.GroupName?.Trim())?.Key
        ?? sections.FirstOrDefault(section => section.Key == "legacy-other")?.Key ?? sections[0].Key;

    private static bool AreColumnsValid(IReadOnlyList<QuotationTableColumnRequest>? columns) =>
        columns is { Count: >= 4 and <= 16 }
        && columns.All(column => column is not null && !string.IsNullOrWhiteSpace(column.Key) && column.Key.Length <= 80
            && !string.IsNullOrWhiteSpace(column.Label) && column.Label.Trim().Length <= 80
            && (BuiltInColumnKeys.Contains(column.Key) || column.Key.StartsWith("custom_", StringComparison.Ordinal)))
        && columns.Select(column => column.Key).Distinct(StringComparer.Ordinal).Count() == columns.Count
        && columns.Select(column => column.Label.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == columns.Count
        && RequiredQuotationColumnKeys.All(key => columns.Any(column => column.Key == key));
}
