using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ContractManagement.Tests.Infrastructure;

/// <summary>Draft creation: Sale finds an existing customer by email, tax code or phone; each legal entity is its own result.</summary>
public sealed class CustomerLookupTests
{
    private static InternalRepository Repo(MasterDbContext db) => new(db, null!);

    private static MasterDbContext Seed()
    {
        var db = new MasterDbContext(
            new DbContextOptionsBuilder<MasterDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options
        );
        db.Customers.AddRange(
            new Customer
            {
                CustomerId = 1,
                CustomerDisplayName = "Nguyễn An",
                CustomerEmail = "an@x.vn",
                CustomerPersonalPhone = "0901234567",
                CustomerPasswordHash = "x",
                CustomerStatus = 1,
            },
            new Customer
            {
                CustomerId = 2,
                CustomerDisplayName = "Khách khóa",
                CustomerEmail = "locked@x.vn",
                CustomerPersonalPhone = "0907654321",
                CustomerPasswordHash = "x",
                CustomerStatus = 0,
            }
        );
        db.CustomerBusinesses.AddRange(
            new CustomerBusiness
            {
                CustomerBusinessId = 10,
                CustomerId = 1,
                CustomerBusinessLegalName = "Công ty A",
                CustomerBusinessCompanyTaxIdentifier = "0101234567",
                CustomerBusinessOfficeAddress = "Hà Nội",
                CustomerBusinessRepresentativeName = "Nguyễn An",
            },
            new CustomerBusiness
            {
                CustomerBusinessId = 11,
                CustomerId = 1,
                CustomerBusinessLegalName = "Công ty B",
                CustomerBusinessCompanyTaxIdentifier = "0309-876-543",
                CustomerBusinessEmail = "b@x.vn",
            }
        );
        db.SaveChanges();
        return db;
    }

    [Fact]
    public async Task PhoneOrEmailFindsThePersonAndEachLegalEntitySeparately()
    {
        await using var db = Seed();
        foreach (var term in new[] { "0901234567", "+84 901 234 567", "AN@X.VN" })
        {
            var found = await Repo(db).LookupCustomers(term, default);
            Assert.Equal([null, 10L, 11L], found.Select(r => r.BusinessId)); // the person, then one result per legal entity
            Assert.All(found, r => Assert.Equal(1, r.Customer.Id));
        }
        var company = (await Repo(db).LookupCustomers("0901234567", default)).Single(r => r.BusinessId == 10);
        // Bên A comes filled from the legal entity.
        Assert.Equal(
            ("Công ty A", "0101234567", "Hà Nội"),
            (
                company.Customer.Fields["CUSTOMER_COMPANY"],
                company.Customer.Fields["CUSTOMER_TAX_CODE"],
                company.Customer.Fields["CUSTOMER_ADDRESS"]
            )
        );
    }

    [Fact]
    public async Task TaxCodeFindsOnlyThatEntityAndLockedOrUnknownFindNothing()
    {
        await using var db = Seed();
        Assert.Equal([11L], (await Repo(db).LookupCustomers("0309876543", default)).Select(r => r.BusinessId)); // separators ignored
        Assert.Equal([11L], (await Repo(db).LookupCustomers("b@x.vn", default)).Select(r => r.BusinessId));
        Assert.Empty(await Repo(db).LookupCustomers("locked@x.vn", default));
        Assert.Empty(await Repo(db).LookupCustomers("0999999999", default));
        Assert.Empty(await Repo(db).LookupCustomers("  ", default));
    }

    [Fact]
    public async Task ProfileRefillsBenAFromThePersonOrTheChosenEntity()
    {
        await using var db = Seed();
        var person = await Repo(db).CustomerProfileFor(1, null, default);
        Assert.Equal(("Nguyễn An", null), (person!.Customer.Fields["CUSTOMER_COMPANY"], person.BusinessId));
        var entity = await Repo(db).CustomerProfileFor(1, 11, default);
        Assert.Equal(("Công ty B", 11L), (entity!.Customer.Fields["CUSTOMER_COMPANY"], entity.BusinessId));
        Assert.Null((await Repo(db).CustomerProfileFor(1, 999, default))!.BusinessId); // unknown entity: the person
        Assert.Null(await Repo(db).CustomerProfileFor(2, null, default)); // locked customer
    }

