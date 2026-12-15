using ContractManagement.Application.Features.Internal;
using ContractManagement.Infrastructure.Persistence.Master;

namespace ContractManagement.Tests.Infrastructure;

public class WordTemplateFingerprintTests
{
    private static WordTemplateInput Input(string name = "Mẫu") =>
        new("mau.docx", "AA==", "AA==", name, 1, [], [], [], "token");

    [Fact]
    public void A_preview_without_rows_or_layouts_matches_a_save_sending_empty_lists()
    {
        // OnlyOffice previews send no rows/layouts; "Lưu thay đổi" sends []: the same template, so the preview stays valid.
        var preview = Input();
        var save = Input() with { Tables = [], Additions = [], Rows = [], Layouts = [] };
        Assert.Equal(InternalWordTemplates.Fingerprint(preview), InternalWordTemplates.Fingerprint(save));
    }

    [Fact]
    public void A_real_change_still_needs_a_new_preview()
    {
        Assert.NotEqual(InternalWordTemplates.Fingerprint(Input("Mẫu A")), InternalWordTemplates.Fingerprint(Input("Mẫu B")));
    }
}
