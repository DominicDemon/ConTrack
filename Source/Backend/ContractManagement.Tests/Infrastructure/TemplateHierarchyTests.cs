using System.Text.Json;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Tests.Infrastructure;

/// <summary>Template library (Tạo mẫu văn bản) and documents attached to a contract (019-template-parent.sql).</summary>
public class TemplateHierarchyTests
{
    private static readonly InternalUser Manager = new(1, "Hành chính", "hc", ["template.manage", "draft.write", "draft.manage.all"]);
    private static readonly InternalUser Sale = new(2, "Sale", "sale", ["draft.write"]);

    private static ContractTemplate Template(long id, int type, long? parent = null, bool active = true) =>
        new()
        {
            ContractTemplateId = id,
            ContractTemplateCode = "T" + id,
            ContractTemplateName = "Mẫu " + id,
            ContractTemplateDocumentType = type,
            ParentTemplateId = parent,
            IsActive = active,
            CreatedDate = DateTime.UtcNow,
        };

    private static ContractDocument Document(long id, long template, int type, long employee = 2, long customer = 10) =>
        new()
        {
            ContractDocumentId = id,
            ContractTemplateId = template,
            ContractDocumentType = type,
            EmployeeId = employee,
            CustomerId = customer,
            ContractDocumentName = "Văn bản " + id,
            ContractDocumentCode = "HD-" + id,
            CreatedDate = DateTime.UtcNow.AddMinutes(id),
            RowVersion = [],
        };

