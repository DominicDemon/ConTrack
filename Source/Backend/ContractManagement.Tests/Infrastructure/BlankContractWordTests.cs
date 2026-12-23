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
        Assert.Contains("Fax: 024 3569 0588", filled);
        Assert.Contains("Tại ngân hàng: VCB", filled);
        Assert.Contains("Chức vụ:", filled);                       // no value: the placeholder is cleared, the label stays
        Assert.Contains("Bên B: {{PROVIDER_LEGAL_NAME}}", filled);  // Bên B is left to Fill
    }
}
