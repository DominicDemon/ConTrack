namespace ContractManagement.Domain.Internal;

/// <summary>A paper sent with the contract (invoice, power of attorney…): copies sent, to be returned, returned.</summary>
public sealed record PaperItem(string Name, int Sent, int ExpectedReturn, int Returned);

/// <summary>Paper copies of a contract: printed, sent to the customer, and returned signed to the company.</summary>
public static class PaperCopyPolicy
{
    public const int DefaultReturnDays = 7,
        MaxReturnDays = 365,
        MaxItems = 50,
        MaxItemName = 200;

    /// <summary>Days before the deadline from which a missing copy is flagged as due soon.</summary>
    public const int DueSoonDays = 2;

    /// <returns>Why the numbers are refused, or null when they are valid.</returns>
    public static string? Problem(
        int? printed,
        int? expectedReturn,
        int sent = 0,
        DateOnly? sentDate = null,
        int returned = 0,
        DateOnly? returnedDate = null,
        DateOnly? today = null,
        int returnDays = DefaultReturnDays,
        IReadOnlyList<PaperItem>? items = null
    )
    {
        if (printed is not >= 1)
            return "Số bản in phải từ 1 trở lên.";
        if (expectedReturn is not >= 0 || expectedReturn > printed)
            return "Số bản khách gửi lại phải từ 0 đến số bản in.";
        if (sent < 0 || sent > printed)
            return "Số bản đã gửi phải từ 0 đến số bản in.";
        if (sent > 0 && sent < expectedReturn)
            return "Số bản đã gửi không được ít hơn số bản khách phải gửi lại.";
        if (returned < 0 || returned > sent)
            return "Số bản đã nhận lại phải từ 0 đến số bản đã gửi.";
        if (sent > 0 && sentDate is null)
            return "Hãy nhập ngày gửi.";
        if (returned > 0 && returnedDate is null)
            return "Hãy nhập ngày nhận lại.";
        if (sentDate > today || returnedDate > today)
            return "Ngày gửi và ngày nhận không được sau hôm nay.";
        if (returnedDate < sentDate)
            return "Ngày nhận lại không được trước ngày gửi.";
        if (returnDays is < 1 or > MaxReturnDays)
            return $"Số ngày dự kiến nhận lại phải từ 1 đến {MaxReturnDays}.";
        if (items is null)
            return null;
        if (items.Count > MaxItems)
            return $"Tối đa {MaxItems} chứng từ đi kèm.";
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Name) || item.Name.Trim().Length > MaxItemName)
                return $"Tên chứng từ phải có từ 1 đến {MaxItemName} ký tự.";
            if (item.Sent < 0 || item.ExpectedReturn < 0 || item.ExpectedReturn > item.Sent)
                return $"Chứng từ \"{item.Name.Trim()}\": số bản cần nhận lại phải từ 0 đến số bản gửi.";
            if (item.Returned < 0 || item.Returned > item.Sent)
                return $"Chứng từ \"{item.Name.Trim()}\": số bản đã nhận lại phải từ 0 đến số bản gửi.";
        }
        return null;
    }

    /// <summary>The customer still holds copies they must send back: of the contract or of a paper sent with it.</summary>
    public static bool Outstanding(int expectedReturn, int returned, IReadOnlyList<PaperItem>? items) =>
        returned < expectedReturn || items?.Any(item => item.Returned < item.ExpectedReturn) == true;

    /// <returns>Days left until the copies are due back (negative = overdue), or null when nothing is awaited.</returns>
    public static int? DaysLeft(
        int sent,
        DateOnly? sentDate,
        int returnDays,
        int expectedReturn,
        int returned,
        IReadOnlyList<PaperItem>? items,
        DateOnly today
    ) =>
        sent > 0 && sentDate is { } date && Outstanding(expectedReturn, returned, items)
            ? date.AddDays(returnDays).DayNumber - today.DayNumber
            : null;
}
