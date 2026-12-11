using System.IO.Compression;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Tests.Infrastructure;

public sealed class QuotationDraftCreateTests
{
    [Fact]
    public async Task Create_UploadsWorkbookAndAllowsDraftWithoutCustomer()
    {
        var storageRoot = Path.Combine(Path.GetTempPath(), "quotation-draft-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageRoot);
        try
        {
            var workbook = CreateWorkbook();
            await using var db = CreateDatabase();
            db.DocumentCategories.Add(QuotationCategory());
            await db.SaveChangesAsync();

            var service = new QuotationDocumentService(db, new InternalTemplateStorage(storageRoot));
            var actor = new InternalUser(7, "Sale", "sale", ["draft.write"]);
            var row = await service.Create(new("customer-quote.xlsx", Convert.ToBase64String(workbook), null, null),
                actor, CancellationToken.None);

            Assert.Null(row.CustomerId);
            Assert.Null(row.CustomerName);
            Assert.Equal("Draft", row.Status);
            Assert.Equal("customer-quote.xlsx", row.FileName);
            Assert.Equal("customer-quote", row.Title);
            Assert.Null((await db.ContractDocuments.SingleAsync()).CustomerId);
            var structuralTemplate = await db.ContractTemplates.SingleAsync();
            Assert.Equal("QUOTE_XLSX_UPLOAD", structuralTemplate.ContractTemplateCode);
            Assert.False(structuralTemplate.IsActive);
            var storedWorkbook = await db.FileStorages.SingleAsync();
            Assert.Equal("CONTRACT_VERSION", storedWorkbook.FileStorageObjecttype);
            Assert.True(File.Exists(Path.Combine(storageRoot, storedWorkbook.FileStorageStoragekey)));
        }
        finally
        {
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Create_ReportsMissingExistingQuotationCategory()
    {
        var storageRoot = Path.Combine(Path.GetTempPath(), "quotation-draft-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageRoot);
        try
        {
            await using var db = CreateDatabase();
            var service = new QuotationDocumentService(db, new InternalTemplateStorage(storageRoot));
            var actor = new InternalUser(7, "Sale", "sale", ["draft.write"]);

            var error = await Assert.ThrowsAsync<InternalAppException>(() => service.Create(
                new("quote.xlsx", Convert.ToBase64String(CreateWorkbook()), null, null), actor, CancellationToken.None));

            Assert.Equal(409, error.Status);
            Assert.Contains("027-quotation-draft-customer-optional.sql", error.Message);
            Assert.Empty(await db.ContractTemplates.ToListAsync());
            Assert.Empty(await db.ContractDocuments.ToListAsync());
        }
        finally
        {
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Create_RejectsNonWorkbookUpload()
    {
        var storageRoot = Path.Combine(Path.GetTempPath(), "quotation-draft-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageRoot);
        try
        {
            await using var db = CreateDatabase();
            var service = new QuotationDocumentService(db, new InternalTemplateStorage(storageRoot));
            var actor = new InternalUser(7, "Sale", "sale", ["draft.write"]);

            await Assert.ThrowsAsync<ArgumentException>(() => service.Create(
                new("quote.xlsx", Convert.ToBase64String([1, 2, 3]), null, null), actor, CancellationToken.None));

            Assert.Empty(await db.ContractDocuments.ToListAsync());
            Assert.Empty(await db.ContractTemplates.ToListAsync());
        }
        finally
        {
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, recursive: true);
        }
    }

    [Theory]
    [InlineData(ContractDocumentStatus.Draft, false)]
    [InlineData(ContractDocumentStatus.Negotiating, true)]
    [InlineData(ContractDocumentStatus.Completed, true)]
    [InlineData(ContractDocumentStatus.Rejected, true)]
    public async Task Duplicate_CopiesWorkbookFromAnyQuotationStatus(int sourceStatus, bool sourceLocked)
    {
        var storageRoot = Path.Combine(Path.GetTempPath(), "quotation-duplicate-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storageRoot);
        try
        {
            await using var db = CreateDatabase();
            db.DocumentCategories.Add(QuotationCategory());
            db.Customers.Add(new Customer
            {
                CustomerId = 1,
                CustomerDisplayName = "Khách hàng",
                CustomerPersonalPhone = "0901234567",
                CustomerEmail = "customer@example.test",
                CustomerOwnerEmployeeId = 7,
                CustomerStatus = 1,
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();

            var service = new QuotationDocumentService(db, new InternalTemplateStorage(storageRoot));
            var actor = new InternalUser(7, "Sale", "sale", ["draft.write"]);
            var source = await service.Create(new("original.xlsx", Convert.ToBase64String(CreateWorkbook()), 1, "Báo giá gốc"),
                actor, CancellationToken.None);
            var document = await db.ContractDocuments.SingleAsync(x => x.ContractDocumentId == source.Id);
            var version = await db.ContractVersions.SingleAsync(x => x.ContractVersionId == document.ContractDocumentCurrentVersionId);
            document.ContractDocumentStatus = sourceStatus;
            version.ContractVersionIslocked = sourceLocked;
            await db.SaveChangesAsync();

            var copy = await service.Duplicate(source.Id, actor, CancellationToken.None);

            Assert.NotEqual(source.Id, copy.Id);
            Assert.Equal("Draft", copy.Status);
            Assert.Equal(1L, copy.VersionNo);
            Assert.Equal(source.Title, copy.Title);
            Assert.Null(copy.CustomerId);
            Assert.Null(copy.CustomerName);
            Assert.Equal("original.xlsx", copy.FileName);
            var copiedFiles = await db.FileStorages.OrderBy(x => x.FileStorageFileid).ToListAsync();
            Assert.Equal(2, copiedFiles.Count);
            Assert.Equal(copiedFiles[0].FileStorageSha256, copiedFiles[1].FileStorageSha256);
        }
        finally
        {
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, recursive: true);
        }
    }

    private static MasterDbContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<MasterDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString(), options => options.EnableNullChecks(false)).Options);

    private static DocumentCategory QuotationCategory() => new()
    {
        DocumentCategoryId = QuotationDocumentService.DocumentType,
        DocumentCategoryName = "Báo giá Excel nội bộ",
        IsActive = false,
        EffectiveLabel = "",
        ItemsLabel = "",
        CreatedDate = DateTime.UtcNow
    };

    private static byte[] CreateWorkbook()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            archive.CreateEntry("[Content_Types].xml");
            archive.CreateEntry("xl/workbook.xml");
        }
        return stream.ToArray();
    }
}
