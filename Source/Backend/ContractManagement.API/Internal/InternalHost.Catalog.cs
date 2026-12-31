using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using ContractManagement.API.Domains.Email;
using ContractManagement.API.Domains.Support;
using ContractManagement.Application.Features.Contracts.Signing;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Persistence.Master;
using ContractManagement.Infrastructure.Sms;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.OpenApi;

namespace ContractManagement.API.Internal;

/// <summary>Customers, products and departments: their management screens, and the lists other screens pick from.</summary>
public static partial class InternalHost
{
    private static void MapCatalog(RouteGroupBuilder api)
    {
        var crm = PermissionGroup(
            api,
            "/crm",
            user => user.Permissions.Contains(CatalogRules.CustomerManage) || AllCustomers(user),
            "Bạn không có quyền quản lý khách hàng."
        );
        crm.MapGet(
            "/customers",
            async (
                string? search,
                string? status,
                string? kind,
                string? ownerId,
                int? page,
                string? sort,
                bool? desc,
                HttpContext c,
                ICatalogAdmin catalog,
                CancellationToken ct
            ) =>
            {
                var user = Current(c);
                return Results.Ok(
                    await catalog.Customers(
                        new(search, status, kind, ownerId, page ?? 1, sort, desc == true),
                        AllCustomers(user) ? null : user.Id,
                        ct
                    )
                );
            }
        );
        crm.MapGet("/owners", async (HttpContext c, MasterDbContext db, CancellationToken ct) =>
        {
            if (!AllCustomers(Current(c)))
                throw new InternalAppException(403, "Bạn không có quyền xem người phụ trách khách hàng.");
            return Results.Ok(await CustomerOwners(db, ct));
        });
        crm.MapPost(
            "/customers",
            async (
                CustomerInput input,
                HttpContext c,
                IInternalRepository repository,
                ICatalogAdmin catalog,
                ContractManagement.Infrastructure.Email.CustomerWelcomeMailer welcome,
                CancellationToken ct
            ) =>
            {
                var created = await repository.CreateCustomer(input, Current(c).Id, ct);
                if (!string.IsNullOrWhiteSpace(input.Email))
                    await welcome.TrySendAsync(created.Id, ct);
                return Results.Ok(await catalog.CustomerRow(created.Id, ct));
            }
        );
        crm.MapPost(
            "/customers/{id:long}/businesses",
            async (long id, BusinessInput input, HttpContext c, MasterDbContext db, IInternalRepository r, CancellationToken ct) =>
            {
                await RequireCustomer(db, Current(c), id, AllCustomers(Current(c)), ct);
                return Results.Ok(await r.CreateBusiness(id, input, Current(c).Id, ct));
            }
        );
        crm.MapGet(
            "/customers/{id:long}/businesses",
            async (long id, HttpContext c, MasterDbContext db, IInternalRepository repository, CancellationToken ct) =>
            {
                await RequireCustomer(db, Current(c), id, AllCustomers(Current(c)), ct);
                return Results.Ok(await repository.Businesses(id, ct));
            }
        );
        crm.MapPut(
            "/customers/{id:long}",
            async (long id, CustomerUpdateInput input, HttpContext c, MasterDbContext db, ICatalogAdmin catalog, CancellationToken ct) =>
            {
                await RequireCustomer(db, Current(c), id, AllCustomers(Current(c)), ct);
                return Results.Ok(await catalog.UpdateCustomer(id, input, Current(c), ct));
            }
        );
        crm.MapPut(
            "/customers/{id:long}/status",
            async (long id, ActiveInput input, HttpContext c, MasterDbContext db, ICatalogAdmin catalog, CancellationToken ct) =>
            {
                await RequireCustomer(db, Current(c), id, AllCustomers(Current(c)), ct);
                return Results.Ok(await catalog.SetCustomerStatus(id, input, Current(c), ct));
            }
        );
        crm.MapPut(
            "/customers/{id:long}/owner",
            async (long id, CustomerOwnerInput input, HttpContext c, ICatalogAdmin catalog, CancellationToken ct) =>
            {
                if (!AllCustomers(Current(c)))
                    throw new InternalAppException(403, "Bạn không có quyền chuyển người phụ trách khách hàng.");
                return Results.Ok(await catalog.SetCustomerOwner(id, input.OwnerId, Current(c), ct));
            }
        );

        var catalogRoutes = PermissionGroup(
            api,
            "/catalog",
            user => user.Permissions.Contains(CatalogRules.ProductRead) || user.Permissions.Contains(CatalogRules.ProductManage),
            "Bạn không có quyền xem danh mục sản phẩm."
        );
        catalogRoutes.MapGet("/products", async (string? search, ICatalogAdmin catalog, CancellationToken ct) =>
            Results.Ok(await catalog.Products(search, ct))
        );
        catalogRoutes.MapGet("/categories", async (ICatalogAdmin catalog, CancellationToken ct) =>
            Results.Ok(await catalog.Categories(ct))
        );
        catalogRoutes.MapGet("/services", async (ICatalogAdmin catalog, CancellationToken ct) => Results.Ok(await catalog.Services(ct)));
        catalogRoutes.MapPost("/products", async (ProductInput input, HttpContext c, ICatalogAdmin catalog, CancellationToken ct) =>
            Results.Ok(await catalog.SaveProduct(null, input, RequireProductManage(c), ct))
        );
        catalogRoutes.MapPut(
            "/products/{id:long}",
            async (long id, ProductInput input, HttpContext c, ICatalogAdmin catalog, CancellationToken ct) =>
                Results.Ok(await catalog.SaveProduct(id, input, RequireProductManage(c), ct))
        );

        var organization = PermissionGroup(
            api,
            "/org",
            user => user.Permissions.Contains(CatalogRules.DepartmentManage),
            "Bạn không có quyền quản lý phòng ban."
        );
        organization.MapGet("/departments", async (ICatalogAdmin catalog, CancellationToken ct) =>
            Results.Ok(await catalog.Departments(ct))
        );
        organization.MapPut(
            "/departments/{id:long}",
            async (long id, DepartmentInput input, HttpContext c, ICatalogAdmin catalog, CancellationToken ct) =>
                Results.Ok(await catalog.UpdateDepartment(id, input, Current(c), ct))
        );
    }

