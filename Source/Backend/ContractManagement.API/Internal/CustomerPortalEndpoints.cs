using System.Net;
using ContractManagement.API.Domains.Support;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Persistence.Master;
using ContractManagement.Infrastructure.Persistence.Master.Scans;
using ContractManagement.Infrastructure.Sms;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace ContractManagement.API.Internal;

public static class CustomerPortalEndpoints
{
    public const string CustomerKey = "Customer.Id.v1";

    /// <summary>Set by a verified review link (OTP for contracts): the session may only reach this one review until expiry.</summary>
    public const string LinkReviewKey = "Customer.LinkReview.v1";
    private const int MaxFailuresPerPhone = 5;
    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(15);
    private static readonly string[] OpenDuringPasswordChange = ["/auth/me", "/auth/change-password", "/auth/logout", "/auth/csrf"];

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/customer")
            .AddEndpointFilter(
                async (invocation, next) =>
                {
                    var c = invocation.HttpContext;
                    var path = c.Request.Path.Value!["/api/customer".Length..];
                    if (
                        path is "/auth/csrf" or "/auth/login" or "/auth/forgot-password" or "/auth/reset-password"
                        || path.StartsWith("/link/")
                    )
                        return await next(invocation);
                    if (!long.TryParse(c.Session.GetString(CustomerKey), out var id))
                        throw new InternalAppException(401, "Vui lòng đăng nhập.");
                    var portal = c.RequestServices.GetRequiredService<ICustomerPortalRepository>();
                    var customer = await portal.Get(id, c.RequestAborted);
                    if (customer is null)
                    {
                        c.Session.Clear();
                        throw new InternalAppException(401, "Phiên đăng nhập hết hạn hoặc tài khoản đã khóa.");
                    }
                    if (long.TryParse(c.Session.GetString(LinkReviewKey), out var linkReview))
                    {
                        if (!await portal.LinkActive(linkReview, c.RequestAborted))
                        {
                            c.Session.Clear();
                            throw new InternalAppException(
                                410,
                                "Link đã hết hạn. Liên hệ nhân viên phụ trách để nhận link mới.",
                                "LINK_EXPIRED"
                            );
                        }
                        // A prospect has no portal account, so they also sign this one contract through the link (signing still asks its own OTP).
                        if (
                            !(
                                path is "/auth/me" or "/auth/logout"
                                || path == $"/reviews/{linkReview}"
                                || path.StartsWith($"/reviews/{linkReview}/")
                                || path == "/onlyoffice/session"
                                || path == $"/signing/{linkReview}"
                                || path.StartsWith($"/signing/{linkReview}/")
                            )
                        )
                            throw new InternalAppException(
                                403,
                                "Vui lòng đăng nhập bằng số điện thoại và mật khẩu để quản lý tài khoản.",
                                "REVIEW_LINK_SESSION"
                            );
                    }
                    else if (customer.MustChangePassword && !OpenDuringPasswordChange.Contains(path))
                        throw new InternalAppException(403, "Bạn cần đổi mật khẩu tạm trước khi tiếp tục.", "PASSWORD_CHANGE_REQUIRED");
                    c.Items[CustomerKey] = customer;
                    if (!HttpMethods.IsGet(c.Request.Method))
                        await c.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(c);
                    return await next(invocation);
                }
            );
        api.MapGet("/auth/csrf", (HttpContext c, IAntiforgery csrf) => Results.Ok(new { token = csrf.GetAndStoreTokens(c).RequestToken }));
        api.MapPost(
                "/auth/login",
                async (
                    CustomerLoginInput input,
                    HttpContext c,
                    IAntiforgery csrf,
                    ICustomerPortalRepository r,
                    IMemoryCache cache,
                    CancellationToken ct
                ) =>
                {
                    await csrf.ValidateRequestAsync(c);
                    var phone = PhoneNumber.Normalize(input.Phone);
                    if (phone is null || string.IsNullOrEmpty(input.Password) || input.Password.Length > 200)
                        throw new InternalAppException(401, "Số điện thoại hoặc mật khẩu không đúng.");
                    var failureKey = ReviewLinkOtp.LoginFailureKey(phone);
                    if (cache.TryGetValue(failureKey, out int failures) && failures >= MaxFailuresPerPhone)
                        throw new InternalAppException(
                            429,
                            "Sai mật khẩu quá nhiều lần. Thử lại sau 15 phút hoặc liên hệ nhân viên phụ trách."
                        );
                    var customer = await r.Login(phone, input.Password, ct);
                    if (customer is null)
                    {
                        cache.Set(failureKey, failures + 1, FailureWindow);
                        throw new InternalAppException(401, "Số điện thoại hoặc mật khẩu không đúng.");
                    }
                    cache.Remove(failureKey);
                    await SessionSignIn.Customer(c, customer.Id, ct);
                    return Results.Ok(customer);
                }
            )
            .RequireRateLimiting("customer-login");
        // Forgotten password: a code to the email of the account, then a new password; signs the customer in.
        api.MapPost(
                "/auth/forgot-password",
                async (CustomerForgotInput input, HttpContext c, IAntiforgery csrf, CustomerProfileService profile, CancellationToken ct) =>
                {
                    await csrf.ValidateRequestAsync(c);
                    await profile.ForgotPasswordAsync(input.Phone, ct);
                    return Results.Ok(new { message = CustomerProfileService.ForgotAnswer });
                }
            )
            .RequireRateLimiting("customer-login");
        api.MapPost(
                "/auth/reset-password",
                async (
                    CustomerResetInput input,
                    HttpContext c,
                    IAntiforgery csrf,
                    CustomerProfileService profile,
                    ICustomerPortalRepository r,
                    CancellationToken ct
                ) =>
                {
                    await csrf.ValidateRequestAsync(c);
                    var id = await profile.ResetPasswordAsync(input.Phone, input.Code, input.NewPassword, ct);
                    await SessionSignIn.Customer(c, id, ct);
                    return Results.Ok(await r.Get(id, ct));
                }
            )
            .RequireRateLimiting("customer-login");
        // The token travels in the body, not the URL, so it stays out of API request logs.
        api.MapPost(
                "/link/status",
                async (ReviewLinkInput input, HttpContext c, IAntiforgery csrf, ICustomerPortalRepository r, CancellationToken ct) =>
                {
                    await csrf.ValidateRequestAsync(c);
                    var link = await r.OpenLink(input.Token, ct);
                    if (link.IsQuotation)
                        SessionSignIn.CustomerLink(c, link.CustomerId, link.ReviewId);
                    var verified = link.IsQuotation || c.Session.GetString(LinkReviewKey) == link.ReviewId.ToString();
                    return Results.Ok(
                        new
                        {
                            verified,
                            reviewId = verified ? link.ReviewId : (long?)null,
                            link.ExpiresAt,
                        }
                    );
                }
            )
            .RequireRateLimiting("customer-login");
        api.MapPost(
                "/link/otp",
                async (
                    ReviewLinkInput input,
                    HttpContext c,
                    IAntiforgery csrf,
                    ICustomerPortalRepository r,
                    ReviewLinkOtp otp,
                    CancellationToken ct
                ) =>
                {
                    await csrf.ValidateRequestAsync(c);
                    await otp.Issue(await r.OpenLink(input.Token, ct), input.Phone, ct);
                    return Results.NoContent();
                }
            )
            .RequireRateLimiting("customer-login");
        api.MapPost(
                "/link/verify",
                async (
                    ReviewLinkInput input,
                    HttpContext c,
                    IAntiforgery csrf,
                    ICustomerPortalRepository r,
                    ReviewLinkOtp otp,
                    CancellationToken ct
                ) =>
                {
                    await csrf.ValidateRequestAsync(c);
                    var link = await r.OpenLink(input.Token, ct);
                    otp.Verify(link.ReviewId, input.Otp);
                    await r.RecordLinkVerified(link, ct);
                    SessionSignIn.CustomerLink(c, link.CustomerId, link.ReviewId);
                    return Results.Ok(new { reviewId = link.ReviewId });
                }
            )
            .RequireRateLimiting("customer-login");
        api.MapGet("/auth/me", (HttpContext c) =>
        {
            var customer = Current(c);
            return Results.Ok(
                new
                {
                    customer.Id,
                    customer.Name,
                    customer.MustChangePassword,
                    linkReviewId = c.Session.GetString(LinkReviewKey),
                }
            );
        });
        api.MapPost("/auth/logout", (HttpContext c) =>
        {
            c.Session.Clear();
            return Results.NoContent();
        });
        api.MapPost(
                "/auth/change-password",
                async (CustomerChangePasswordInput input, HttpContext c, ICustomerPortalRepository r, CancellationToken ct) =>
                {
                    var id = Current(c).Id;
                    await r.ChangePassword(id, input, ct);
                    await SessionSignIn.Customer(c, id, ct);
                    return Results.Ok(await r.Get(id, ct));
                }
            )
            .RequireRateLimiting("customer-login");
        // Scans of the customer's contracts, opened with a key of their own (017-customer-file-keys.sql).
        api.MapGet("/scans", async (HttpContext c, CustomerScanService scans, CancellationToken ct) =>
            Results.Ok(await scans.ListAsync(Current(c).Id, ct))
        );
        api.MapGet("/scans/contracts", async (HttpContext c, SignedEvidenceService scans, CancellationToken ct) =>
            Results.Ok(await scans.ListContractsForCustomerAsync(Current(c).Id, ct))
        );
        api.MapPost(
                "/scans/contracts/{documentId:long}/scans",
                async (long documentId, IFormFile? file, HttpContext c, CustomerScanService scans, CancellationToken ct) =>
                {
                    if (file is null || file.Length == 0 || file.Length > 21 * 1024 * 1024)
                        throw new ArgumentException("Chọn tệp bản scan có nội dung, tối đa 20 MB.");
                    await using var stream = new MemoryStream();
                    await file.CopyToAsync(stream, ct);
                    return Results.Ok(await scans.UploadAsync(Current(c).Id, documentId, file.FileName, stream.ToArray(), ct));
                }
            )
            .WithMetadata(new RequestSizeLimitAttribute(21 * 1024 * 1024))
            .DisableAntiforgery();
        // The app's scanner: the pages a customer scanned, back as a PDF with selectable text; nothing is stored.
        api.MapSearchablePdf("/scans/searchable-pdf");
        api.MapGet("/scans/{fileId:long}/file", async (long fileId, HttpContext c, CustomerScanService scans, CancellationToken ct) =>
        {
            var file = await scans.OpenAsync(Current(c).Id, fileId, c.Request.Headers["X-File-Key"].FirstOrDefault(), ct);
            ScanEndpoints.RecordFileAccess(c, "Customer", Current(c).Id, "scans", fileId);
            return Results.File(file.Content, file.ContentType, file.FileName);
        });
        // The customer's own vault (022): documents they keep with us; no employee can open them.
        api.MapGet(
            "/vault",
            async (
                string? q,
                string? from,
                string? to,
                string? category,
                bool? trash,
                HttpContext c,
                CustomerVaultService vault,
                CancellationToken ct
            ) => Results.Ok(await vault.ListAsync(Current(c).Id, q, from, to, category, trash == true, ct))
        );
        api.MapGet("/vault/categories", async (HttpContext c, CustomerVaultService vault, CancellationToken ct) =>
            Results.Ok(await vault.CategoriesAsync(Current(c).Id, ct))
        );
        api.MapGet("/vault/usage", async (HttpContext c, CustomerVaultService vault, CancellationToken ct) =>
            Results.Ok(await vault.UsageAsync(Current(c).Id, ct))
        );
        api.MapPost("/vault", async (HttpContext c, CustomerVaultService vault, CancellationToken ct) =>
            {
                var form = await c.Request.ReadFormAsync(ct);
                var file = form.Files.GetFile("file");
                if (file is null || file.Length == 0 || file.Length > CustomerVaultService.MaxFileBytes)
                    throw new ArgumentException("Chọn tệp có nội dung, tối đa 20 MB.");
                await using var stream = new MemoryStream();
                await file.CopyToAsync(stream, ct);
                return Results.Ok(
                    await vault.UploadAsync(
                        Current(c).Id,
                        file.FileName,
                        stream.ToArray(),
                        form["title"],
                        form["note"],
                        form["category"],
                        form["expiresOn"],
                        ct
                    )
                );
            })
            .WithMetadata(new RequestSizeLimitAttribute(21 * 1024 * 1024));
        api.MapPut(
            "/vault/{id:long}",
            async (long id, CustomerVaultEditInput input, HttpContext c, CustomerVaultService vault, CancellationToken ct) =>
            {
                await vault.UpdateAsync(
                    Current(c).Id,
                    id,
                    new CustomerVaultEdit(input.Title, input.Note, input.Category, input.ExpiresOn, input.RemindDays),
                    ct
                );
                return Results.NoContent();
            }
        );
        api.MapDelete("/vault/{id:long}", async (long id, HttpContext c, CustomerVaultService vault, CancellationToken ct) =>
        {
            await vault.TrashAsync(Current(c).Id, id, ct);
            return Results.NoContent();
        });
        api.MapPost("/vault/{id:long}/restore", async (long id, HttpContext c, CustomerVaultService vault, CancellationToken ct) =>
        {
            await vault.RestoreAsync(Current(c).Id, id, ct);
            return Results.NoContent();
        });
        api.MapDelete("/vault/trash/{id:long}", async (long id, HttpContext c, CustomerVaultService vault, CancellationToken ct) =>
        {
            await vault.PurgeAsync(Current(c).Id, id, ct);
            return Results.NoContent();
        });
        api.MapPost(
            "/vault/{id:long}/keywords",
            async (long id, CustomerVaultKeywordInput input, HttpContext c, CustomerVaultService vault, CancellationToken ct) =>
            {
                await vault.AddKeywordAsync(Current(c).Id, id, input.Type, input.Value, ct);
                return Results.NoContent();
            }
        );
        api.MapDelete(
            "/vault/{id:long}/keywords/{keywordId:long}",
            async (long id, long keywordId, HttpContext c, CustomerVaultService vault, CancellationToken ct) =>
            {
                await vault.RemoveKeywordAsync(Current(c).Id, id, keywordId, ct);
                return Results.NoContent();
            }
        );
        api.MapGet("/vault/{id:long}/file", async (long id, HttpContext c, CustomerVaultService vault, CancellationToken ct) =>
        {
            var file = await vault.OpenAsync(Current(c).Id, id, c.Request.Headers["X-File-Key"].FirstOrDefault(), ct);
            ScanEndpoints.RecordFileAccess(c, "Customer", Current(c).Id, "vault", id);
            return Results.File(file.Content, file.ContentType, file.FileName);
        });
        api.MapPost("/vault/{id:long}/reread", async (long id, HttpContext c, CustomerVaultService vault, CancellationToken ct) =>
        {
            await vault.RereadAsync(Current(c).Id, id, c.Request.Headers["X-File-Key"].FirstOrDefault(), ct);
            return Results.NoContent();
        });
        api.MapPost(
            "/vault/{id:long}/email",
            async (long id, CustomerVaultEmailInput input, HttpContext c, CustomerVaultService vault, CancellationToken ct) =>
                Results.Ok(
                    new
                    {
                        sent = await vault.EmailAsync(
                            Current(c).Id,
                            id,
                            c.Request.Headers["X-File-Key"].FirstOrDefault(),
                            input.Recipients,
                            input.Note,
                            ct
                        ),
                    }
                )
        );
        api.MapGet("/file-key", async (HttpContext c, CustomerScanService scans, CancellationToken ct) =>
            Results.Ok(await scans.KeyStatusAsync(Current(c).Id, ct))
        );
        api.MapPost("/file-key/code", async (CustomerKeyCodeInput input, HttpContext c, CustomerScanService scans, CancellationToken ct) =>
            Results.Ok(new { sentTo = await scans.SendKeyCodeAsync(Current(c).Id, input.Password, ct) })
        );
        api.MapPost("/file-key", async (CustomerSetKeyInput input, HttpContext c, CustomerScanService scans, CancellationToken ct) =>
            Results.Ok(new { recoveredFiles = await scans.SetKeyAsync(Current(c).Id, input.Password, input.Code, input.NewKey, ct) })
        );
        api.MapPost(
            "/file-key/change",
            async (CustomerChangeKeyInput input, HttpContext c, CustomerScanService scans, CancellationToken ct) =>
            {
                await scans.ChangeKeyAsync(Current(c).Id, input.CurrentKey, input.NewKey, ct);
                return Results.NoContent();
            }
        );
        // "Hồ sơ của tôi": a session from an emailed link opens one contract only, so the filter above keeps it out.
        api.MapGet("/profile", async (HttpContext c, CustomerProfileService profile, CancellationToken ct) =>
            Results.Ok(await profile.GetAsync(Current(c).Id, ct))
        );
        api.MapPost(
            "/profile/email/code",
            async (CustomerEmailCodeInput input, HttpContext c, CustomerProfileService profile, CancellationToken ct) =>
                Results.Ok(new { sentTo = await profile.SendEmailCodeAsync(Current(c).Id, input.Password, input.NewEmail, ct) })
        );
        api.MapPost(
            "/profile/email",
            async (CustomerEmailConfirmInput input, HttpContext c, CustomerProfileService profile, CancellationToken ct) =>
                Results.Ok(await profile.ConfirmEmailAsync(Current(c).Id, input.Code, ct))
        );
        api.MapGet(
            "/signing/{reviewId:long}",
            async (long reviewId, HttpContext c, ICustomerSigningService signing, CancellationToken ct) =>
                Results.Ok(await signing.PortalState(Current(c).Id, reviewId, ct))
        );
        api.MapPost(
            "/signing/{reviewId:long}/otp/request",
            async (long reviewId, HttpContext c, ICustomerSigningService signing, CancellationToken ct) =>
                Results.Ok(await signing.RequestPortalOtp(Current(c).Id, reviewId, ct))
        );
        api.MapPost(
            "/signing/{reviewId:long}/otp/verify",
            async (
                long reviewId,
                CustomerSigningOtpVerification input,
                HttpContext c,
                ICustomerSigningService signing,
                CancellationToken ct
            ) =>
            {
                await signing.VerifyPortalOtp(Current(c).Id, reviewId, input, ct);
                return Results.NoContent();
            }
        );
        api.MapGet(
            "/signing/{reviewId:long}/document",
            async (long reviewId, string challengeId, HttpContext c, ICustomerSigningService signing, CancellationToken ct) =>
                Results.File(
                    await signing.PortalDocument(Current(c).Id, reviewId, challengeId, ct),
                    "application/pdf",
                    "contract-company-signed.pdf"
                )
        );
        api.MapGet(
            "/signing/{reviewId:long}/final-document",
            async (long reviewId, HttpContext c, ICustomerSigningService signing, CancellationToken ct) =>
                Results.File(await signing.PortalFinalDocument(Current(c).Id, reviewId, ct), "application/pdf", "signed-contract.pdf")
        );
        api.MapPost(
            "/signing/{reviewId:long}/sign",
            async (long reviewId, CustomerSigningRequest input, HttpContext c, ICustomerSigningService signing, CancellationToken ct) =>
                Results.File(
                    await signing.PortalSign(
                        Current(c).Id,
                        reviewId,
                        input,
                        c.Connection.RemoteIpAddress?.ToString(),
                        c.Request.Headers.UserAgent.ToString(),
                        ct
                    ),
                    "application/pdf",
                    "signed-contract.pdf"
                )
        );
        api.MapGet("/reviews", async (HttpContext c, ICustomerPortalRepository r, CancellationToken ct) =>
            Results.Ok(await r.Reviews(Current(c).Id, ct))
        );
        // The portal contract bell: derived from the customer's contracts; the browser keeps which items were read.
        api.MapGet("/contract-notices", async (HttpContext c, ICustomerPortalRepository r, CancellationToken ct) =>
            Results.Ok(await r.Notices(Current(c).Id, ct))
        );
        api.MapGet(
            "/reviews/{id:long}/word",
            async (long id, bool? pdf, HttpContext c, ICustomerPortalRepository r, InternalWordTemplates word, CancellationToken ct) =>
            {
                await r.Review(Current(c).Id, id, ct);
                var bytes = await word.CustomerWord(id, Current(c).Id, pdf != false, ct);
                return Results.Ok(
                    new
                    {
                        base64 = Convert.ToBase64String(bytes),
                        contentType = pdf != false ? "application/pdf" : InternalWordDocument.Mime,
                    }
                );
            }
        );
        async Task<IResult> QuotationFile(long id, HttpContext c, QuotationDocumentService workbooks, CancellationToken ct)
        {
            var file = await workbooks.CustomerFile(id, Current(c).Id, ct);
            return Results.Ok(new { fileName = file.FileName, base64 = Convert.ToBase64String(file.Bytes) });
        }
        api.MapGet("/reviews/{id:long}/document", QuotationFile);
        OnlyOfficeEndpoints.MapCustomer(api, app.Configuration, app.Environment);
        api.MapGet("/reviews/{id:long}", async (long id, HttpContext c, ICustomerPortalRepository r, CancellationToken ct) =>
            Results.Ok(await r.Review(Current(c).Id, id, ct))
        );
        api.MapPost(
            "/reviews/{id:long}/comments",
            async (long id, CommentInput input, HttpContext c, ICustomerPortalRepository r, CancellationToken ct) =>
                Results.Ok(await r.Comment(Current(c).Id, id, input, ct))
        );
        // The customer edits or removes their own comment while the review is open and the staff have not replied to it.
        api.MapPut(
            "/reviews/{id:long}/comments/{commentId:long}",
            async (long id, long commentId, CommentInput input, HttpContext c, ICustomerPortalRepository r, CancellationToken ct) =>
                Results.Ok(await r.EditComment(Current(c).Id, id, commentId, input, ct))
        );
        api.MapDelete(
            "/reviews/{id:long}/comments/{commentId:long}",
            async (long id, long commentId, HttpContext c, ICustomerPortalRepository r, CancellationToken ct) =>
            {
                await r.DeleteComment(Current(c).Id, id, commentId, ct);
                return Results.NoContent();
            }
        );
        api.MapPost(
            "/reviews/{id:long}/respond",
            async (long id, CustomerRespondInput input, HttpContext c, ICustomerPortalRepository r, CancellationToken ct) =>
                Results.Ok(
                    await r.Respond(
                        Current(c).Id,
                        id,
                        input,
                        c.Connection.RemoteIpAddress?.ToString(),
                        c.Request.Headers.UserAgent.ToString(),
                        ct
                    )
                )
        );

