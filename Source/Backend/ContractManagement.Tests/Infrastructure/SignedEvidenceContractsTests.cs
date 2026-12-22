using ContractManagement.Application.Features.Internal.Scans;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Infrastructure.Persistence.Master;
using ContractManagement.Infrastructure.Persistence.Master.Scans;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ContractManagement.Tests.Infrastructure;

/// <summary>Paper-signing screen for a customer who has several legal entities.</summary>
public sealed class SignedEvidenceContractsTests
{
    private sealed class Reviewer : ICurrentEmployee
    {
        public long EmployeeId => 5;
        public bool HasPermission(string permissionCode) => true;
    }

    private static MasterDbContext Seed(string? snapshot)
    {
        var db = new MasterDbContext(new DbContextOptionsBuilder<MasterDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Customers.Add(new Customer { CustomerId = 1, CustomerPersonalPhone = "0912345001", CustomerPasswordHash = "x", CustomerDisplayName = "Khách ABC", CustomerStatus = 1 });
        db.CustomerBusinesses.AddRange(
            new CustomerBusiness { CustomerBusinessId = 1, CustomerId = 1, CustomerBusinessLegalName = "Công ty Cổ phần ABC", CustomerBusinessCompanyTaxIdentifier = "0101010101" },
            new CustomerBusiness { CustomerBusinessId = 4, CustomerId = 1, CustomerBusinessLegalName = "Công ty TNHH Thương mại ABC", CustomerBusinessCompanyTaxIdentifier = "0404040404" });
        db.ContractDocuments.Add(new ContractDocument { ContractDocumentId = 1, ContractDocumentCode = "HD-1", ContractDocumentName = "Hợp đồng 1",
            ContractDocumentStatus = 3, ContractDocumentCurrentVersionId = 10, EmployeeId = 5, CustomerId = 1, RowVersion = [1] });
        db.ContractVersions.Add(new ContractVersion { ContractVersionId = 10, ContractDocumentId = 1, ContractVersionVersionNo = 1,
            ContractVersionCurrencycode = "VND", ContractVersionRowversion = [1] });
        if (snapshot is not null)
            db.ContractDynamicValues.Add(new ContractDynamicValue { ContractDocumentId = 1, ContractVersionId = 10, FieldKey = "__draft.v1", FieldValue = snapshot });
        db.SaveChanges();
        return db;
    }

    // Only the database is used by the list and the overview of a contract without evidence.
    private static SignedEvidenceService Service(MasterDbContext db) =>
        new(db, null!, new Reviewer(), Options.Create(new ScanOcrOptions()), null!, null!);

    [Fact]
    public async Task CustomerWithTwoLegalEntities_ContractListedOnceAndOverviewOpens()
    {
        // A business contract that names no entity: the paper-signing queue lists it once.
        await using var db = Seed(snapshot: """{"customerId":"1","partyType":"BUSINESS"}""");
        var service = Service(db);

        var list = await service.ListContractsAsync(default);
        var overview = await service.GetOverviewAsync(1, default);

        Assert.Single(list);
        Assert.Equal(1, overview.DocumentId);
        // The draft names no entity: the customer's first one.
        Assert.Equal("Công ty Cổ phần ABC", overview.CustomerName);
        Assert.Equal("0101010101", overview.CustomerTaxCode);
    }

    [Theory]
    [InlineData("""{"customerId":"1","partyType":"PERSON"}""")]
    [InlineData(null)]
    public async Task APersonContractOrOneWithoutContent_IsNotInThePaperSigningQueue(string? snapshot)
    {
        // A person signs online, even while the director has not started the signing yet; a record without content
        // (inserted by hand) cannot be printed. Neither waits for a paper copy.
        await using var db = Seed(snapshot);
        Assert.Empty(await Service(db).ListContractsAsync(default));
    }

    [Fact]
    public async Task PaperCopies_AreSavedAndShownInTheListAndTheOverview()
    {
        // A chosen legal entity makes the overview rebuild its row: the copies must survive that.
        await using var db = Seed(snapshot: """{"customerId":"1","customerBusinessId":4,"partyType":"BUSINESS"}""");
        var service = Service(db);
        Assert.Null((await service.GetOverviewAsync(1, default)).PaperCopies);

        var copies = new PaperCopiesDto(2, 1, 2, new DateOnly(2026, 1, 5), 1, new DateOnly(2026, 1, 9));
        var overview = await service.SetPaperCopiesAsync(1, copies, default);

        Assert.Equal(copies, overview.PaperCopies);
        Assert.Equal(copies, Assert.Single(await service.ListContractsAsync(default)).PaperCopies);
        await Assert.ThrowsAsync<ArgumentException>(() => service.SetPaperCopiesAsync(1, copies with { Returned = 3 }, default));
    }

    [Fact]
    public async Task PaperCopies_KeepTheReturnDaysAndPapersAndTheContractListsItsAttachments()
    {
        await using var db = Seed(snapshot: """{"customerId":"1","partyType":"BUSINESS"}""");
        db.ContractDocuments.Add(new ContractDocument { ContractDocumentId = 2, ContractDocumentCode = "BB-2", ContractDocumentName = "Biên bản bàn giao",
            ContractDocumentStatus = 3, EmployeeId = 5, CustomerId = 1, RowVersion = [1], PrintedCopies = 2, ExpectedReturnCopies = 1 });
        db.ContractDocumentRelations.Add(new ContractDocumentRelation { ParentDocumentId = 1, ChildDocumentId = 2, ContractDocumentRelationType = InternalRepository.ChildRelation });
        await db.SaveChangesAsync();
        var service = Service(db);

        var overview = await service.SetPaperCopiesAsync(1, new PaperCopiesDto(2, 1, 2, new DateOnly(2026, 1, 5), 0, null, 10,
            [new("  Hóa đơn VAT ", 1, 1, 0)]), default);

        Assert.Equal(10, overview.PaperCopies!.ReturnDays);
        Assert.Equal(new ContractManagement.Domain.Internal.PaperItem("Hóa đơn VAT", 1, 1, 0), Assert.Single(overview.PaperCopies.Items!));
        var attachment = Assert.Single(overview.Attachments!);
        Assert.Equal(("BB-2", 2), (attachment.DocumentCode, attachment.PaperCopies!.Printed));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SetPaperCopiesAsync(1, overview.PaperCopies with { Items = [new("Hóa đơn", 1, 2, 0)] }, default));
    }

    [Fact]
    public async Task PaperCopies_AreRefusedBeforeTheContractWaitsForSigning()
    {
        await using var db = Seed(snapshot: null);
        db.ContractDocuments.Single().ContractDocumentStatus = 1;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ContractManagement.Application.Features.Internal.InternalAppException>(
            () => Service(db).SetPaperCopiesAsync(1, new PaperCopiesDto(2, 1, 0, null, 0, null), default));
    }

    [Fact]
    public async Task Overview_ComparesWithTheLegalEntityChosenInTheContract()
    {
        await using var db = Seed(snapshot: """{"customerId":"1","customerBusinessId":4,"partyType":"BUSINESS"}""");

        var overview = await Service(db).GetOverviewAsync(1, default);

        Assert.Equal("Công ty TNHH Thương mại ABC", overview.CustomerName);
        Assert.Equal("0404040404", overview.CustomerTaxCode);
    }
}