    private static void MapLookups(RouteGroupBuilder secured)
    {
        // Bên A of a draft refilled from the customer record (the person, or the legal entity chosen in the draft).
        secured.MapGet(
            "/customers/{id:long}/profile",
            async (long id, long? businessId, HttpContext c, MasterDbContext db, InternalRepository repository, CancellationToken ct) =>
            {
                await RequireCustomer(db, Current(c), id, DraftSeesAllCustomers(Current(c)), ct);
                return await repository.CustomerProfileFor(id, businessId, ct) is { } profile ? Results.Ok(profile) : Results.NotFound();
            }
        );
        secured.MapGet("/customers/lookup", async (string? search, InternalRepository repository, CancellationToken ct) =>
            Results.Ok(await repository.LookupCustomers(search, ct))
        );
        // Drafts: a sale picks among their own customers (a sales manager too); Hành chính and Ban Giám Đốc among all.
        // A manager still opens the businesses of a customer in a draft of their team (DraftSeesAllCustomers).
        secured.MapGet("/customers", async (string? search, HttpContext c, IInternalRepository r, CancellationToken ct) =>
            Results.Ok(await r.Customers(search, ct, AllCustomers(Current(c)) ? null : Current(c).Id))
        );
        secured.MapGet(
            "/customers/{id:long}/businesses",
            async (long id, HttpContext c, MasterDbContext db, IInternalRepository r, CancellationToken ct) =>
            {
                await RequireCustomer(db, Current(c), id, DraftSeesAllCustomers(Current(c)), ct);
                return Results.Ok(await r.Businesses(id, ct));
            }
        );
        secured.MapPost(
            "/customers/{id:long}/businesses",
            async (long id, BusinessInput input, HttpContext c, MasterDbContext db, IInternalRepository r, CancellationToken ct) =>
            {
                await RequireCustomer(db, Current(c), id, DraftSeesAllCustomers(Current(c)), ct);
                return Results.Ok(await r.CreateBusiness(id, input, Current(c).Id, ct));
            }
        );
        secured.MapPost(
            "/customers",
            async (
                CustomerInput input,
                HttpContext c,
                IInternalRepository r,
                ContractManagement.Infrastructure.Email.CustomerWelcomeMailer welcome,
                CancellationToken ct
            ) =>
            {
                var created = await r.CreateCustomer(input, Current(c).Id, ct);
                if (!string.IsNullOrWhiteSpace(input.Email))
                    await welcome.TrySendAsync(created.Id, ct);
                return Results.Ok(created);
            }
        );
        secured.MapGet("/products", async (string? search, IInternalRepository r, CancellationToken ct) =>
            Results.Ok(await r.Products(search, ct))
        );
        secured.MapGet("/employees", async (HttpContext c, IInternalRepository r, CancellationToken ct) =>
        {
            if (!Current(c).CanManageAll)
                throw new InternalAppException(403, "Bạn không có quyền xem danh sách nhân viên.");
            return Results.Ok(await r.Employees(ct));
        });
        secured
            .MapPost(
                "/customers/{id:long}/reset-temp-password",
                (
                    long id,
                    HttpContext c,
                    IContractReviewRepository r,
                    MasterDbContext db,
                    Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
                    CancellationToken ct
                ) => IssueCustomerPassword(id, r.ResetTemporaryPassword(id, Current(c), ct), db, cache, ct)
            )
            .WithMetadata(new DirectorAction());
        secured
            .MapPost(
                "/customers/{id:long}/account",
                (
                    long id,
                    HttpContext c,
                    IContractReviewRepository r,
                    MasterDbContext db,
                    Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
                    CancellationToken ct
                ) => IssueCustomerPassword(id, r.CreateCustomerAccount(id, Current(c), ct), db, cache, ct)
            )
            .WithMetadata(new DirectorAction());
    }

    private static async Task<IResult> IssueCustomerPassword(
        long id,
        Task<ResetTemporaryPasswordResult> issue,
        MasterDbContext db,
        Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
        CancellationToken ct
    )
    {
        var result = await issue;
        // A new password also lifts the wrong-password lock, so the customer can log in right away.
        if (
            ContractManagement.Domain.Internal.PhoneNumber.Normalize(
                await db.Customers.Where(x => x.CustomerId == id).Select(x => x.CustomerPersonalPhone).SingleOrDefaultAsync(ct)
            ) is
            { } phone
        )
            cache.Remove(ReviewLinkOtp.LoginFailureKey(phone));
        return Results.Ok(result);
    }
}
