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

/// <summary>Contract drafts, their reviews by the customer, internal approval and notifications.</summary>
public static partial class InternalHost
{
    /// <summary>The contract screens: who may open them, and what each role may change.</summary>
    private static RouteGroupBuilder ContractGroup(RouteGroupBuilder api) =>
        api.MapGroup("")
            .AddEndpointFilter(
                async (invocation, next) =>
                {
                    var c = invocation.HttpContext;
                    var user = await User(c, c.RequestServices.GetRequiredService<IInternalRepository>(), c.RequestAborted);
                    RequirePasswordChanged(user);
                    var path = (c.Request.Path.Value ?? "").TrimEnd('/').ToLowerInvariant();
                    var directorAction = user.CanApprove && c.GetEndpoint()?.Metadata.GetMetadata<DirectorAction>() is not null;
                    var legalContractRead =
                        user.CanManageLegal
                        && HttpMethods.IsGet(c.Request.Method)
                        && (
                            path
                                is "/api/internal/contract-drafts"
                                    or "/api/internal/contract-progress"
                                    or "/api/internal/contract-signing-monitor"
                                    or "/api/internal/company-signing/queue"
                                    or "/api/internal/contract-templates"
                                    or "/api/internal/contract-template-library"
                                    or "/api/internal/document-categories"
                            || System.Text.RegularExpressions.Regex.IsMatch(
                                path,
                                @"^/api/internal/(contract-drafts/\d+(/(approval|internal-approval|internal-comments|checklist|reviews|versions|word/content|print-pdf|related))?|contract-signing-monitor/\d+|company-signing/\d+/document|contract-templates/\d+(/(checklist|format))?)$"
                            )
                        );
                    var legalWorkflowAction =
                        user.CanManageLegal
                        && HttpMethods.IsPost(c.Request.Method)
                        && System.Text.RegularExpressions.Regex.IsMatch(
                            path,
                            @"^/api/internal/(contract-drafts/\d+/(approval/(approve|return)|internal-approval|internal-comments|checklist)|contract-comments/\d+/resolve)$"
                        );
                    if (
                        !user.CanWrite
                        && !user.CanCheck
                        && !user.CanApprove
                        && !user.CanManageTemplates
                        && !legalContractRead
                        && !legalWorkflowAction
                    )
                        throw new InternalAppException(403, "Bạn không có quyền sử dụng chức năng hợp đồng.");
                    // The Sếp drafts, sends and signs a renewal themselves; each service still checks it is a renewal they made.
                    var directorRenewalAction =
                        user.CanApprove
                        && (
                            (
                                HttpMethods.IsPut(c.Request.Method)
                                && System.Text.RegularExpressions.Regex.IsMatch(path, @"^/api/internal/contract-drafts/\d+$")
                            )
                            || (
                                HttpMethods.IsPost(c.Request.Method)
                                && System.Text.RegularExpressions.Regex.IsMatch(
                                    path,
                                    @"^/api/internal/(contract-drafts|contract-drafts/from-renewal/\d+/word/[a-z-]+|contract-drafts/\d+/(word/[a-z-]+|send-review|versions|ensure-signing)|contract-reviews/\d+/(resend-link|followup))$"
                                )
                            )
                        );
                    if (
                        !HttpMethods.IsGet(c.Request.Method)
                        && !user.CanWrite
                        && !user.CanCheck
                        && !user.CanManageTemplates
                        && !legalWorkflowAction
                        && !directorAction
                        && !directorRenewalAction
                        // Ban Giám Đốc sets the contract number rule too (ContractNumberRules.Save checks it).
                        && !(user.CanApprove && path.StartsWith("/api/internal/number-rules/"))
                        && !path.Contains("/approval/")
                        && !path.EndsWith("/internal-approval")
                        && !path.EndsWith("/internal-comments")
                        && !path.EndsWith("/word-preview")
                    )
                        throw new InternalAppException(403, "Bạn chỉ có quyền xem và duyệt hồ sơ.");
                    if (
                        path.StartsWith("/api/internal/contract-templates/")
                        && (
                            path.EndsWith("/extract") || path.EndsWith("/preview") || path.EndsWith("/activate") || path.EndsWith("/import")
                        )
                        && !user.CanManageTemplates
                    )
                        throw new InternalAppException(403, "Chỉ Hành chính được quản lý mẫu hợp đồng.");
                    c.Items[UserKey] = user;
                    if (!HttpMethods.IsGet(c.Request.Method))
                        await c.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(c);
                    return await next(invocation);
                }
            );

