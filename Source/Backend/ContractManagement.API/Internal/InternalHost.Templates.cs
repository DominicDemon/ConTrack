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

/// <summary>Contract templates, document types and contract number rules.</summary>
public static partial class InternalHost
{
    private static void MapTemplates(RouteGroupBuilder secured)
    {
        secured.MapDelete(
            "/contract-templates/{id:long}",
            async (long id, HttpContext c, InternalRepository repository, CancellationToken ct) =>
            {
                await repository.DeleteTemplate(id, Current(c), ct);
                return Results.NoContent();
            }
        );
        // The template library (Tạo mẫu văn bản): every type, hidden ones included; changing a template needs template.manage.
        secured.MapGet("/contract-template-library", async (InternalRepository repository, CancellationToken ct) =>
            Results.Ok(await repository.TemplateLibrary(ct))
        );
        secured.MapPut(
            "/contract-templates/{id:long}",
            async (long id, TemplateInfoInput input, HttpContext c, InternalRepository repository, CancellationToken ct) =>
                Results.Ok(await repository.UpdateTemplate(id, input, Current(c), ct))
        );
        secured.MapPost(
            "/contract-templates/{id:long}/restore",
            async (long id, HttpContext c, InternalRepository repository, CancellationToken ct) =>
                Results.Ok(await repository.RestoreTemplate(id, Current(c), ct))
        );
        // Contract print format (Thiết lập tham số hợp đồng): read by everyone, changed by Hành chính.
        secured.MapGet("/contract-templates/{id:long}/format", async (long id, ContractFormatSettings s, CancellationToken ct) =>
            Results.Ok(await s.Get(id, ct))
        );
        // The settings a new Word template starts with, shown while it is being made (it has no id yet).
        secured.MapGet("/contract-templates/format-defaults", () =>
            Results.Ok(
                new
                {
                    format = ContractManagement.Domain.Internal.ContractFormat.Default with
                    {
                        WordOverrides = [],
                    },
                    fonts = ContractManagement.Domain.Internal.ContractFormat.Fonts,
                }
            )
        );
        secured.MapPost(
            "/contract-templates/{id:long}/format-preview",
            async (
                long id,
                ContractManagement.Domain.Internal.ContractFormat input,
                HttpContext c,
                IInternalRepository repository,
                InternalWordTemplates word,
                CancellationToken ct
            ) =>
            {
                if (!Current(c).CanManageTemplates)
                    throw new InternalAppException(403, "Bạn không có quyền quản lý mẫu.");
                var template = (await repository.Templates(ct)).SingleOrDefault(t => t.Id == id && t.WordStorageKey is not null)
                    ?? throw new InternalAppException(404, "Không tìm thấy mẫu Word đang hoạt động.");
                var pdf = await word.PreviewStoredWord(
                    template with
                    {
                        PrintFormat = ContractFormatSettings.ValidateWord(input),
                    },
                    true,
                    ct
                );
                return Results.Ok(new { base64 = Convert.ToBase64String(pdf) });
            }
        );
        secured.MapPut(
            "/contract-templates/{id:long}/format",
            async (
                long id,
                ContractManagement.Domain.Internal.ContractFormat input,
                HttpContext c,
                ContractFormatSettings s,
                CancellationToken ct
            ) => Results.Ok(await s.Save(id, input, Current(c), ct))
        );
        // Document types (Loại văn bản): everyone reads them for labels; Hành chính adds, changes, hides or deletes them.
        secured.MapGet("/document-categories", async (DocumentCategories s, CancellationToken ct) => Results.Ok(await s.List(ct)));
        secured.MapPost(
            "/document-categories",
            async (DocumentCategoryInput input, HttpContext c, DocumentCategories s, CancellationToken ct) =>
                Results.Ok(await s.Create(input, Current(c), ct))
        );
        secured.MapPut(
            "/document-categories/{id:int}",
            async (int id, DocumentCategoryInput input, HttpContext c, DocumentCategories s, CancellationToken ct) =>
                Results.Ok(await s.Update(id, input, Current(c), ct))
        );
        secured.MapDelete("/document-categories/{id:int}", async (int id, HttpContext c, DocumentCategories s, CancellationToken ct) =>
        {
            await s.Delete(id, Current(c), ct);
            return Results.NoContent();
        });
        secured.MapGet("/contract-templates", async (IInternalRepository r, CancellationToken ct) => Results.Ok(await r.Templates(ct)));
        var management = secured
            .MapGroup("/template-library")
            .AddEndpointFilter(
                async (ctx, next) =>
                {
                    if (!Current(ctx.HttpContext).CanManageTemplates)
                        return Results.StatusCode(403);
                    return await next(ctx);
                }
            );
        management.MapGet("", async (InternalRepository r, CancellationToken ct) => Results.Ok(await r.TemplateLibrary(true, ct)));
        management.MapGet(
            "/{id:long}/editor",
            async (long id, InternalRepository r, MasterDbContext db, InternalWordTemplates service, HttpContext c, CancellationToken ct) =>
            {
                var row = await db.ContractTemplates.AsNoTracking().SingleOrDefaultAsync(t => t.ContractTemplateId == id && t.IsActive, ct);
                var template = (await r.TemplateLibrary(true, ct, id)).SingleOrDefault();
                if (row == null || template == null)
                    return Results.NotFound();
                return Results.Ok(
                    new
                    {
                        extraction = await service.OpenTemplate(template, Current(c).Id, ct),
                        stamp = (row.UpdatedDate ?? row.CreatedDate).Ticks.ToString(),
                        template,
                    }
                );
            }
        );
        management
            .MapPost(
                "/{id:long}/preview",
                async (
                    long id,
                    WordTemplateInput input,
                    HttpContext c,
                    InternalRepository repository,
                    InternalWordTemplates service,
                    CancellationToken ct
                ) =>
                {
                    var template = (await repository.TemplateLibrary(true, ct, id)).SingleOrDefault()
                        ?? throw new InternalAppException(404, "Không tìm thấy mẫu đang hoạt động.");
                    var format = template.WordStorageKey is null ? null : template.PrintFormat;
                    return Results.Ok(await service.Preview(input, Current(c).Id, ct, format));
                }
            )
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));
        management
            .MapPut(
                "/{id:long}",
                async (long id, string stamp, WordActivation input, HttpContext c, InternalWordTemplates service, CancellationToken ct) =>
                    Results.Ok(await service.Activate(input, Current(c).Id, ct, id, stamp))
            )
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));
        // A blank contract to write from scratch; it then goes through extract like an uploaded file.
        secured.MapPost("/contract-templates/word/blank", () =>
            Results.Ok(new { fileName = "van-ban-moi.docx", base64 = Convert.ToBase64String(InternalWordDocument.Blank()) })
        );
        secured.MapPost(
            "/contract-templates/word/extract",
            async (TemplateFileInput input, HttpContext c, InternalWordTemplates service, CancellationToken ct) =>
                Results.Ok(await service.Extract(input, Current(c).Id, ct))
        );
        secured
            .MapPost(
                "/contract-templates/word/preview",
                async (WordTemplateInput input, HttpContext c, InternalWordTemplates service, CancellationToken ct) =>
                    Results.Ok(await service.Preview(input, Current(c).Id, ct))
            )
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));
        secured
            .MapPost(
                "/contract-templates/word/activate",
                async (WordActivation input, HttpContext c, InternalWordTemplates service, CancellationToken ct) =>
                    Results.Ok(await service.Activate(input, Current(c).Id, ct))
            )
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(48 * 1024 * 1024));
        secured.MapGet(
            "/contract-templates/{id:long}/word-details",
            async (long id, IInternalRepository repository, InternalWordTemplates service, CancellationToken ct) =>
            {
                var template = (await repository.Templates(ct)).SingleOrDefault(t => t.Id == id)
                    ?? throw new ArgumentException("Không tìm thấy mẫu hợp đồng đang hoạt động.");
                return Results.Ok(InternalWordDetails.Extract(await service.ReadWord(template, ct), template.Name));
            }
        );
        secured.MapPost(
            "/contract-templates/{id:long}/word-preview",
            async (long id, WordStoredPreview input, IInternalRepository repository, InternalWordTemplates service, CancellationToken ct) =>
            {
                var template = (await repository.Templates(ct)).SingleOrDefault(t => t.Id == id)
                    ?? throw new ArgumentException("Không tìm thấy mẫu hợp đồng đang hoạt động.");
                var bytes = await service.PreviewStoredWord(template, input.Pdf, ct);
                return Results.Ok(
                    new { base64 = Convert.ToBase64String(bytes), contentType = input.Pdf ? "application/pdf" : InternalWordDocument.Mime }
                );
            }
        );
        secured.MapGet("/contract-templates/{id:long}", async (long id, IInternalRepository r, CancellationToken ct) =>
            (await r.Templates(ct)).FirstOrDefault(t => t.Id == id) is { } t ? Results.Ok(t) : Results.NotFound()
        );
        // The code each document type puts in the number (DTC-HĐKT-…), set on the number rule screen.
        secured.MapGet("/number-rules/types", async (HttpContext c, DocumentCategories s, CancellationToken ct) =>
            Current(c).CanCheck || Current(c).CanApprove || Current(c).CanManageTemplates
                ? Results.Ok(await s.NumberCodes(ct))
                : throw new InternalAppException(403, "Bạn không có quyền xem quy tắc.")
        );
        secured.MapPut(
            "/number-rules/types/{id:int}",
            async (int id, DocumentNumberCodeInput input, HttpContext c, DocumentCategories s, CancellationToken ct) =>
                Results.Ok(await s.SetNumberCode(id, input.Code, Current(c), ct))
        );
        secured.MapGet(
            "/number-rules/{owner:long}",
            async (long owner, long? customerId, HttpContext c, ContractNumberRules rules, CancellationToken ct) =>
            {
                if (!Current(c).CanWrite && !Current(c).CanCheck && !Current(c).CanApprove)
                    throw new InternalAppException(403, "Bạn không có quyền xem quy tắc.");
                await rules.CheckOwner(owner, customerId, ct);
                return Results.Ok(new { rule = await rules.Read(owner, ct) });
            }
        );
        secured.MapPost(
            "/number-rules/{owner:long}",
            async (long owner, long? customerId, NumberRule input, HttpContext c, ContractNumberRules rules, CancellationToken ct) =>
                Results.Ok(await rules.Save(owner, customerId, input, Current(c), false, ct))
        );
        secured.MapPut(
            "/number-rules/{owner:long}",
            async (long owner, long? customerId, NumberRule input, HttpContext c, ContractNumberRules rules, CancellationToken ct) =>
                Results.Ok(await rules.Save(owner, customerId, input, Current(c), true, ct))
        );
    }
}
