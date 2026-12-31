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

/// <summary>The Word content of a contract draft, edited in OnlyOffice.</summary>
public static partial class InternalHost
{
    private static void MapDraftWord(WebApplication app, RouteGroupBuilder api, RouteGroupBuilder secured)
    {
        secured.MapGet(
            "/contract-drafts/{id:long}/word/content",
            async (long id, HttpContext c, InternalDraftService drafts, InternalWordTemplates service, CancellationToken ct) =>
            {
                var draft = await drafts.Get(id, Current(c), ct);
                // Filled as it prints: the stored Word keeps {{…}} for the amounts.
                var bytes = await service.Render(draft.Content, draft.Content.TemplateSnapshot!, pdf: false, ct);
                return Results.Ok(
                    new
                    {
                        name = draft.Content.Name,
                        blocks = InternalWordDocument.Blocks(bytes, true),
                        sourceToken = "",
                        documentBase64 = "",
                    }
                );
            }
        );
        var wordDrafts = secured
            .MapGroup("/contract-drafts/{id:long}/word")
            .AddEndpointFilter(
                async (invocation, next) =>
                {
                    var context = invocation.HttpContext;
                    var actor = Current(context);
                    var id = invocation.GetArgument<long>(0);
                    var drafts = context.RequestServices.GetRequiredService<InternalDraftService>();
                    var draft = await drafts.Get(id, actor, context.RequestAborted);
                    if (!InternalDraftService.CanEditTerms(actor, draft.EmployeeId, draft.Content))
                        throw new InternalAppException(403, "Bạn không có quyền sửa Word của nháp này.");
                    if (!draft.CanEdit)
                        throw new InternalAppException(409, "Hồ sơ đang khóa.");
                    context.Items["draftWordSource"] = draft.Content.TemplateSnapshot;
                    context.Items["draftWordSaved"] = draft.Content;
                    return await next(invocation);
                }
            );
        foreach (var renewal in new[] { false, true })
        {
            var newDraftWord = secured
                .MapGroup(renewal ? "/contract-drafts/from-renewal/{id:long}/word" : "/contract-drafts/from-template/{id:long}/word")
                .AddEndpointFilter(
                    async (invocation, next) =>
                    {
                        var context = invocation.HttpContext;
                        var actor = Current(context);
                        if (!actor.CanWrite && !actor.CanCheck && !(renewal && actor.CanApprove))
                            throw new InternalAppException(403, "Bạn không có quyền tạo nháp.");
                        if (renewal)
                        {
                            var draft = await context
                                .RequestServices.GetRequiredService<InternalDraftService>()
                                .RenewalSource(invocation.GetArgument<long>(0), actor, context.RequestAborted);
                            context.Items["draftWordSource"] = draft.Content.TemplateSnapshot;
                            return await next(invocation);
                        }
                        var templates = await context
                            .RequestServices.GetRequiredService<IInternalRepository>()
                            .Templates(context.RequestAborted);
                        context.Items["draftWordSource"] = templates.SingleOrDefault(t =>
                            t.Id == invocation.GetArgument<long>(0) && t.WordStorageKey != null
                        ) ?? throw new InternalAppException(404, "Không tìm thấy mẫu Word đang hoạt động.");
                        return await next(invocation);
                    }
                );
            newDraftWord.MapPost("/extract", async (long id, HttpContext c, InternalWordTemplates service, CancellationToken ct) =>
            {
                var bytes = await service.ReadWord((ContractManagement.Domain.Internal.TemplateDefinition)c.Items["draftWordSource"]!, ct);
                return Results.Ok(
                    await service.Extract(new TemplateFileInput("hop-dong.docx", Convert.ToBase64String(bytes)), Current(c).Id, ct)
                );
            });
            newDraftWord
                .MapPost("/office-open", (long id, WordEditorPreview input, HttpContext c, InternalWordTemplates service) =>
                    Results.Ok(
                        service.OfficeOpen(
                            input,
                            (ContractManagement.Domain.Internal.TemplateDefinition)c.Items["draftWordSource"]!,
                            Current(c).Id
                        )
                    )
                )
                .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));
            newDraftWord
                .MapPost(
                    "/office-refill",
                    async (long id, WordOfficeRefill input, HttpContext c, InternalWordTemplates service, CancellationToken ct) =>
                        Results.Ok(
                            await service.OfficeRefill(
                                input,
                                (ContractManagement.Domain.Internal.TemplateDefinition)c.Items["draftWordSource"]!,
                                true,
                                Current(c).Id,
                                ct
                            )
                        )
                )
                .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));
            newDraftWord
                .MapPost(
                    "/office-preview",
                    async (long id, WordOfficePreview input, HttpContext c, InternalWordTemplates service, CancellationToken ct) =>
                        Results.Ok(
                            await service.OfficePreview(
                                input,
                                (ContractManagement.Domain.Internal.TemplateDefinition)c.Items["draftWordSource"]!,
                                null,
                                Current(c).Id,
                                ct
                            )
                        )
                )
                .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));
        }
        wordDrafts.MapPost(
            "/extract",
            async (long id, HttpContext c, InternalDraftService drafts, InternalWordTemplates service, CancellationToken ct) =>
            {
                var draft = await drafts.Get(id, Current(c), ct);
                if (!draft.CanEdit)
                    throw new InternalAppException(409, "Hồ sơ đang khóa.");
                var bytes = await service.ReadWord(draft.Content.TemplateSnapshot!, ct);
                return Results.Ok(
                    await service.Extract(new TemplateFileInput("hop-dong.docx", Convert.ToBase64String(bytes)), Current(c).Id, ct)
                );
            }
        );
        wordDrafts
            .MapPost("/office-open", (long id, WordEditorPreview input, HttpContext c, InternalWordTemplates service) =>
                Results.Ok(
                    service.OfficeOpen(
                        input,
                        (ContractManagement.Domain.Internal.TemplateDefinition)c.Items["draftWordSource"]!,
                        Current(c).Id,
                        (ContractManagement.Domain.Internal.DraftContent)c.Items["draftWordSaved"]!
                    )
                )
            )
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));
        wordDrafts
            .MapPost(
                "/office-refill",
                async (long id, WordOfficeRefill input, HttpContext c, InternalWordTemplates service, CancellationToken ct) =>
                    Results.Ok(
                        await service.OfficeRefill(
                            input,
                            (ContractManagement.Domain.Internal.TemplateDefinition)c.Items["draftWordSource"]!,
                            false,
                            Current(c).Id,
                            ct
                        )
                    )
            )
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));
        wordDrafts
            .MapPost(
                "/office-preview",
                async (long id, WordOfficePreview input, HttpContext c, InternalWordTemplates service, CancellationToken ct) =>
                    Results.Ok(
                        await service.OfficePreview(
                            input,
                            (ContractManagement.Domain.Internal.TemplateDefinition)c.Items["draftWordSource"]!,
                            id,
                            Current(c).Id,
                            ct
                        )
                    )
            )
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));
        wordDrafts
            .MapPost(
                "/preview",
                async (long id, WordTemplateInput input, HttpContext c, InternalWordTemplates service, CancellationToken ct) =>
                    Results.Ok(await service.Preview(input, Current(c).Id, ct))
            )
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));
        wordDrafts
            .MapPost(
                "/activate",
                async (long id, WordDraftSave input, HttpContext c, InternalWordTemplates service, CancellationToken ct) =>
                {
                    await service.SaveDraftWord(id, input, Current(c), ct);
                    return Results.NoContent();
                }
            )
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));
        secured.MapPost(
            "/contract-drafts/word-preview",
            async (
                WordDraftPreview input,
                HttpContext c,
                InternalDraftService drafts,
                IInternalRepository repository,
                InternalWordTemplates service,
                CancellationToken ct
            ) =>
            {
                var draft = input.DraftId.HasValue ? await drafts.Get(input.DraftId.Value, Current(c), ct) : null;
                var template = draft is not null
                    ? draft.Content.TemplateSnapshot
                    : (await repository.Templates(ct)).SingleOrDefault(t => t.Id == input.Content.TemplateId);
                if (template is null)
                    throw new ArgumentException("Không tìm thấy mẫu hợp đồng.");
                var previewContent = draft?.Content ?? input.Content;
                if (draft is null || draft.CanEdit)
                    previewContent.UseTimesNewRoman = true;
                var bytes = await service.Render(previewContent, template, input.Pdf, ct);
                return Results.Ok(
                    new { base64 = Convert.ToBase64String(bytes), contentType = input.Pdf ? "application/pdf" : InternalWordDocument.Mime }
                );
            }
        );
        // Template managers write templates in OnlyOffice; whoever writes contract drafts writes their Word content there too.
        OnlyOfficeEndpoints.Map(
            api,
            secured
                .MapGroup("/onlyoffice")
                .AddEndpointFilter(
                    async (ctx, next) =>
                    {
                        var user = Current(ctx.HttpContext);
                        if (!user.CanManageTemplates && !user.CanWrite && !user.CanCheck && !user.CanApprove)
                            return Results.StatusCode(403);
                        return await next(ctx);
                    }
                ),
            app.Configuration,
            app.Environment
        );
    }
}