    private static void MapContracts(RouteGroupBuilder api, RouteGroupBuilder secured)
    {
        secured.MapGet(
            "/contract-drafts/{id:long}/approval",
            async (long id, HttpContext c, InternalApprovalService s, CancellationToken ct) => Results.Ok(await s.View(id, Current(c), ct))
        );
        secured.MapPost(
            "/contract-drafts/{id:long}/approval/{action}",
            async (long id, string action, ApprovalAction input, HttpContext c, InternalApprovalService s, CancellationToken ct) =>
            {
                await s.Act(id, action, input, Current(c), ct);
                return Results.NoContent();
            }
        );
        secured.MapPost(
            "/contract-drafts/{id:long}/internal-comments",
            async (long id, InternalCommentInput input, HttpContext c, InternalApprovalService s, CancellationToken ct) =>
            {
                await s.Comment(id, input, Current(c), ct);
                return Results.NoContent();
            }
        );
        // Any signed-in employee: the board sees every contract ending within 30 days, others the ones they are in charge of.
        api.MapGet(
            "/contracts/expiring",
            async (bool? expired, HttpContext c, IInternalRepository r, ContractExpiryReminders reminders, CancellationToken ct) =>
            {
                var user = await User(c, r, ct);
                RequirePasswordChanged(user);
                return Results.Ok(
                    await reminders.Expiring(
                        ContractExpiryReminders.Today(DateTime.UtcNow),
                        user.CanManageAll ? null : user.Id,
                        ct,
                        expired == true,
                        true
                    )
                );
            }
        );
        // The contract bell: every signed-in employee sees their own contract notifications; the item opens the contract.
        api.MapGet(
            "/contract-notifications",
            async (int? limit, HttpContext c, IInternalRepository r, ContractNotificationFeed feed, CancellationToken ct) =>
                Results.Ok(await feed.List(await User(c, r, ct), limit ?? 20, ct))
        );
        api.MapPost(
            "/contract-notifications/{id:long}/read",
            async (long id, HttpContext c, IAntiforgery csrf, IInternalRepository r, ContractNotificationFeed feed, CancellationToken ct) =>
            {
                await csrf.ValidateRequestAsync(c);
                await feed.MarkRead(await User(c, r, ct), id, ct);
                return Results.NoContent();
            }
        );
        api.MapPost(
            "/contract-notifications/read-all",
            async (HttpContext c, IAntiforgery csrf, IInternalRepository r, ContractNotificationFeed feed, CancellationToken ct) =>
            {
                await csrf.ValidateRequestAsync(c);
                await feed.MarkRead(await User(c, r, ct), null, ct);
                return Results.NoContent();
            }
        );
        // A rejected or cancelled contract removed for good (Quản lý hợp đồng).
        secured.MapDelete("/contract-drafts/{id:long}", async (long id, HttpContext c, ContractHardDelete service, CancellationToken ct) =>
        {
            await service.Delete(id, Current(c), ct);
            return Results.NoContent();
        });
        secured.MapGet(
            "/contract-progress",
            async ([AsParameters] ProgressFilter filter, HttpContext c, ContractProgressService service, CancellationToken ct) =>
                Results.Ok(await service.List(filter, Current(c), ct))
        );
        secured.MapGet(
            "/contract-drafts/{id:long}/renewal-source",
            async (long id, HttpContext c, InternalDraftService service, CancellationToken ct) =>
                Results.Ok(await service.RenewalSource(id, Current(c), ct))
        );
        secured.MapGet(
            "/contract-drafts",
            async (
                string? search,
                string? ownerId,
                int? status,
                string? partyType,
                int? documentType,
                HttpContext c,
                IInternalRepository r,
                CancellationToken ct
            ) =>
            {
                var user = Current(c);
                long? owner = user.CanManageContractWorkflow ? null : user.Id;
                if (!string.IsNullOrEmpty(ownerId))
                {
                    if (!user.CanManageContractWorkflow)
                        throw new InternalAppException(403, "Không được lọc nháp của nhân viên khác.");
                    if (!long.TryParse(ownerId, out var parsed) || parsed <= 0)
                        throw new ArgumentException("Nhân viên không hợp lệ.");
                    owner = parsed;
                }
                return Results.Ok(
                    await r.Drafts(owner, string.IsNullOrWhiteSpace(search) ? null : search.Trim(), status, ct, partyType, documentType)
                );
            }
        );
        secured.MapGet("/contract-drafts/{id:long}", async (long id, HttpContext c, InternalDraftService s, CancellationToken ct) =>
            Results.Ok(await s.Get(id, Current(c), ct))
        );
        // A contract's attached documents (appendix, handover record…) and the child templates it can make them from.
        secured.MapGet("/contract-drafts/{id:long}/related", async (long id, HttpContext c, InternalRepository r, CancellationToken ct) =>
            Results.Ok(await r.Related(id, Current(c), ct))
        );
        secured.MapGet(
            "/contract-drafts/{id:long}/dependent-templates",
            async (long id, HttpContext c, InternalRepository r, CancellationToken ct) =>
                Results.Ok(await r.DependentSource(id, Current(c), ct))
        );
        secured.MapPost("/contract-drafts", async (SaveDraftRequest request, HttpContext c, InternalDraftService s, CancellationToken ct) =>
            Results.Ok(await s.Save(null, request, Current(c), ct))
        );
        secured.MapPut(
            "/contract-drafts/{id:long}",
            async (long id, SaveDraftRequest request, HttpContext c, InternalDraftService s, CancellationToken ct) =>
                Results.Ok(await s.Save(id, request, Current(c), ct))
        );
        secured.MapPost(
            "/contract-drafts/{id:long}/send-review",
            async (long id, SendReviewRequest input, HttpContext c, IContractReviewRepository r, CancellationToken ct) =>
                Results.Ok(await r.SendReview(id, input, Current(c), ct))
        );
        secured.MapGet(
            "/contract-drafts/{id:long}/reviews",
            async (long id, HttpContext c, IContractReviewRepository r, CancellationToken ct) =>
                Results.Ok(await r.Reviews(id, Current(c), ct))
        );
        secured.MapGet(
            "/contract-drafts/{id:long}/versions",
            async (long id, HttpContext c, IContractReviewRepository r, CancellationToken ct) =>
                Results.Ok(await r.VersionHistory(id, Current(c), ct))
        );
        secured.MapGet(
            "/contract-drafts/{id:long}/internal-approval",
            async (long id, HttpContext c, IContractReviewRepository r, CancellationToken ct) =>
            {
                var approval = await r.InternalApproval(id, Current(c), ct);
                return approval is null ? Results.Content("null", "application/json") : Results.Ok(approval);
            }
        );
        secured.MapPost(
            "/contract-drafts/{id:long}/internal-approval",
            async (
                long id,
                InternalApprovalDecisionRequest input,
                HttpContext c,
                IContractReviewRepository r,
                IInternalSigningService signing,
                CancellationToken ct
            ) =>
            {
                var actor = Current(c);
                var state = await r.ResolveInternalApproval(id, input, actor, ct);
                if (!input.Approve)
                    return Results.Ok(state);
                var signingSession = await signing.StartAfterFinalApproval(id, actor, ct);
                return Results.Ok(state with { SigningStarted = signingSession is not null });
            }
        );
        secured.MapPost(
            "/contract-drafts/{id:long}/versions",
            async (long id, NewVersionRequest input, HttpContext c, IContractReviewRepository r, CancellationToken ct) =>
                Results.Ok(await r.CreateVersion(id, input, Current(c), ct))
        );
        secured.MapPost(
            "/contract-reviews/{id:long}/followup",
            async (long id, FollowupRequest input, HttpContext c, IContractReviewRepository r, CancellationToken ct) =>
                Results.Ok(await r.Followup(id, input, Current(c), ct))
        );
        secured.MapPost(
            "/contract-reviews/{id:long}/comments",
            async (long id, CommentInput input, HttpContext c, IContractReviewRepository r, CancellationToken ct) =>
                Results.Ok(await r.EmployeeComment(id, input, Current(c), ct))
        );
        secured.MapPost(
            "/contract-comments/{id:long}/resolve",
            async (long id, HttpContext c, IContractReviewRepository r, CancellationToken ct) =>
            {
                await r.ResolveComment(id, Current(c), ct);
                return Results.NoContent();
            }
        );
        secured.MapPost(
            "/contract-reviews/{id:long}/resend-link",
            async (long id, ResendLinkRequest input, HttpContext c, IContractReviewRepository r, CancellationToken ct) =>
                Results.Ok(await r.ResendLink(id, input, Current(c), ct))
        );
        // The sale resends the login code: lifts the customer's code / phone / password locks and texts a new code to the contract phone.
        secured.MapPost(
            "/contract-reviews/{id:long}/resend-otp",
            async (long id, HttpContext c, ICustomerPortalRepository r, ReviewLinkOtp otp, CancellationToken ct) =>
            {
                await otp.ResendByEmployee(await r.ActiveLink(id, Current(c), ct), ct);
                return Results.NoContent();
            }
        );
    }
}
