using ContractManagement.Domains.DTOs.Requests.Quotation;
using ContractManagement.Infrastructure.Persistence.Application.Models;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Infrastructure.Persistence.Application;

/// <summary>Persistence boundary shared by the tenant and Internal hosts.</summary>
public interface IQuotationWorkflowStore
{
    DbSet<QuotationRecord> Quotations { get; }
    DbSet<QuotationVersionRecord> Versions { get; }
    DbSet<QuotationItemSnapshot> Items { get; }
    DbSet<QuotationAccessLink> Links { get; }
    DbSet<QuotationCustomerResponse> Responses { get; }
    DbSet<QuotationContractOrigin> ContractOrigins { get; }
    Task<bool> CustomerExistsAsync(long customerId, CancellationToken cancellationToken);
    Task<string?> CustomerNameAsync(long customerId, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<long, string?>> CustomerNamesAsync(IEnumerable<long> customerIds, CancellationToken cancellationToken);
    Task ValidateCatalogReferencesAsync(SaveQuotationRequest request, CancellationToken cancellationToken);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}
