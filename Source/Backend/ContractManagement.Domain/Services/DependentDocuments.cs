namespace ContractManagement.Domain.Internal;

/// <summary>
/// A document made after a contract is signed (appendix, handover or acceptance record, payment request) prints values of that
/// contract: its number, name, signing date, value and items. The server copies them from the contract when the document is
/// created (<see cref="DraftContent.ParentValues"/>); they are never typed and a template uses them as {{PARENT_…}}.
/// </summary>
public static class DependentDocuments
{
    public const string ContractNumber = "PARENT_CONTRACT_NUMBER",
        ContractName = "PARENT_CONTRACT_NAME",
        SignDate = "PARENT_SIGN_DATE",
        SignDateText = "PARENT_SIGN_DATE_TEXT",
        TotalAmount = "PARENT_TOTAL_AMOUNT",
        TotalAmountWords = "PARENT_TOTAL_AMOUNT_WORDS",
        ItemList = "PARENT_ITEM_LIST",
        MilestoneTitle = "MILESTONE_TITLE",
        MilestonePercent = "MILESTONE_PERCENT";

    /// <summary>The date of the document itself in words: "ngày 07 tháng 12 năm 2026".</summary>
    public const string EffectiveDateText = "EFFECTIVE_DATE_TEXT";

    public static readonly string[] ParentKeys =
    [
        ContractNumber,
        ContractName,
        SignDate,
        SignDateText,
        TotalAmount,
        TotalAmountWords,
        ItemList,
    ];
    public static readonly string[] Keys = [.. ParentKeys, MilestoneTitle, MilestonePercent];

    public static string DateText(DateOnly date) => $"ngày {date:dd} tháng {date:MM} năm {date:yyyy}";

    /// <summary>A payment request: the title and share of the instalment it asks for ("Đợt 2", "50%"), or nothing.</summary>
    public static void SetMilestone(DraftContent content, IReadOnlyList<DraftMilestone> milestones)
    {
        var chosen = milestones.FirstOrDefault(m => m.Key == content.ParentMilestoneKey);
        if (chosen is null && content.ParentValues is null)
            return;
        var values = content.ParentValues ??= [];
        values.Remove(MilestoneTitle);
        values.Remove(MilestonePercent);
        if (chosen is null)
            return;
        values[MilestoneTitle] = chosen.Title;
        if (chosen.Percent > 0)
            values[MilestonePercent] = chosen.Percent.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")) + "%";
    }
}