        // Hỗ trợ: the customer is CUSTOMER.customer_id from the portal session; the service (from main) keeps the workflow. No tenant: DTC itself.
        api.MapGet("/support/services", async (ISupportTicketService s, CancellationToken ct) =>
            Results.Ok(await s.GetAvailableServicesAsync(ct))
        );
        api.MapGet(
            "/support/tickets",
            async (string? status, string? priority, string? keyword, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
                Results.Ok(await s.GetAllForTenantAsync(0, "", TicketId(Current(c).Id), status, priority, keyword, ct))
        );
        api.MapGet("/support/tickets/{id:int}", async (int id, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            await s.GetByIdForCustomerAsync(id, 0, "", TicketId(Current(c).Id), ct) is { } t
                ? Results.Ok(t)
                : throw new InternalAppException(404, "Không tìm thấy yêu cầu hỗ trợ.")
        );
        api.MapGet(
            "/support/tickets/{id:int}/images/{imageId:long}",
            async (int id, long imageId, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
                await InternalHost.TicketImage(await s.GetByIdForCustomerAsync(id, 0, "", TicketId(Current(c).Id), ct), imageId, c, s, ct)
        );
        api.MapPost(
            "/support/tickets",
            async (CreateSupportTicketRequestDto input, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(input.ResolvedSubject) || string.IsNullOrWhiteSpace(input.ResolvedDescription))
                    throw new ArgumentException("Vui lòng nhập đầy đủ tiêu đề và nội dung yêu cầu hỗ trợ.");
                var customer = Current(c);
                return Results.Ok(await s.CreateCustomerTicketAsync(0, "", "", TicketId(customer.Id), customer.Name, input, ct));
            }
        );
        // Not satisfied with the result: the customer reopens their closed ticket with a reason.
        api.MapPost(
            "/support/tickets/{id:int}/reopen",
            async (int id, TicketReopenInput input, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            {
                var customer = Current(c);
                return await s.ReopenByCustomerAsync(id, TicketId(customer.Id), customer.Name, input.Reason, ct) is { } t
                    ? Results.Ok(t)
                    : throw new InternalAppException(404, "Không tìm thấy yêu cầu hỗ trợ.");
            }
        );
        api.MapGet("/notifications", async (string? status, int? limit, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
        {
            var (items, unreadCount) = await s.GetCustomerNotificationsAsync(
                TicketId(Current(c).Id),
                status ?? "all",
                Math.Clamp(limit ?? 20, 1, 50),
                ct
            );
            return Results.Ok(new { items, unreadCount });
        });
        api.MapGet("/notifications/unread-count", async (HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            Results.Ok(new { count = await s.GetCustomerUnreadNotificationCountAsync(TicketId(Current(c).Id), ct) })
        );
        api.MapPatch("/notifications/{id:int}/read", async (int id, HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            await s.MarkCustomerNotificationReadAsync(TicketId(Current(c).Id), id, ct)
                ? Results.NoContent()
                : throw new InternalAppException(404, "Không tìm thấy thông báo.")
        );
        api.MapPost("/notifications/mark-all-read", async (HttpContext c, ISupportTicketService s, CancellationToken ct) =>
            Results.Ok(new { changed = await s.MarkAllCustomerNotificationsReadAsync(TicketId(Current(c).Id), ct) })
        );

        // eSMS delivery report: outside the session/CSRF groups, accepted only from the provider's IPs.
        app.MapGet(
            "/api/sms/esms/callback",
            async (HttpContext c, SmsCallbackProcessor processor, IOptions<EsmsOptions> options, ILogger<SmsCallbackProcessor> logger) =>
            {
                var ip = c.Connection.RemoteIpAddress;
                var allowed =
                    options.Value.AllowAnyCallbackIp
                    || options.Value.AllowedCallbackIps.Any(a =>
                        IPAddress.TryParse(a, out var x)
                        && ip is not null
                        && (x.Equals(ip) || (ip.IsIPv4MappedToIPv6 && x.Equals(ip.MapToIPv4())))
                    );
                if (!allowed)
                    return Results.Ok();
                try
                {
                    await processor.Process(c.Request.Query, c.Request.QueryString.Value ?? "", ip?.ToString(), c.RequestAborted);
                }
                catch (Exception e) when (!c.RequestAborted.IsCancellationRequested)
                {
                    logger.LogWarning(e, "eSMS callback processing failed.");
                }
                return Results.Ok();
            }
        );
    }

    private static CustomerSession Current(HttpContext c) => (CustomerSession)c.Items[CustomerKey]!;

    public sealed record CustomerEmailCodeInput(string? Password, string? NewEmail);

    public sealed record CustomerForgotInput(string? Phone);

    public sealed record CustomerKeyCodeInput(string? Password);

    public sealed record CustomerVaultEditInput(string? Title, string? Note, string? Category, string? ExpiresOn, int? RemindDays);

    public sealed record CustomerVaultKeywordInput(string? Type, string? Value);

    public sealed record CustomerVaultEmailInput(List<string?>? Recipients, string? Note);

    public sealed record CustomerSetKeyInput(string? Password, string? Code, string? NewKey);

    public sealed record CustomerChangeKeyInput(string? CurrentKey, string? NewKey);

    public sealed record CustomerResetInput(string? Phone, string? Code, string? NewPassword);

    public sealed record CustomerEmailConfirmInput(string? Code);

    /// <summary>The ticket service (from main) keys people by int.</summary>
    internal static int TicketId(long id) => checked((int)id);

    public sealed record TicketReopenInput(string? Reason);
}
