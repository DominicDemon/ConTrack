using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Tests.Infrastructure;

public sealed class DocumentNumberCodeTests
{
    private static readonly InternalUser Director = new(8, "Director", "director", ["contract.approve"]);
    private static readonly InternalUser Office = new(9, "Office", "office", ["contract.check"]);
    private static readonly InternalUser Sale = new(3, "Sale", "sale", ["draft.write"]);

    private static MasterDbContext Database()
    {
        var db = new MasterDbContext(new DbContextOptionsBuilder<MasterDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        DocumentCategory Type(int id, string name, string? code) =>
            new()
            {
                DocumentCategoryId = id,
                DocumentCategoryName = name,
                IsActive = true,
                EffectiveLabel = "Ngày",
                ItemsLabel = "Hạng mục",
                NumberCode = code,
                CreatedDate = DateTime.UtcNow,
            };
        db.DocumentCategories.AddRange(
            Type(1, "Hợp đồng", "HĐKT"),
            Type(2, "Phụ lục", "PLHĐ"),
            Type(7, "Loại mới", null),
            Type(QuotationDocumentService.DocumentType, "Báo giá", null)
        );
        db.SaveChanges();
        return db;
    }

    [Fact]
    public async Task DirectorChangesTheContractTypeCode()
    {
        await using var db = Database();
        var saved = await new DocumentCategories(db).SetNumberCode(1, " hđtm ", Director, default);
        Assert.Equal("HĐTM", saved.Code);
        Assert.Equal("HĐTM", (await db.DocumentCategories.SingleAsync(c => c.DocumentCategoryId == 1)).NumberCode);
    }

    [Fact]
    public async Task ListShowsNewTypesButNotTheQuotation()
    {
        await using var db = Database();
        var rows = await new DocumentCategories(db).NumberCodes(default);
        Assert.Equal([1, 2, 7], rows.Select(r => r.Id));
        Assert.Null(rows.Single(r => r.Id == 7).Code);
    }

    [Fact]
    public async Task OfficeSetsTheCodeOfANewType()
    {
        await using var db = Database();
        Assert.Equal("BBNT", (await new DocumentCategories(db).SetNumberCode(7, "BBNT", Office, default)).Code);
    }

    [Theory]
    [InlineData("PLHĐ")] // another type's code
    [InlineData("HD-KT")] // not a letter or digit
    [InlineData("ABCDEFGHIJK")] // 11 characters
    [InlineData("")]
    public async Task RejectsABadCode(string code)
    {
        await using var db = Database();
        await Assert.ThrowsAsync<ArgumentException>(() => new DocumentCategories(db).SetNumberCode(1, code, Director, default));
    }

    [Fact]
    public async Task SaleAndTheQuotationAreRefused()
    {
        await using var db = Database();
        var service = new DocumentCategories(db);
        Assert.Equal(403, (await Assert.ThrowsAsync<InternalAppException>(() => service.SetNumberCode(1, "HĐ", Sale, default))).Status);
        Assert.Equal(
            409,
            (
                await Assert.ThrowsAsync<InternalAppException>(() =>
                    service.SetNumberCode(QuotationDocumentService.DocumentType, "BG", Director, default)
                )
            ).Status
        );
    }
}
