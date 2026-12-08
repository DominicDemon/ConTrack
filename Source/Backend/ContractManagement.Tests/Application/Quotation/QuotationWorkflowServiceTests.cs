using ContractManagement.Domains.DTOs.Requests.Quotation;
using ContractManagement.Domains.Services.Quotation;
using ContractManagement.Infrastructure.Persistence.Application;
using ContractManagement.Infrastructure.Persistence.Application.Models;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Validation;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Tests.Application.Quotation;

public sealed class QuotationWorkflowServiceTests
{
    [Fact]
    public async Task Create_calculates_and_snapshots_pricing()
    {
        await using var db = CreateContext();
        var service = new QuotationWorkflowService(db);

        var quotation = await service.CreateAsync(Request(), employeeId: 9, CancellationToken.None);

        Assert.Equal("Draft", quotation.Status);
        Assert.Equal(200m, quotation.Subtotal);
        Assert.Equal(20m, quotation.DiscountAmount);
        Assert.Equal(18m, quotation.TaxAmount);
        Assert.Equal(198m, quotation.GrandTotal);
        Assert.Equal(198m, quotation.Items.Single().LineTotal);
        Assert.Equal("Product name", quotation.Items.Single().Name);
    }

    [Fact]
    public async Task Customer_response_is_single_use_and_duplicate_starts_fresh()
    {
        await using var db = CreateContext();
        var service = new QuotationWorkflowService(db);
        var quotation = await service.CreateAsync(Request(), 9, CancellationToken.None);
        var link = await service.SendAsync(quotation.Id, new ShareQuotationRequest { ExpiresInDays = 14 }, CancellationToken.None);
        var publicView = await service.GetPublicAsync(link.AccessUrl, CancellationToken.None);
        Assert.Equal("Viewed", publicView.Status);

        await service.RespondAsync(link.AccessUrl, new QuotationResponseRequest { Response = "Accepted" }, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RespondAsync(
            link.AccessUrl, new QuotationResponseRequest { Response = "Rejected" }, CancellationToken.None));

        var duplicate = await service.DuplicateAsync(quotation.Id, 15, CancellationToken.None);
        Assert.NotEqual(quotation.Id, duplicate.Id);
        Assert.NotEqual(quotation.Number, duplicate.Number);
        Assert.Equal("Draft", duplicate.Status);
        Assert.Null(duplicate.CustomerResponse);
        Assert.Null(duplicate.SentAtUtc);
    }

    [Fact]
    public async Task Sent_version_cannot_be_overwritten_and_link_can_be_revoked()
    {
        await using var db = CreateContext();
        var service = new QuotationWorkflowService(db);
        var quotation = await service.CreateAsync(Request(), 9, CancellationToken.None);
        var link = await service.SendAsync(quotation.Id, new ShareQuotationRequest(), CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateDraftAsync(quotation.Id, Request(), CancellationToken.None));
        await service.RevokeAsync(quotation.Id, CancellationToken.None);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.GetPublicAsync(link.AccessUrl, CancellationToken.None));
        Assert.Equal("Sent", (await service.GetAsync(quotation.Id, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Export_creates_openxml_workbooks_without_changing_status()
    {
        await using var db = CreateContext();
        var service = new QuotationWorkflowService(db);
        var quotation = await service.CreateAsync(Request(), 9, CancellationToken.None);

        var docx = await service.ExportDocxAsync(quotation.Id, CancellationToken.None);
        var xlsx = await service.ExportXlsxAsync(quotation.Id, CancellationToken.None);
        using var docxStream = new MemoryStream(docx);
        using var xlsxStream = new MemoryStream(xlsx);
        using var word = WordprocessingDocument.Open(docxStream, false);
        using var excel = SpreadsheetDocument.Open(xlsxStream, false);

        Assert.NotNull(word.MainDocumentPart);
        Assert.NotNull(excel.WorkbookPart);
        var worksheet = Assert.Single(excel.WorkbookPart.WorksheetParts).Worksheet!;
        var rows = worksheet.GetFirstChild<SheetData>()!.Elements<Row>().ToArray();
        Assert.Contains(rows, row => row.RowIndex?.Value == 8U && row.Elements<Cell>().First().InlineString?.Text?.Text == "CHI TIẾT BÁO GIÁ");
        Assert.Contains(rows, row => row.RowIndex?.Value == 9U && row.Elements<Cell>().Any(cell => cell.InlineString?.Text?.Text == "Chiết khấu"));
        Assert.NotEmpty(worksheet.Elements<MergeCells>());
        Assert.Empty(new OpenXmlValidator().Validate(excel));
        Assert.Equal("Draft", (await service.GetAsync(quotation.Id, CancellationToken.None)).Status);
    }

    private static SaveQuotationRequest Request() => new()
    {
        CustomerId = 7,
        Title = "Implementation quote",
        CurrencyCode = "VND",
        ExpirationDate = DateTime.UtcNow.Date.AddDays(30),
        DiscountRate = 10m,
        Items = [new SaveQuotationItemRequest
        {
            ProductId = 11,
            Name = "Product name",
            Quantity = 2m,
            Unit = "license",
            UnitPrice = 100m,
            TaxRate = 10m
        }]
    };

    private static DbDtctechContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<DbDtctechContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var context = new DbDtctechContext(options);
        context.TblCustomers.Add(new TblCustomer { CustomerId = 7, CustomerCompany = "Customer Ltd", CustomerFullName = "Contact" });
        context.TblProducts.Add(new TblProduct { ProductId = 11, ProductName = "Catalog product", ProductShortDesc = "Catalog description", UnitName = "license", Status = 1 });
        context.SaveChanges();
        return context;
    }
}
