namespace ContractManagement.Domain.Internal;

/// <summary>Paper copies of a contract: printed, sent to the customer, and returned signed to the company.</summary>
public static class PaperCopyPolicy
{
    /// <returns>Why the numbers are refused, or null when they are valid.</returns>
    public static string? Problem(int? printed, int? expectedReturn, int sent = 0, DateOnly? sentDate = null,
        int returned = 0, DateOnly? returnedDate = null, DateOnly? today = null)
    {
        if (printed is not >= 1) return "Số bản in phải từ 1 trở lên.";
        if (expectedReturn is not >= 0 || expectedReturn > printed) return "Số bản khách gửi lại phải từ 0 đến số bản in.";
        if (sent < 0 || sent > printed) return "Số bản đã gửi phải từ 0 đến số bản in.";
        if (sent > 0 && sent < expectedReturn) return "Số bản đã gửi không được ít hơn số bản khách phải gửi lại.";
        if (returned < 0 || returned > sent) return "Số bản đã nhận lại phải từ 0 đến số bản đã gửi.";
        if (sent > 0 && sentDate is null) return "Hãy nhập ngày gửi.";
        if (returned > 0 && returnedDate is null) return "Hãy nhập ngày nhận lại.";
        if (sentDate > today || returnedDate > today) return "Ngày gửi và ngày nhận không được sau hôm nay.";
        if (returnedDate < sentDate) return "Ngày nhận lại không được trước ngày gửi.";
        return null;
    }
}
