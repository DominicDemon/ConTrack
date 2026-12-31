using ContractManagement.Domain.Internal;

namespace ContractManagement.Tests.Domain;

public class DraftSendCompletenessTests
{
    [Fact]
    public void WordDraftRequiresCustomerAndNumberedClausesButNotProviderBeforeSending()
    {
        var template = new TemplateDefinition(1, "Mẫu", "1", false, [], [], WordStorageKey: "source.docx");
        var draft = new DraftContent
        {
            TemplateSnapshot = template,
            Terms = [new("heading", "ĐẠI DIỆN BÊN A", "", false), new("article", "Điều 1. Phạm vi", " ", false)],
        };
        var issues = DraftValidation.SendIssues(draft);
        Assert.Contains(issues, i => i.Path == "fields.CUSTOMER_ADDRESS");
        Assert.DoesNotContain(issues, i => i.Path.StartsWith("fields.PROVIDER_"));
        Assert.Single(issues, i => i.Path == "terms");
        foreach (var field in DraftCompletionPolicy.PartyFields.Where(f => f.Required && f.Key.StartsWith("CUSTOMER_")))
            draft.Fields[field.Key] = "Đã bổ sung";
        draft.Terms[1] = draft.Terms[1] with { Content = "Cung cấp phần mềm theo phụ lục." };
        Assert.Empty(DraftValidation.SendIssues(draft));
    }

    [Fact]
    public void WordClauseWhoseTextWasSplitIntoSubSectionsIsComplete()
    {
        // "ĐIỀU 2" followed by "2.1 NỘI DUNG…": the upload made the sub-heading its own section, leaving the clause empty.
        var template = new TemplateDefinition(1, "Mẫu", "1", false, [], [], WordStorageKey: "source.docx");
        var draft = new DraftContent
        {
            TemplateSnapshot = template,
            Terms =
            [
                new("w41", "ĐIỀU 1: NỘI DUNG HỢP ĐỒNG", "", false),
                new("w42", "DTC và Khách hàng cùng đồng ý…", "", false),
                new("w43", "ĐIỀU 2: CHẾ ĐỘ VẬN HÀNH", "", false),
                new("w44", "2.1 NỘI DUNG:", "Đảm bảo phần mềm hoạt động.", false),
                new("w59", "ĐIỀU 3: ĐƠN GIÁ", "", false),
                new("w77", "ĐIỀU 4: THANH TOÁN", "Tiền mặt hoặc chuyển khoản.", false),
            ],
        };
        var terms = DraftValidation.SendIssues(draft).Where(i => i.Path == "terms").Select(i => i.Message).ToList();
        // Only the clause with nothing under it before the next one is still missing.
        Assert.Equal(["Thiếu nội dung điều khoản “ĐIỀU 3: ĐƠN GIÁ”."], terms);
    }

    [Theory]
    [InlineData("BUSINESS", true, false)]
    [InlineData("PERSON", false, true)]
    public void ABusinessNeedsItsTaxCodeAPersonThePhoneAndBothTheAddress(string party, bool tax, bool phone)
    {
        // Even a template that marks the tax code required does not ask a person for it.
        var template = DraftCompletionPolicy.UpgradeTemplate(
            new TemplateDefinition(
                1,
                "Mẫu",
                "1",
                false,
                [new("CUSTOMER_TAX_CODE", "Mã số thuế", true)],
                [new("a", "Điều 1", "Nội dung")],
                WordStorageKey: "source.docx"
            )
        );
        var draft = new DraftContent
        {
            TemplateId = 1,
            CustomerId = 1,
            PartyType = party,
            Name = "Hợp đồng",
            Terms = template.Terms.ToList(),
        };
        var paths = DraftValidation.SendIssues(InternalDraftPolicy.Prepare(draft, template)).Select(i => i.Path).ToList();
        Assert.Equal(tax, paths.Contains("fields.CUSTOMER_TAX_CODE"));
        Assert.Contains("fields.CUSTOMER_ADDRESS", paths);
        Assert.Equal(phone, paths.Contains("fields.CUSTOMER_CONTACT_PHONE"));
    }

    [Fact]
    public void ManualDraftStillRequiresProviderBeforeSending()
    {
        var draft = new DraftContent
        {
            TemplateSnapshot = new TemplateDefinition(1, "Mẫu", "1", false, [], []),
            Terms = [new("a", "Điều 1", "Nội dung", true)],
        };
        Assert.Contains(DraftValidation.SendIssues(draft), i => i.Path == "fields.PROVIDER_REPRESENTATIVE_NAME");
    }
}
