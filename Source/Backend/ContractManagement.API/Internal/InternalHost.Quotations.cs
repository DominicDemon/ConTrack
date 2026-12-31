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

/// <summary>Quotations (Báo giá).</summary>
public static partial class InternalHost
{
    private static void MapQuotations(RouteGroupBuilder api)
    {
        var quotations = Screen(api, "/quotations", "Bạn không có quyền quản lý báo giá.", "draft.write");
        quotations.MapGet("/customers", async (string? search, long? id, HttpContext c, MasterDbContext db, CancellationToken ct) =>
        {
            var user = Current(c);
            var query = db
                .Customers.AsNoTracking()
                .Where(x =>
                    x.CustomerStatus == 1 && (user.CanManageAll || user.Username == "sysadmin" || x.CustomerOwnerEmployeeId == user.Id)
                );
            if (id is { } customerId)
                query = query.Where(x => x.CustomerId == customerId);
            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(x =>
                    x.CustomerDisplayName.Contains(search)
                    || x.CustomerPersonalPhone.Contains(search)
                    || (x.CustomerEmail != null && x.CustomerEmail.Contains(search))
                );
            var customers = await query
                .OrderBy(x => x.CustomerDisplayName)
                .Take(50)
                .Select(x => new
                {
                    id = x.CustomerId,
                    name = x.CustomerDisplayName,
                    rawPhone = x.CustomerPersonalPhone,
                    rawEmail = x.CustomerEmail,
                })
                .ToListAsync(ct);
            return Results.Ok(
                customers
                    .Select(customer => new
                    {
                        id = customer.id,
                        name = customer.name,
                        phone = PhoneNumber.Normalize(customer.rawPhone),
                        email = customer.rawEmail?.Trim(),
                        emailValid = ReviewLink.IsValidEmailAddress(customer.rawEmail),
                    })
                    .ToList()
            );
        });
        quotations.MapGet("", async (HttpContext c, QuotationDocumentService service, CancellationToken ct) =>
            Results.Ok(await service.List(Current(c), ct))
        );
        quotations
            .MapPost(
                "",
                async (QuotationDocumentService.CreateInput input, HttpContext c, QuotationDocumentService service, CancellationToken ct) =>
                    Results.Ok(await service.Create(input, Current(c), ct))
            )
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));
        quotations.MapPost("/{id:long}/duplicate", async (long id, HttpContext c, QuotationDocumentService service, CancellationToken ct) =>
            Results.Ok(await service.Duplicate(id, Current(c), ct))
        );
        quotations.MapPut(
            "/{id:long}/customer",
            async (
                long id,
                QuotationDocumentService.CustomerInput input,
                HttpContext c,
                QuotationDocumentService service,
                CancellationToken ct
            ) => Results.Ok(await service.AssignCustomer(id, input, Current(c), ct))
        );
        quotations.MapDelete("/{id:long}", async (long id, HttpContext c, ContractHardDelete service, CancellationToken ct) =>
        {
            await service.DeleteQuotationDraft(id, Current(c), ct);
            return Results.NoContent();
        });
        quotations.MapGet("/{id:long}/file", async (long id, HttpContext c, QuotationDocumentService service, CancellationToken ct) =>
            Results.Ok(await service.Read(id, Current(c), ct))
        );
        quotations.MapPut(
            "/{id:long}/file",
            async (
                long id,
                QuotationDocumentService.EditorFile input,
                HttpContext c,
                QuotationDocumentService service,
                CancellationToken ct
            ) => Results.Ok(await service.Save(id, input, Current(c), ct))
        );
        quotations.MapPost(
            "/{id:long}/send",
            async (
                long id,
                SendReviewRequest input,
                HttpContext c,
                QuotationDocumentService service,
                IContractReviewRepository reviews,
                CancellationToken ct
            ) =>
            {
                var state = await service.SendState(id, Current(c), ct);
                return Results.Ok(
                    await reviews.SendReview(
                        id,
                        input with
                        {
                            RowVersion = state.RowVersion,
                            VersionRowVersion = state.VersionRowVersion,
                        },
                        Current(c),
                        ct
                    )
                );
            }
        );
        quotations.MapGet("/{id:long}/reviews", async (long id, HttpContext c, IContractReviewRepository reviews, CancellationToken ct) =>
            Results.Ok(await reviews.Reviews(id, Current(c), ct))
        );
    }
}
