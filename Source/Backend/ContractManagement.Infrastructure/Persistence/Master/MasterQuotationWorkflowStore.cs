using ContractManagement.Domains.DTOs.Requests.Quotation;
using ContractManagement.Infrastructure.Persistence.Application.Models;
using ContractManagement.Infrastructure.Persistence.Application;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Infrastructure.Persistence.Master;

public sealed class MasterQuotationWorkflowStore(MasterDbContext db) : IQuotationWorkflowStore
{
    public DbSet<QuotationRecord> Quotations => db.Set<QuotationRecord>();
    public DbSet<QuotationVersionRecord> Versions => db.Set<QuotationVersionRecord>();
    public DbSet<QuotationItemSnapshot> Items => db.Set<QuotationItemSnapshot>();
    public DbSet<QuotationAccessLink> Links => db.Set<QuotationAccessLink>();
    public DbSet<QuotationCustomerResponse> Responses => db.Set<QuotationCustomerResponse>();
    public DbSet<QuotationContractOrigin> ContractOrigins => db.Set<QuotationContractOrigin>();

    public Task<bool> CustomerExistsAsync(long customerId, CancellationToken cancellationToken) =>
        db.Customers.AnyAsync(x => x.CustomerId == customerId, cancellationToken);

    public Task<string?> CustomerNameAsync(long customerId, CancellationToken cancellationToken) =>
        db.Customers.AsNoTracking().Where(x => x.CustomerId == customerId)
            .Select(x => (string?)x.CustomerDisplayName).SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<long, string?>> CustomerNamesAsync(IEnumerable<long> customerIds, CancellationToken cancellationToken)
    {
        var ids = customerIds.Distinct().ToArray();
        return await db.Customers.AsNoTracking().Where(x => ids.Contains(x.CustomerId))
            .ToDictionaryAsync(x => x.CustomerId, x => (string?)x.CustomerDisplayName, cancellationToken);
    }

    public async Task ValidateCatalogReferencesAsync(SaveQuotationRequest request, CancellationToken cancellationToken)
    {
        var productIds = request.Items.Where(x => x.ProductId.HasValue).Select(x => x.ProductId!.Value).Distinct().ToArray();
        var serviceIds = request.Items.Where(x => x.ServiceId.HasValue).Select(x => x.ServiceId!.Value).Distinct().ToArray();
        if (productIds.Length > 0 && await db.Products.CountAsync(x => productIds.Contains(x.ProductId), cancellationToken) != productIds.Length)
            throw new ArgumentException("Một hoặc nhiều sản phẩm không còn trong danh mục.");
        if (serviceIds.Length > 0 && await db.Services.CountAsync(x => serviceIds.Contains(x.ServiceId) && x.ServiceStatus == 1, cancellationToken) != serviceIds.Length)
            throw new ArgumentException("Một hoặc nhiều dịch vụ không còn hoạt động trong danh mục.");
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
