using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Persistence.Master;

namespace ContractManagement.Tests.Infrastructure;

/// <summary>A template without a Word of its own opens InternalWordDocument.BlankContract in OnlyOffice.</summary>
public class BlankContractWordTests
{
    [Fact]
    public void ATemplateWithoutWordGetsTheBlankContractWhoseFieldsTheDraftKnows()
    {
        var template = new TemplateDefinition(7, "Mẫu điều khoản", "v1", true, DraftCompletionPolicy.PartyFields.ToList(), [new("T1", "Điều 1", "Nội dung")]);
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
        var filled = InternalWordDocument.Blocks(InternalWordDetails.FillParty(bytes, new Dictionary<string, string> {
            ["CUSTOMER_COMPANY"] = "CÔNG TY BA SAO", ["CUSTOMER_FAX"] = "024 3569 0588", ["CUSTOMER_BANK_NAME"] = "VCB" }, clearMissing: true)).Select(b => b.Text).ToList();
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
        Assert.Contains("Bên B: {{PROVIDER_LEGAL_NAME}}", filled);  // Bên B is left to Fill
        Assert.Contains("{{PROVIDER_ADDRESS}}", filled);
    }
}
