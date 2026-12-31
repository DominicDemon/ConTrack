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

/// <summary>Signing in, the employee's own profile, and the accounts Ban Giám Đốc manages.</summary>
public static partial class InternalHost
{
    private static void MapAccounts(RouteGroupBuilder api)
    {
        api.MapGet("/auth/csrf", (HttpContext context, IAntiforgery csrf) =>
            Results.Ok(new { token = csrf.GetAndStoreTokens(context).RequestToken })
        );
        api.MapPost(
                "/auth/login",
                async (
                    LoginInput input,
                    HttpContext context,
                    IAntiforgery csrf,
                    IInternalRepository repository,
                    MasterDbContext db,
                    Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
                    CancellationToken ct
                ) =>
                {
                    await csrf.ValidateRequestAsync(context);
                    if (
                        string.IsNullOrWhiteSpace(input.Username)
                        || input.Username.Length > 100
                        || string.IsNullOrEmpty(input.Password)
                        || input.Password.Length > 200
                    )
                        throw new InternalAppException(401, "Tên đăng nhập hoặc mật khẩu không đúng.");
                    var username = input.Username.Trim();
                    // Counted per account, however the name is typed (the database ignores case); an unknown name locks the same way, so it tells nothing.
                    var failureKey = LoginFailureKey(
                        await db
                            .Employees.Where(e => e.EmployeeUsername == username)
                            .Select(e => (long?)e.EmployeeId)
                            .FirstOrDefaultAsync(ct),
                        username
                    );
                    var failures = cache.TryGetValue(failureKey, out int count) ? count : 0;
                    if (failures >= MaxLoginFailures)
                        throw new InternalAppException(
                            429,
                            "Sai mật khẩu quá nhiều lần. Thử lại sau 15 phút hoặc nhờ quản trị cấp lại mật khẩu."
                        );
                    var user = await repository.Authenticate(username, input.Password, ct);
                    // Any internal role gets in; each screen checks its own permission.
                    if (user is null || user.Permissions.Length == 0)
                    {
                        cache.Set(failureKey, failures + 1, TimeSpan.FromMinutes(15));
                        throw new InternalAppException(401, "Tên đăng nhập hoặc mật khẩu không đúng.");
                    }
                    cache.Remove(failureKey);
                    await SessionSignIn.Employee(context, user.Id, ct);
                    return Results.Ok(user);
                }
            )
            .RequireRateLimiting("internal-login");
        api.MapGet("/auth/me", async (HttpContext c, IInternalRepository r, CancellationToken ct) => Results.Ok(await User(c, r, ct)));
        api.MapPost("/auth/logout", async (HttpContext c, IAntiforgery csrf) =>
        {
            await csrf.ValidateRequestAsync(c);
            c.Session.Clear();
            return Results.NoContent();
        });
        api.MapPost(
                "/auth/change-password",
                async (
                    EmployeeChangePasswordInput input,
                    HttpContext c,
                    IAntiforgery csrf,
                    IInternalRepository r,
                    IEmployeeAdmin accounts,
                    CancellationToken ct
                ) =>
                {
                    await csrf.ValidateRequestAsync(c);
                    var user = await User(c, r, ct);
                    await accounts.ChangePassword(user.Id, input, ct);
                    await SessionSignIn.Employee(c, user.Id, ct);
                    return Results.Ok(await r.GetUser(user.Id, ct));
                }
            )
            .RequireRateLimiting("internal-login");
        // "Hồ sơ của tôi": the employee's own account. A new email is confirmed by a code sent to it.
        api.MapGet("/profile", async (HttpContext c, IInternalRepository r, EmployeeProfileService profile, CancellationToken ct) =>
            Results.Ok(await profile.GetAsync((await User(c, r, ct)).Id, ct))
        );
        api.MapPost(
                "/profile/email/code",
                async (
                    EmailCodeInput input,
                    HttpContext c,
                    IAntiforgery csrf,
                    IInternalRepository r,
                    EmployeeProfileService profile,
                    CancellationToken ct
                ) =>
                {
                    await csrf.ValidateRequestAsync(c);
                    var user = await User(c, r, ct);
                    RequirePasswordChanged(user);
                    return Results.Ok(new { sentTo = await profile.SendEmailCodeAsync(user.Id, input.Password, input.NewEmail, ct) });
                }
            )
            .RequireRateLimiting("internal-login");
        api.MapPost(
                "/profile/email",
                async (
                    EmailConfirmInput input,
                    HttpContext c,
                    IAntiforgery csrf,
                    IInternalRepository r,
                    EmployeeProfileService profile,
                    CancellationToken ct
                ) =>
                {
                    await csrf.ValidateRequestAsync(c);
                    var user = await User(c, r, ct);
                    RequirePasswordChanged(user);
                    return Results.Ok(await profile.ConfirmEmailAsync(user.Id, input.Code, ct));
                }
            )
            .RequireRateLimiting("internal-login");
        var admin = api.MapGroup("/admin")
            .AddEndpointFilter(
                async (invocation, next) =>
                {
                    var c = invocation.HttpContext;
                    var user = await User(c, c.RequestServices.GetRequiredService<IInternalRepository>(), c.RequestAborted);
                    RequirePasswordChanged(user);
                    if (!user.CanManageEmployees)
                        throw new InternalAppException(403, "Bạn không có quyền quản lý tài khoản nhân viên.");
                    c.Items[UserKey] = user;
                    if (!HttpMethods.IsGet(c.Request.Method))
                        await c.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(c);
                    return await next(invocation);
                }
            );
        admin.MapGet("/employees", async (IEmployeeAdmin a, CancellationToken ct) => Results.Ok(await a.Employees(ct)));
        admin.MapGet("/departments", async (IEmployeeAdmin a, CancellationToken ct) => Results.Ok(await a.Departments(ct)));
        admin.MapPost("/employees", async (CreateEmployeeInput input, HttpContext c, IEmployeeAdmin a, CancellationToken ct) =>
            Results.Ok(await a.Create(input, Current(c), ct))
        );
        admin.MapPut(
            "/employees/{id:long}/position",
            async (long id, EmployeePositionInput input, HttpContext c, IEmployeeAdmin a, CancellationToken ct) =>
                Results.Ok(await a.SetPosition(id, input, Current(c), ct))
        );
        admin.MapPut(
            "/employees/{id:long}/status",
            async (long id, EmployeeStatusInput input, HttpContext c, IEmployeeAdmin a, CancellationToken ct) =>
                Results.Ok(await a.SetStatus(id, input, Current(c), ct))
        );
        admin.MapPost(
            "/employees/{id:long}/reset-password",
            async (
                long id,
                HttpContext c,
                IEmployeeAdmin a,
                Microsoft.Extensions.Caching.Memory.IMemoryCache cache,
                CancellationToken ct
            ) =>
            {
                var result = await a.ResetPassword(id, Current(c), ct);
                cache.Remove(LoginFailureKey(id, "")); // The new password works right away.
                return Results.Ok(result);
            }
        );
    }
}
