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

/// <summary>Support tickets, for the departments and for Ban Giám Đốc.</summary>
public static partial class InternalHost
{
    private static void MapTickets(RouteGroupBuilder api)
    {
        // Hỗ trợ khách hàng: 2 phòng ban (Kỹ thuật, Hành chính) có ticket.handle/ticket.manage.all; Ban Giám Đốc (ticket.oversee) xử lý được ticket của cả 2 phòng
        var tickets = api.MapGroup("/tickets")
            .AddEndpointFilter(
                async (invocation, next) =>
                {
                    var c = invocation.HttpContext;
                    var user = await User(c, c.RequestServices.GetRequiredService<IInternalRepository>(), c.RequestAborted);
                    RequirePasswordChanged(user);
                    if (
                        !user.Permissions.Contains("ticket.handle")
                        && !user.Permissions.Contains("ticket.manage.all")
                        && !user.Permissions.Contains("ticket.oversee")
                    )
                        throw new InternalAppException(403, "Bạn không có quyền xử lý yêu cầu hỗ trợ.");
                    c.Items[UserKey] = user;
                    if (!HttpMethods.IsGet(c.Request.Method))
                        await c.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(c);
                    return await next(invocation);
                }
            );
        tickets.MapGet(
            "",
            async (
                string? status,
                string? priority,
                string? department,
                string? keyword,
                int? page,
                string? sort,
                bool? desc,
                HttpContext c,
                ISupportTicketService s,
                CancellationToken ct
            ) =>
                // With a page: the web's list. Without: the whole list, as the app reads it.
                page is { } number
                    ? Results.Ok(
                        await s.GetPageForAdminAsync(
                            TicketActor(c).Id,
                            new(keyword, status, priority, department, number, sort, desc == true),
                            ct
                        )
                    )
                    : Results.Ok(await s.GetAllForAdminAsync(TicketActor(c).Id, status, priority, department, keyword, ct))
        );
        tickets.MapGet("/{id:int}", async (int id, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            await s.GetByIdAsync(id, TicketActor(c).Id, ct) is { } t
                ? Results.Ok(t)
                : throw new InternalAppException(404, "Không tìm thấy yêu cầu hỗ trợ hoặc bạn không có quyền truy cập.")
        );
        tickets.MapGet(
            "/{id:int}/images/{imageId:long}",
            async (int id, long imageId, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
                await TicketImage(await s.GetByIdAsync(id, TicketActor(c).Id, ct), imageId, c, s, ct)
        );
        tickets.MapGet("/{id:int}/staff", async (int id, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            Results.Ok(await s.GetDepartmentStaffAsync(id, TicketActor(c).Id, ct))
        );
        tickets.MapPost(
            "/{id:int}/assign",
            async (int id, AssignTicketToStaffRequestDto input, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
                Found(await s.AssignToStaffAsync(id, TicketManager(c).Id, TicketActor(c).Name, input, ct))
        );
        // A ticket the customer sent to the wrong department: its head passes it on, the new head and the customer are told.
        tickets.MapGet("/{id:int}/transfer-targets", async (int id, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            Found(await s.GetTransferTargetsAsync(id, TicketManager(c).Id, ct))
        );
        tickets.MapPost(
            "/{id:int}/transfer",
            async (int id, TransferTicketDepartmentRequestDto input, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
                Found(await s.TransferToDepartmentAsync(id, TicketManager(c).Id, TicketActor(c).Name, input, ct))
        );
        tickets.MapPost(
            "/{id:int}/staff-complete",
            async (int id, StaffCompleteTicketRequestDto input, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(input.Resolution))
                    throw new ArgumentException("Vui lòng nhập phương án/kết quả xử lý.");
                return Found(await s.StaffCompleteAsync(id, TicketActor(c).Id, TicketActor(c).Name, input, ct));
            }
        );
        tickets.MapPost(
            "/{id:int}/resolve",
            async (int id, HeadResolveTicketRequestDto input, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
                Found(await s.HeadResolveAsync(id, TicketManager(c).Id, TicketActor(c).Name, input, ct))
        );
        tickets.MapPatch(
            "/{id:int}/status",
            async (int id, UpdateTicketStatusRequestDto input, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
                Found(await s.UpdateTicketStatusAsync(id, TicketManager(c).Id, TicketActor(c).Name, input, ct))
        );
        // Ticket notifications of main's AdminNotificationsController: the service already scopes them to the head / assigned staff.
        tickets.MapGet("/notifications", async (string? status, int? limit, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
        {
            var (items, unreadCount) = await s.GetAdminNotificationsAsync(
                TicketActor(c).Id,
                status ?? "all",
                Math.Clamp(limit ?? 20, 1, 100),
                ct
            );
            return Results.Ok(new { items, unreadCount });
        });
        tickets.MapPatch("/notifications/{id:int}/read", async (int id, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            await s.MarkAdminNotificationReadAsync(TicketActor(c).Id, id, ct)
                ? Results.NoContent()
                : throw new InternalAppException(404, "Không tìm thấy thông báo.")
        );
        tickets.MapPost("/notifications/mark-all-read", async (HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            Results.Ok(new { changed = await s.MarkAllAdminNotificationsReadAsync(TicketActor(c).Id, ct) })
        );
        // Ban Giám Đốc sees every ticket customers sent, in any department, and can delete one; it handles them through /tickets like a head.
        var directorTickets = api.MapGroup("/director/tickets")
            .AddEndpointFilter(
                async (invocation, next) =>
                {
                    var c = invocation.HttpContext;
                    var user = await User(c, c.RequestServices.GetRequiredService<IInternalRepository>(), c.RequestAborted);
                    RequirePasswordChanged(user);
                    if (!user.Permissions.Contains("ticket.oversee"))
                        throw new InternalAppException(403, "Chỉ Ban Giám Đốc được xem toàn bộ ticket của khách hàng.");
                    c.Items[UserKey] = user;
                    if (!HttpMethods.IsGet(c.Request.Method))
                        await c.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(c);
                    return await next(invocation);
                }
            );
        directorTickets.MapGet(
            "",
            async (
                string? status,
                string? priority,
                string? department,
                string? keyword,
                int? page,
                string? sort,
                bool? desc,
                ISupportTicketService s,
                CancellationToken ct
            ) => Results.Ok(await s.GetPageForDirectorAsync(new(keyword, status, priority, department, page ?? 1, sort, desc == true), ct))
        );
        directorTickets.MapGet(
            "/{id:int}/images/{imageId:long}",
            async (int id, long imageId, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
                await TicketImage(await s.GetByIdForDirectorAsync(id, TicketActor(c).Id, ct), imageId, c, s, ct)
        );
        directorTickets.MapGet("/{id:int}", async (int id, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            Found(await s.GetByIdForDirectorAsync(id, TicketActor(c).Id, ct))
        );
        directorTickets.MapPost("/{id:int}/delete", async (int id, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            await s.DeleteByDirectorAsync(id, TicketActor(c).Id, TicketActor(c).Name, ct)
                ? Results.NoContent()
                : throw new InternalAppException(404, "Không tìm thấy yêu cầu hỗ trợ.")
        );
    }

    /// <summary>A picture of a ticket its reader may see. It never changes, so the browser keeps it for a day instead of asking again.</summary>
    internal static async Task<IResult> TicketImage(
        SupportTicketDto? ticket,
        long imageId,
        HttpContext c,
        ISupportTicketService s,
        CancellationToken ct
    )
    {
        if (ticket is null || await s.GetImageAsync(ticket, imageId, ct) is not { } image)
            throw new InternalAppException(404, "Không tìm thấy hình ảnh.");
        c.Response.Headers.CacheControl = "private, max-age=86400, immutable";
        return Results.File(image.Bytes, image.ContentType);
    }
}