    private static async Task<(MasterDbContext Db, InternalRepository Repository)> Seed()
    {
        var db = new MasterDbContext(new DbContextOptionsBuilder<MasterDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        // 1: contract template with 2 (appendix) and 3 (handover) attached; 4: another contract template; 5: a free appendix.
        // The five built-in document types (020-document-categories.sql).
        db.DocumentCategories.AddRange(
            Enumerable
                .Range(1, 5)
                .Select(type => DocumentRules.For(type))
                .Select(rule => new DocumentCategory
                {
                    DocumentCategoryId = rule.Type,
                    DocumentCategoryName = "Loại " + rule.Type,
                    IsActive = true,
                    EffectiveLabel = rule.EffectiveLabel,
                    ExpireShown = rule.ExpireShown,
                    ExpireLabel = rule.ExpireLabel,
                    ItemsLabel = rule.ItemsLabel,
                    CreatedDate = DateTime.UtcNow,
                })
        );
        db.ContractTemplates.AddRange(Template(1, 1), Template(2, 2, 1), Template(3, 3, 1), Template(4, 1), Template(5, 2));
        // 100 is signed (21/08/2026, 23:30 in Vietnam = 16:30 UTC); 102 is a contract still being drafted.
        var contract = Document(100, 1, 1);
        contract.ContractDocumentStatus = ContractDocumentStatus.Signed;
        contract.ContractDocumentCurrentVersionId = 1000;
        db.ContractDocuments.AddRange(contract, Document(101, 2, 2), Document(102, 1, 1));
        db.ContractVersions.Add(
            new ContractVersion
            {
                ContractVersionId = 1000,
                ContractDocumentId = 100,
                ContractVersionVersionNo = 1,
                ContractVersionCurrencycode = "VND",
                ContractVersionSigndate = new DateTime(2026, 8, 21, 16, 30, 0, DateTimeKind.Utc),
                ContractVersionIslocked = true,
                ContractVersionRowversion = [1],
            }
        );
        db.ContractDynamicValues.Add(
            new ContractDynamicValue
            {
                ContractDynamicValueId = 1,
                ContractDocumentId = 100,
                ContractVersionId = 1000,
                FieldKey = InternalRepository.SnapshotKey,
                FieldValue = JsonSerializer.Serialize(
                    new DraftContent
                    {
                        TemplateId = 1,
                        CustomerId = 10,
                        Name = "Cung cấp phần mềm cân Mắt Thần",
                        ContractNumber = "DTC-HĐKT-20260821-01",
                        Totals = new(10_000_000, 0, 1_000_000, 11_000_000),
                        Items = [new DraftItem(null, "Phần mềm cân", 1, 10_000_000, 0, 0)],
                        TemplateSnapshot = new(1, "Mẫu 1", "1", false, [], [new("BODY", "Nội dung", "")]),
                    },
                    InternalRepository.Json
                ),
            }
        );
        db.Employees.Add(
            new Employee
            {
                EmployeeId = 2,
                EmployeeDisplayName = "Sale",
                EmployeeUsername = "sale",
                EmployeeCode = "S",
                EmployeeStatus = "ACTIVE",
                EmployeePasswordHash = "x",
            }
        );
        db.Customers.Add(
            new Customer
            {
                CustomerId = 10,
                CustomerDisplayName = "Trường Lộc",
                CustomerPersonalPhone = "0900000001",
                CustomerPasswordHash = "x",
            }
        );
        db.ContractDocumentRelations.Add(
            new ContractDocumentRelation
            {
                ParentDocumentId = 100,
                ChildDocumentId = 101,
                ContractDocumentRelationType = InternalRepository.ChildRelation,
                CreatedDate = DateTime.UtcNow,
            }
        );
        await db.SaveChangesAsync();
        return (db, new InternalRepository(db, new InternalTemplateStorage(Path.GetTempPath())));
    }

    [Fact]
    public async Task PrintFormatIsScopedToTemplateAndRequiresManagementPermission()
    {
        var (db, _) = await Seed();
        await using var database = db;
        var settings = new ContractFormatSettings(db);
        var first = ContractFormat.Default with { BodyFontSize = 11, MarginLeftMm = 16 };
        var second = ContractFormat.Default with { BodyFontSize = 15, MarginLeftMm = 34 };
        await settings.Save(1, first, Manager, default);
        await settings.Save(4, second, Manager, default);
        Assert.Equal(403, (await Assert.ThrowsAsync<InternalAppException>(() => settings.Save(1, second, Sale, default))).Status);
        Assert.Equal(first, await ContractFormatSettings.Read(db, 1, default));
        Assert.Equal(second, await ContractFormatSettings.Read(db, 4, default));
        Assert.Equal(ContractFormat.Default, await ContractFormatSettings.Read(db, 2, default));
    }

    [Fact]
    public async Task OnlyAChildTypeAttachesAndOnlyToAnActiveContractTemplate()
    {
        var (db, repository) = await Seed();
        await using var _ = db;

        var attached = await repository.UpdateTemplate(5, new("Phụ lục giá", 2, 4), Manager, default);
        Assert.Equal(4, attached.ParentTemplateId);
        Assert.Equal("Mẫu 4", attached.ParentName);

        // A contract template is never a child; a child never hangs under another child.
        await Assert.ThrowsAsync<ArgumentException>(() => repository.UpdateTemplate(4, new("Mẫu 4", 1, 1), Manager, default));
        Assert.Equal(
            404,
            (await Assert.ThrowsAsync<InternalAppException>(() => repository.UpdateTemplate(5, new("x", 2, 2), Manager, default))).Status
        );
        // A contract template with children keeps its type.
        await Assert.ThrowsAsync<ArgumentException>(() => repository.UpdateTemplate(1, new("Mẫu 1", 2, null), Manager, default));
        Assert.Equal(
            403,
            (await Assert.ThrowsAsync<InternalAppException>(() => repository.UpdateTemplate(5, new("x", 2, null), Sale, default))).Status
        );
    }

    [Fact]
    public async Task HiddenTemplatesStayInTheLibraryAndCanBeRestored()
    {
        var (db, repository) = await Seed();
        await using var _ = db;

        await repository.DeleteTemplate(3, Manager, default);
        var library = await repository.TemplateLibrary(default);
        Assert.Equal(5, library.Count);
        Assert.False(library.Single(t => t.Id == 3).Active);
        Assert.Equal(2, library.Single(t => t.Id == 1).ChildCount);
        Assert.Equal(2, library.Single(t => t.Id == 1).DocumentCount); // the signed contract 100 and the draft 102
        Assert.DoesNotContain(await repository.Templates(default), t => t.Id == 3);

        Assert.True((await repository.RestoreTemplate(3, Manager, default)).Active);
        Assert.Equal(404, (await Assert.ThrowsAsync<InternalAppException>(() => repository.RestoreTemplate(3, Manager, default))).Status);
    }

    [Fact]
    public async Task AContractListsItsAttachedDocumentsAndChildTemplates()
    {
        var (db, repository) = await Seed();
        await using var _ = db;

        var contract = await repository.Related(100, Sale, default);
        Assert.Null(contract.Parent);
        Assert.Equal([101L], contract.Children.Select(c => c.Id));
        Assert.Equal([2L, 3L], contract.ChildTemplates.Select(t => t.Id));

        var appendix = await repository.Related(101, Sale, default);
        Assert.Equal(100, appendix.Parent?.Id);
        Assert.Empty(appendix.ChildTemplates);
        // Another sale's contract is not theirs to read.
        Assert.Equal(
            403,
            (
                await Assert.ThrowsAsync<InternalAppException>(() =>
                    repository.Related(100, new InternalUser(3, "Sale khác", "s2", ["draft.write"]), default)
                )
            ).Status
        );
    }

    [Fact]
    public async Task ADependentDocumentFollowsASignedContractOfTheSameCustomer()
    {
        var (db, repository) = await Seed();
        await using var _ = db;

        // Any template of a dependent type: a child template of the contract's template (3) or a free one (5).
        await repository.CheckChildDocument(100, new DraftContent { TemplateId = 3, CustomerId = 10 }, Sale, default);
        await repository.CheckChildDocument(100, new DraftContent { TemplateId = 5, CustomerId = 10 }, Sale, default);
        // Not a contract template, not another customer, not a contract that is not signed yet.
        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.CheckChildDocument(100, new DraftContent { TemplateId = 4, CustomerId = 10 }, Sale, default)
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.CheckChildDocument(100, new DraftContent { TemplateId = 3, CustomerId = 11 }, Sale, default)
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.CheckChildDocument(102, new DraftContent { TemplateId = 3, CustomerId = 10 }, Sale, default)
        );
        // Only a contract takes attached documents.
        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.CheckChildDocument(101, new DraftContent { TemplateId = 3, CustomerId = 10 }, Sale, default)
        );
        Assert.Equal(
            404,
            (
                await Assert.ThrowsAsync<InternalAppException>(() =>
                    repository.CheckChildDocument(999, new DraftContent { TemplateId = 3, CustomerId = 10 }, Sale, default)
                )
            ).Status
        );
    }

    [Fact]
    public async Task ASignedContractOffersEveryDependentTemplateAndItsOwnValues()
    {
        var (db, repository) = await Seed();
        await using var _ = db;

        var source = await repository.DependentSource(100, Sale, default);
        // Its own child templates first, then the others; never a contract template.
        Assert.Equal([2L, 3L, 5L], source.Templates.Select(t => t.Id));
        Assert.Equal([true, true, false], source.Templates.Select(t => t.Suggested));
        Assert.Equal("Loại 3", source.Templates.Single(t => t.Id == 3).TypeName);
        Assert.Equal("HD-100", source.ParentValues[DependentDocuments.ContractNumber]);
        Assert.Equal("Cung cấp phần mềm cân Mắt Thần", source.ParentValues[DependentDocuments.ContractName]);
        // Signed at 23:30 in Vietnam: the 21st, not the 22nd and not UTC's date shifted the other way.
        Assert.Equal("21/08/2026", source.ParentValues[DependentDocuments.SignDate]);
        Assert.Equal("ngày 21 tháng 08 năm 2026", source.ParentValues[DependentDocuments.SignDateText]);
        Assert.Equal("11.000.000", source.ParentValues[DependentDocuments.TotalAmount]);
        Assert.StartsWith("Mười một triệu", source.ParentValues[DependentDocuments.TotalAmountWords]);
        Assert.Contains("Phần mềm cân", source.ParentValues[DependentDocuments.ItemList]);

        await Assert.ThrowsAsync<ArgumentException>(() => repository.DependentSource(102, Sale, default));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.DependentSource(101, Sale, default));
        Assert.Equal(
            403,
            (
                await Assert.ThrowsAsync<InternalAppException>(() =>
                    repository.DependentSource(100, new InternalUser(3, "Sale khác", "s2", ["draft.write"]), default)
                )
            ).Status
        );
    }

    [Fact]
    public void APaymentRequestNamesItsInstalmentAndADocumentItsDateInWords()
    {
        var content = new DraftContent
        {
            ParentMilestoneKey = "m2",
            ParentValues = new() { [DependentDocuments.ContractNumber] = "DTC-HĐKT-01" },
        };
        DependentDocuments.SetMilestone(content, [new("m1", "Đợt 1", "T", 50, 5_000_000), new("m2", "Đợt 2", "T", 33.33m, 3_333_000)]);
        Assert.Equal("Đợt 2", content.ParentValues[DependentDocuments.MilestoneTitle]);
        Assert.Equal("33,33%", content.ParentValues[DependentDocuments.MilestonePercent]);
        content.ParentMilestoneKey = null;
        DependentDocuments.SetMilestone(content, []);
        Assert.False(content.ParentValues.ContainsKey(DependentDocuments.MilestoneTitle));
        Assert.Equal("DTC-HĐKT-01", content.ParentValues[DependentDocuments.ContractNumber]);
        Assert.Equal("ngày 07 tháng 12 năm 2026", DependentDocuments.DateText(new DateOnly(2026, 12, 7)));
    }
}
