using ContractManagement.Domains.DTOs.Responses.Quotation;

namespace ContractManagement.Domains.Services.Quotation;

internal sealed record QuotationTaxBreakdown(decimal Rate, decimal Amount);

internal sealed record QuotationSectionTotals(
    decimal Subtotal,
    decimal Discount,
    IReadOnlyList<QuotationTaxBreakdown> TaxBreakdown,
    decimal Tax,
    decimal Total);

internal static class QuotationSectionPricing
{
    public static QuotationSectionTotals Calculate(IEnumerable<QuotationWorkflowItemResponse> source)
    {
        var items = source.ToArray();
        var subtotal = items.Sum(item => item.Quantity * item.UnitPrice);
        var discount = items.Sum(item => item.DiscountAmount);
        var taxBreakdown = items.GroupBy(item => item.TaxRate).OrderBy(group => group.Key)
            .Select(group => new QuotationTaxBreakdown(group.Key,
                group.Sum(item => item.LineTotal - (item.Quantity * item.UnitPrice - item.DiscountAmount))))
            .ToArray();
        return new QuotationSectionTotals(subtotal, discount, taxBreakdown, taxBreakdown.Sum(row => row.Amount),
            items.Sum(item => item.LineTotal));
    }
}
