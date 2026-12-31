using System.Globalization;
using System.Text;

namespace ContractManagement.Application.Common.Paging;

/// <summary>What a list screen asks for: the text searched, the page (from 1) and the column sorted by. Filters of one list are in its own query.</summary>
public record ListQuery(string? Search = null, int Page = 1, string? Sort = null, bool Desc = false);

/// <param name="Total">Rows that match the search and filters, on every page.</param>
/// <param name="Counts">The numbers shown on the screen's cards and filters.</param>
public record ListPage<T>(List<T> Items, int Total, int Page, int PageSize, Dictionary<string, int> Counts);

/// <summary>
/// Search, order and pages of the list screens, done on the server the way the browser did it (list-tools.tsx): the search ignores
/// case and Vietnamese accents, text sorts in Vietnamese order with numbers by value, 10 rows a page.
/// </summary>
public static class ListPaging
{
    public const int PageSize = 10;

    private const CompareOptions Options = CompareOptions.IgnoreCase | CompareOptions.NumericOrdering;
    private static readonly CompareInfo Vietnamese = new CultureInfo("vi-VN").CompareInfo;

    /// <summary>Lower case without Vietnamese accents, so "hop dong" finds "Hợp đồng".</summary>
    public static string Plain(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";
        var text = new StringBuilder(value.Length);
        foreach (var c in value.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) is not UnicodeCategory.NonSpacingMark)
                text.Append(c == 'đ' ? 'd' : c);
        return text.ToString();
    }

    /// <summary>Whether a field contains the search text; an empty search matches every row.</summary>
    public static Func<T, bool> Search<T>(string? search, Func<T, string?[]> fields)
    {
        var term = Plain(search);
        return term.Length == 0 ? _ => true : row => fields(row).Any(field => Plain(field).Contains(term, StringComparison.Ordinal));
    }

    /// <summary>The same for rows of an anonymous type, whose type is taken from the rows.</summary>
    public static Func<T, bool> Search<T>(IEnumerable<T> _, string? search, Func<T, string?[]> fields) => Search(search, fields);

    /// <summary>Orders the rows by a column (rows that tie keep their order) and cuts the page. A page past the end gives the last one.</summary>
    public static (List<T> Items, int Total, int Page) Cut<T>(IEnumerable<T> rows, ListQuery query, Func<T, object?>? key)
    {
        if (query.Page is < 1 or > 1_000_000)
            throw new ArgumentException("Trang không hợp lệ.");
        var ordered =
            key is null ? rows.ToList()
            : query.Desc ? rows.OrderByDescending(key, ByValue).ToList()
            : rows.OrderBy(key, ByValue).ToList();
        var page = Math.Min(query.Page, Math.Max(1, (ordered.Count + PageSize - 1) / PageSize));
        return (ordered.Skip((page - 1) * PageSize).Take(PageSize).ToList(), ordered.Count, page);
    }

    /// <summary>Empty values last; numbers, dates and yes/no by value; text in Vietnamese order.</summary>
    private static readonly Comparer<object?> ByValue = Comparer<object?>.Create(
        (a, b) =>
        {
            var (noA, noB) = (a is null or "", b is null or "");
            return noA || noB ? noA.CompareTo(noB)
                : a is string x && b is string y ? Vietnamese.Compare(x, y, Options)
                : Comparer<object?>.Default.Compare(a, b);
        }
    );
}
