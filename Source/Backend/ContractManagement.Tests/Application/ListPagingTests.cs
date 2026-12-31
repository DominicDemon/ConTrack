using ContractManagement.Application.Common.Paging;

namespace ContractManagement.Tests.Application;

public sealed class ListPagingTests
{
    private sealed record Row(string? Name, int Size);

    private static readonly Row[] Rows = [new("Bình", 2), new("Ánh 10", 1), new("Ánh 9", 3), new(null, 2), new("Đức", 9)];

    [Theory]
    [InlineData("duc", 1)]
    [InlineData("ĐỨC", 1)]
    [InlineData("  anh ", 2)]
    [InlineData("", 5)]
    [InlineData(null, 5)]
    [InlineData("zzz", 0)]
    public void Search_IgnoresCaseAndAccents(string? search, int expected) =>
        Assert.Equal(expected, Rows.Count(ListPaging.Search<Row>(search, r => [r.Name])));

    [Fact]
    public void Sort_IsVietnamese_WithNumbersByValue_AndEmptyLast()
    {
        var (items, total, page) = ListPaging.Cut(Rows, new ListQuery(), r => r.Name);
        Assert.Equal(["Ánh 9", "Ánh 10", "Bình", "Đức", null], items.Select(r => r.Name));
        Assert.Equal((5, 1), (total, page));
    }

    [Fact]
    public void Sort_KeepsTheOrderOfTies_BothWays()
    {
        Assert.Equal(
            ["Đức", "Ánh 9", "Bình", null, "Ánh 10"],
            ListPaging.Cut(Rows, new ListQuery(Desc: true), r => r.Size).Items.Select(r => r.Name)
        );
    }

    [Fact]
    public void Page_IsTenRows_AndAPagePastTheEndGivesTheLastOne()
    {
        var numbers = Enumerable.Range(1, 23).ToList();
        Assert.Equal(Enumerable.Range(11, 10), ListPaging.Cut(numbers, new ListQuery(Page: 2), null).Items);
        var (items, total, page) = ListPaging.Cut(numbers, new ListQuery(Page: 9), null);
        Assert.Equal([21, 22, 23], items);
        Assert.Equal((23, 3), (total, page));
        Assert.Throws<ArgumentException>(() => ListPaging.Cut(numbers, new ListQuery(Page: 0), null));
    }
}
