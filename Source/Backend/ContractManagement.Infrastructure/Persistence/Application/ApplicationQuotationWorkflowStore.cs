using ContractManagement.Domains.DTOs.Requests.Quotation;
using ContractManagement.Infrastructure.Persistence.Application.Models;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Infrastructure.Persistence.Application;

internal sealed class ApplicationQuotationWorkflowStore(DbDtctechContext db) : IQuotationWorkflowStore
{
    public DbSet<QuotationRecord> Quotations => db.QuotationRecords;
    public DbSet<QuotationVersionRecord> Versions => db.QuotationVersions;
    public DbSet<QuotationItemSnapshot> Items => db.QuotationItemSnapshots;
    public DbSet<QuotationAccessLink> Links => db.QuotationAccessLinks;
    public DbSet<QuotationCustomerResponse> Responses => db.QuotationCustomerResponses;
    public DbSet<QuotationContractOrigin> ContractOrigins => db.QuotationContractOrigins;

    public async Task<bool> CustomerExistsAsync(long customerId, CancellationToken cancellationToken) =>
        customerId is > 0 and <= int.MaxValue
        && await db.TblCustomers.AnyAsync(x => x.CustomerId == (int)customerId, cancellationToken);

    public Task<string?> CustomerNameAsync(long customerId, CancellationToken cancellationToken) =>
        db.TblCustomers.AsNoTracking().Where(x => x.CustomerId == customerId)
            .Select(x => x.CustomerCompany ?? x.CustomerFullName).SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<long, string?>> CustomerNamesAsync(IEnumerable<long> customerIds, CancellationToken cancellationToken)
    {
        var ids = customerIds.Distinct().Where(x => x is > 0 and <= int.MaxValue).Select(x => (int)x).ToArray();
        return await db.TblCustomers.AsNoTracking().Where(x => ids.Contains(x.CustomerId))
            .ToDictionaryAsync(x => (long)x.CustomerId, x => x.CustomerCompany ?? x.CustomerFullName, cancellationToken);
    }

    public async Task ValidateCatalogReferencesAsync(SaveQuotationRequest request, CancellationToken cancellationToken)
    {
        var productIds = request.Items.Where(x => x.ProductId.HasValue).Select(x => checked((int)x.ProductId!.Value)).Distinct().ToArray();
        var serviceIds = request.Items.Where(x => x.ServiceId.HasValue).Select(x => checked((int)x.ServiceId!.Value)).Distinct().ToArray();
        if (productIds.Length > 0 && await db.TblProducts.CountAsync(x => productIds.Contains(x.ProductId) && x.Status == 1, cancellationToken) != productIds.Length)
            throw new ArgumentException("Một hoặc nhiều sản phẩm không còn hoạt động trong danh mục.");
        if (serviceIds.Length > 0 && await db.TblServices.CountAsync(x => serviceIds.Contains(x.ServiceId) && x.Status == 1, cancellationToken) != serviceIds.Length)
            throw new ArgumentException("Một hoặc nhiều dịch vụ không còn hoạt động trong danh mục.");
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