    [Fact]
    public async Task CreatingBusinessReturnsTheLegalEntityReadyToSelectInDraft()
    {
        await using var db = Seed();
        var repo = Repo(db);
        var created = await repo.CreateCustomer(
            new(
                "Trần Bình",
                "0914567890",
                "binh@x.vn",
                "Công ty Bình",
                "0104567890",
                "Hà Nội",
                "BUSINESS",
                ContactTitle: "Trưởng phòng mua hàng",
                Representative: "Lê Đại Diện",
                CompanyPhone: "0241234567",
                CompanyEmail: "info@binh.vn"
            ),
            1,
            default
        );

        Assert.NotNull(created.BusinessId);
        var persisted = await repo.CustomerProfileFor(created.Id, created.BusinessId, default);
        Assert.Equal(created.BusinessId, persisted!.BusinessId);
        Assert.Equal("Công ty Bình", created.Fields["CUSTOMER_COMPANY"]);
        // Bên A names the representative and the company's phone and email; the account is the contact person, kept apart.
        Assert.Equal("Lê Đại Diện", created.Fields["CUSTOMER_CONTACT_NAME"]);
        Assert.Equal("info@binh.vn", created.Fields["CUSTOMER_EMAIL"]);
        Assert.Equal(
            ("Trần Bình", "Trưởng phòng mua hàng", "0914567890", "binh@x.vn"),
            (
                created.Fields[ReviewLink.LiaisonName],
                created.Fields[ReviewLink.LiaisonTitle],
                created.Fields[ReviewLink.LiaisonPhone],
                created.Fields[ReviewLink.LiaisonEmail]
            )
        );
        Assert.Equal(
            ("0914567890", "binh@x.vn"),
            (ReviewLink.ContactPhone(created.Fields, null), ReviewLink.ContactEmail(created.Fields, null))
        );
        Assert.Equal("0104567890", created.Fields["CUSTOMER_TAX_CODE"]);
    }

    [Fact]
    public async Task CreatingCustomerValidatesTheSelectedType()
    {
        await using var db = Seed();
        var repo = Repo(db);
        var input = new CustomerInput("Trần Bình", "0914567890", null, "Công ty Bình", null, null, "BUSINESS");
        await Assert.ThrowsAsync<ArgumentException>(() => repo.CreateCustomer(input, 1, default));
        await Assert.ThrowsAsync<ArgumentException>(() => repo.CreateCustomer(input with { PartyType = "PERSON" }, 1, default));

        var person = await repo.CreateCustomer(input with { PartyType = "PERSON", Company = null }, 1, default);
        Assert.Null(person.BusinessId);
        Assert.Empty(await repo.Businesses(person.Id, default));
    }

    [Fact]
    public async Task GroupNeedsItsNameAndEveryCompanyARepresentative()
    {
        await using var db = Seed();
        var repo = Repo(db);
        var input = new CustomerInput(
            "Phạm Liên",
            "0915550000",
            "lien@x.vn",
            "Công ty con 1",
            "0109990001",
            "Hà Nội",
            "GROUP",
            Representative: "Ngô Đại Diện"
        );
        await Assert.ThrowsAsync<ArgumentException>(() => repo.CreateCustomer(input, 1, default)); // no group name
        await Assert.ThrowsAsync<ArgumentException>(() =>
            repo.CreateCustomer(input with { GroupName = "Tổng công ty X", Representative = null }, 1, default)
        );

        var created = await repo.CreateCustomer(input with { GroupName = "Tổng công ty X" }, 1, default);
        var account = await db.Customers.SingleAsync(c => c.CustomerId == created.Id);
        Assert.Equal(("GROUP", "Tổng công ty X"), (account.CustomerPartyType, account.CustomerGroupName));
        await repo.CreateBusiness(created.Id, new("Công ty con 2", "0109990002", "Đà Nẵng", "Võ Đại Diện", "0236111222"), 1, default);
        Assert.Equal(["Công ty con 1", "Công ty con 2"], (await repo.Businesses(created.Id, default)).Select(b => b.Name));
    }

