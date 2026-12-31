using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Tests.Infrastructure;

/// <summary>A template without a Word of its own opens InternalWordDocument.BlankContract in OnlyOffice.</summary>
public class BlankContractWordTests
{
    [Fact]
    public void ATemplateWithoutWordGetsTheBlankContractWhoseFieldsTheDraftKnows()
    {
        var template = new TemplateDefinition(
            7,
            "Mẫu điều khoản",
            "v1",
            true,
            DraftCompletionPolicy.PartyFields.ToList(),
            [new("T1", "Điều 1", "Nội dung")]
        );
        var word = InternalWordTemplates.WithBlankWord(template);
        Assert.Equal(InternalWordTemplates.BlankWordKey, word.WordStorageKey);
        Assert.Equal(word.WordSha256, InternalWordTemplates.WithBlankWord(template).WordSha256); // the same bytes for the whole process
        Assert.NotEmpty(word.Terms);
        // Every {{…}} in it is a party field or a computed value.
        DraftCompletionPolicy.ValidatePlaceholders(word.Terms, DraftCompletionPolicy.PartyFields);
    }

    [Fact]
    public void TheBlankContractHasAnItemsTableAndABenABlockTheEditorFills()
    {
        var bytes = InternalWordDocument.BlankContract();
        Assert.True(InternalWordDocument.HasItemsTable(bytes));
        var filled = InternalWordDocument
            .Blocks(
                InternalWordDetails.FillParty(
                    bytes,
                    new Dictionary<string, string>
                    {
                        ["CUSTOMER_COMPANY"] = "CÔNG TY BA SAO",
                        ["CUSTOMER_FAX"] = "024 3569 0588",
                        ["CUSTOMER_BANK_NAME"] = "VCB",
                    },
                    clearMissing: true
                )
            )
            .Select(b => b.Text)
            .ToList();
        Assert.Contains("Bên A: CÔNG TY BA SAO", filled);
        // Bên A is a table like a real contract: each label cell is followed by its value cell.
        string After(string label) => filled[filled.IndexOf(label) + 1];
        Assert.Equal("024 3569 0588", After("Fax:"));
        Assert.Equal("VCB", After("Tại ngân hàng"));
        // No value: the line leaves Bên A (a shared row only loses that field's label).
        var benA = filled.Skip(filled.IndexOf("Bên A: CÔNG TY BA SAO")).TakeWhile(t => !t.StartsWith("Bên B")).ToList();
        Assert.DoesNotContain("Chức vụ", benA);
        Assert.DoesNotContain("Điện thoại", benA);
        Assert.DoesNotContain("Email", benA);
        Assert.DoesNotContain(filled, t => t.Contains("{{CUSTOMER_") && !t.Contains("CONTACT_NAME")); // only the signer line keeps one
        Assert.Contains("Bên B: {{PROVIDER_LEGAL_NAME}}", filled); // Bên B is left to Fill
        Assert.Contains("{{PROVIDER_ADDRESS}}", filled);
    }

    [Fact]
    public async Task OpeningItInOnlyOfficeKeepsTheAmountsOpenUntilThePricesAreTyped()
    {
        using var db = new MasterDbContext(
            new DbContextOptionsBuilder<MasterDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        var service = new InternalWordTemplates(
            db,
            new InternalTemplateStorage(Path.GetTempPath()),
            new InternalWordDocument(LiveOnlyOffice.Converter()),
            new EphemeralDataProtectionProvider()
        );
        var template = InternalWordTemplates.WithBlankWord(
            new TemplateDefinition(7, "Mẫu", "v1", true, DraftCompletionPolicy.PartyFields.ToList(), [])
        );
        var blank = Convert.ToBase64String(await service.ReadWord(template, default));
        var opened = await service.Extract(new("hop-dong.docx", blank), 5, default);
        var document = new WordTemplateInput(
            "hop-dong.docx",
            opened.DocumentBase64,
            opened.DocumentBase64,
            "Hợp đồng",
            1,
            opened.Blocks,
            [],
            [],
            opened.SourceToken,
            ManualContent: true
        );

        var office = service.OfficeOpen(new(document, new DraftContent { TemplateId = 7 }), template, 5);

        // Filled in here, "0 VND" would stay in the contract whatever is typed in the table afterwards.
        Assert.Contains(InternalWordDocument.Blocks(Convert.FromBase64String(office.DocumentBase64)), b =>
            b.Text.Contains("{{TOTAL_AMOUNT}} VND")
        );
        var draft = new DraftContent
        {
            TemplateId = 7,
            ContractNumber = "DTC-1",
            VatPercent = 10,
            Items = [new(null, "Phần mềm", 2, 1_000_000, 0, 0)],
            Terms = template.Terms.ToList(),
        };
        var printed = InternalWordDocument.Blocks(await service.Render(draft, template, pdf: false, default)).Select(b => b.Text);
        Assert.Contains(printed, t => t.Contains("Tổng giá trị hợp đồng (đã gồm VAT): 2.200.000 VND."));
    }
}
