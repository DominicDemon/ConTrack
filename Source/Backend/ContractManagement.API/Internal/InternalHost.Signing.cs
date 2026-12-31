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

/// <summary>Signing, and what follows it: signed contracts, handover and payments.</summary>
public static partial class InternalHost
{
    private static void MapSigning(RouteGroupBuilder secured)
    {
        secured.MapGet(
            "/signed-contracts",
            async (
                string? search,
                int? page,
                long? documentId,
                string? sort,
                bool? desc,
                string? method,
                HttpContext c,
                ICustomerSigningService signing,
                CancellationToken ct
            ) =>
                Results.Ok(
                    await signing.SignedContracts(
                        Current(c),
                        search,
                        page ?? 1,
                        ct,
                        documentId,
                        sort,
                        desc ?? true,
                        method is "PAPER" or "ELECTRONIC" ? method : null
                    )
                )
        );
        // Theo dõi sau ký: handover, payments due and received, expiry of signed contracts.
        secured.MapGet(
            "/contract-after-signing",
            async ([AsParameters] AfterSigningFilter filter, HttpContext c, ContractAfterSigningService service, CancellationToken ct) =>
                Results.Ok(await service.List(filter, Current(c), PaymentDueDates.VietnamDay(DateTime.UtcNow), ct))
        );
        secured.MapPut(
            "/signed-contracts/{documentId:long}/versions/{versionId:long}/handover",
            async (
                long documentId,
                long versionId,
                HandoverInput input,
                HttpContext c,
                ContractAfterSigningService service,
                CancellationToken ct
            ) =>
            {
                await service.RecordHandover(Current(c), documentId, versionId, input, DateTime.UtcNow, ct);
                return Results.NoContent();
            }
        );
        var signedPayments = secured.MapGroup("/signed-contracts/{documentId:long}/versions/{versionId:long}/payments");
        signedPayments.MapGet(
            "",
            async (long documentId, long versionId, HttpContext c, ICustomerSigningService signing, CancellationToken ct) =>
                Results.Ok(await signing.SignedPayments(Current(c), documentId, versionId, ct))
        );
        signedPayments.MapPost(
            "/{installmentId:long}/confirm",
            async (
                long documentId,
                long versionId,
                long installmentId,
                HttpContext c,
                ICustomerSigningService signing,
                CancellationToken ct
            ) =>
            {
                await signing.ConfirmSignedPayment(Current(c), documentId, versionId, installmentId, ct);
                return Results.NoContent();
            }
        );
        secured.MapGet(
            "/signed-contracts/{documentId:long}/versions/{versionId:long}/pdf",
            async (long documentId, long versionId, HttpContext c, ICustomerSigningService signing, CancellationToken ct) =>
            {
                c.Response.Headers.CacheControl = "private, no-store";
                return Results.File(await signing.InternalFinalDocument(Current(c), documentId, versionId, ct), "application/pdf");
            }
        );
        secured.MapGet(
            "/contract-signing-monitor",
            async (
                string? search,
                string? step,
                string? partyType,
                int? page,
                string? sort,
                bool? desc,
                HttpContext c,
                IInternalRepository r,
                CancellationToken ct
            ) =>
            {
                if (!Current(c).CanManageContractWorkflow)
                    throw new InternalAppException(403, "Bạn không có quyền theo dõi ký.");
                return Results.Ok(await r.SigningMonitor(new(search, step, partyType, page ?? 1, sort, desc == true), ct));
            }
        );
        secured.MapGet("/contract-signing-monitor/{id:long}", async (long id, HttpContext c, IInternalRepository r, CancellationToken ct) =>
        {
            if (!Current(c).CanManageContractWorkflow)
                throw new InternalAppException(403, "Bạn không có quyền theo dõi ký.");
            return await r.SigningMonitorDetail(id, ct) is { } detail ? Results.Ok(detail) : Results.NotFound();
        });
        secured.MapPost(
            "/contract-drafts/{id:long}/ensure-signing",
            async (long id, HttpContext c, IInternalSigningService signing, CancellationToken ct) =>
                Results.Ok(await signing.StartAfterFinalApproval(id, Current(c), ct))
        );
        secured.MapGet("/company-signing/queue", async (HttpContext c, IInternalSigningService signing, CancellationToken ct) =>
            Results.Ok(await signing.Queue(Current(c), ct))
        );
        secured.MapGet(
            "/contract-drafts/{id:long}/print-pdf",
            async (long id, HttpContext c, IInternalSigningService signing, CancellationToken ct) =>
            {
                var (pdf, name) = await signing.PrintPdf(id, Current(c), ct);
                return Results.File(pdf, "application/pdf", name);
            }
        );
        secured.MapGet(
            "/company-signing/{id:long}/document",
            async (long id, HttpContext c, IInternalSigningService signing, CancellationToken ct) =>
            {
                var document = await signing.CompanyDocument(id, Current(c), ct);
                // The signing screen warns the director when this is the copy kept at sending.
                if (document.IsStoredCopy)
                    c.Response.Headers["X-Stored-Copy"] = "1";
                return Results.File(document.Content, "application/pdf", $"contract-{id}.pdf");
            }
        );
        secured
            .MapPost(
                "/company-signing/{id:long}/sign",
                async (long id, CompanySignatureRequest input, HttpContext c, IInternalSigningService signing, CancellationToken ct) =>
                    Results.Ok(await signing.SignCompany(id, input, Current(c), ct))
            )
            .WithMetadata(new DirectorAction());
    }
}