    [Fact]
    public async Task TheCompanyCarriesTheRestOfBenA_TitleFaxAndBankAccount()
    {
        await using var db = Seed();
        var repo = Repo(db);
        var created = await repo.CreateCustomer(
            new CustomerInput(
                "Lê Liên Hệ",
                "0915550011",
                "lh@x.vn",
                "Công ty Ba Sao",
                "0109990011",
                "Hà Nội",
                "BUSINESS",
                Representative: "Nguyễn Thành Ý",
                RepresentativeTitle: "Giám đốc",
                Fax: "(+84-4) 3 569-0588",
                BankAccountNumber: "131986829",
                BankName: "Ngân hàng TMCP Á Châu"
            ),
            1,
            default
        );
        var f = created.Fields;
        Assert.Equal(
            ("Giám đốc", "(+84-4) 3 569-0588", "131986829", "Ngân hàng TMCP Á Châu"),
            (f["CUSTOMER_CONTACT_TITLE"], f["CUSTOMER_FAX"], f["CUSTOMER_BANK_ACCOUNT_NUMBER"], f["CUSTOMER_BANK_NAME"])
        );
        var added = await repo.CreateBusiness(
            created.Id,
            new("Công ty Bốn Sao", "0109990012", "Đà Nẵng", "Võ Đại Diện", BankName: "VCB"),
            1,
            default
        );
        Assert.Equal(("VCB", ""), (added.BankName, added.Fax));
    }

    [Fact]
    public async Task APersonKeepsTheContactApartFromWhoTheContractNames()
    {
        await using var db = Seed();
        var repo = Repo(db);
        var created = await repo.CreateCustomer(
            new CustomerInput(
                "Trần Liên Hệ",
                "0915550021",
                "lienhe@x.vn",
                null,
                "8012345678",
                "Hà Nội",
                "PERSON",
                ContactTitle: "Con trai",
                Representative: "Trần Văn Chủ",
                CompanyPhone: "0915550022",
                CompanyEmail: "chu@x.vn",
                BankAccountNumber: "123456",
                BankName: "VCB"
            ),
            1,
            default
        );
        var f = created.Fields;
        // Bên A is the holder; the account is the contact person, who gets the link and the OTP but never reaches the Word.
        Assert.Equal(
            ("Trần Văn Chủ", "Trần Văn Chủ", "0915550022", "chu@x.vn", "8012345678", "123456", "VCB"),
            (
                f["CUSTOMER_COMPANY"],
                f["CUSTOMER_CONTACT_NAME"],
                f["CUSTOMER_CONTACT_PHONE"],
                f["CUSTOMER_EMAIL"],
                f["CUSTOMER_TAX_CODE"],
                f["CUSTOMER_BANK_ACCOUNT_NUMBER"],
                f["CUSTOMER_BANK_NAME"]
            )
        );
        Assert.Equal(("Trần Liên Hệ", "Con trai"), (f[ReviewLink.LiaisonName], f[ReviewLink.LiaisonTitle]));
        Assert.Equal(("0915550021", "lienhe@x.vn"), (ReviewLink.ContactPhone(f, null), ReviewLink.ContactEmail(f, null)));
        // An older person without a holder: the contact person is also who the contract names.
        var plain = await repo.CreateCustomer(
            new CustomerInput("Ngô Một Mình", "0915550023", null, null, null, "Huế", "PERSON"),
            1,
            default
        );
        Assert.Equal(("Ngô Một Mình", "0915550023"), (plain.Fields["CUSTOMER_CONTACT_NAME"], plain.Fields["CUSTOMER_CONTACT_PHONE"]));
    }

    [Fact]
    public void WithoutAContactPersonTheContractPhoneAndEmailAreUsed()
    {
        var fields = new Dictionary<string, string> { ["CUSTOMER_CONTACT_PHONE"] = "0912000111", ["CUSTOMER_EMAIL"] = "a@x.vn" };
        Assert.Equal(("0912000111", "a@x.vn"), (ReviewLink.ContactPhone(fields, "0988000999"), ReviewLink.ContactEmail(fields, "b@x.vn")));
    }
}
