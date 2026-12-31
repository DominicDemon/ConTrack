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

/// <summary>The API server: services, request pipeline, and the endpoints of each area (one InternalHost.*.cs file per area).</summary>
public static partial class InternalHost
{
    internal const string UserKey = "Internal.EmployeeId.v1";

    /// <summary>A write the Sếp may do although they cannot edit contracts; the service behind it still checks the permission.</summary>
    private sealed class DirectorAction { }

    public static async Task Run(WebApplicationBuilder builder, string[] args)
    {
        var customerSession = AddServices(builder);
        var app = builder.Build();
        if (RecoveryCommands.IsCommand(args))
        {
            Environment.ExitCode = await RecoveryCommands.RunAsync(args, app.Services);
            return;
        }
        UsePipeline(app, customerSession);
        MapHealth(app);
        var api = app.MapGroup("/api/internal");
        MapAccounts(api);
        MapCatalog(api);
        MapQuotations(api);
        MapTickets(api);
        var secured = ContractGroup(api);
        MapContracts(api, secured);
        MapTemplates(secured);
        MapDraftWord(app, api, secured);
        MapSigning(secured);
        MapLookups(secured);
        ScanEndpoints.Map(api);
        CustomerPortalEndpoints.Map(app);
        await app.RunAsync();
    }

    /// <summary>Everything the server needs; returns the options of the customers' own session.</summary>
    private static SessionOptions AddServices(WebApplicationBuilder builder)
    {
        if (builder.Environment.IsDevelopment() && OperatingSystem.IsWindows())
        {
            // The default Windows EventLog provider can throw when a local developer
            // cannot write to the .NET Runtime event source, aborting requests while
            // Data Protection reports an ordinary development warning.
            builder.Logging.ClearProviders();
            builder.Logging.AddConsole();
        }
        var masterConn = builder.Configuration.GetConnectionString("MasterDatabase");
        if (string.IsNullOrWhiteSpace(masterConn))
        {
            masterConn = builder.Configuration.GetConnectionString("DefaultConnection")
                ?? builder.Configuration.GetConnectionString("CentralDatabase");
            if (!string.IsNullOrWhiteSpace(masterConn))
            {
                builder.Configuration["ConnectionStrings:MasterDatabase"] = masterConn;
            }
        }
        if (string.IsNullOrWhiteSpace(masterConn))
            throw new InvalidOperationException("Internal mode requires ConnectionStrings:MasterDatabase.");
        builder.Services.AddMasterDatabase(builder.Configuration);
        builder.Services.AddScoped<QuotationDocumentService>();
        builder.Services.AddScoped<InternalRepository>();
        builder.Services.AddScoped<DocumentCategories>();
        builder.Services.AddScoped<ContractHardDelete>();
        builder.Services.AddScoped<ContractFormatSettings>();
        builder.Services.AddScoped<ContractNumberRules>();
        builder.Services.AddScoped<IInternalRepository>(services => services.GetRequiredService<InternalRepository>());
        builder.Services.AddScoped<InternalDraftService>();
        builder.Services.AddScoped<OnlyOfficeConverter>();
        builder.Services.AddScoped<InternalWordDocument>();
        builder.Services.AddScoped<InternalWordTemplates>();
        builder.Services.AddScoped<InternalApprovalService>();
        builder.Services.AddScoped<ContractProgressService>();
        builder.Services.AddScoped<ContractAfterSigningService>();
        builder.Services.AddScoped<IEmployeeAdmin, EmployeeAdminRepository>();
        builder.Services.AddScoped<EmployeeProfileService>();
        builder.Services.AddSingleton<EmailChangeCodes>();
        builder.Services.AddScoped<CustomerProfileService>();
        builder.Services.AddScoped<ContractManagement.Infrastructure.Email.CustomerWelcomeMailer>();
        builder.Services.AddSingleton<CustomerProfileGuards>();
        builder.Services.AddScoped<ICatalogAdmin, CatalogRepository>();
        builder.Services.AddSingleton<ISupportTicketService, SupportTicketService>();
        builder.Services.AddScoped<IContractReviewRepository, ContractReviewRepository>();
        builder.Services.AddScoped<IInternalSigningService, InternalSigningService>();
        builder.Services.AddScoped<ICustomerSigningService, CustomerSigningService>();
        builder
            .Services.AddOptions<SmsGateOptions>()
            .Bind(builder.Configuration.GetSection(SmsGateOptions.SectionName))
            .Validate(
                o =>
                    !o.Enabled
                    || (
                        !string.IsNullOrWhiteSpace(o.Username)
                        && !string.IsNullOrWhiteSpace(o.Password)
                        && Uri.TryCreate(o.BaseUrl, UriKind.Absolute, out var uri)
                        && uri.Scheme == Uri.UriSchemeHttps
                        && o.SimNumber > 0
                    ),
                "Enabled SMSGate requires credentials, an HTTPS base URL and a positive SIM number."
            )
            .ValidateOnStart();
        builder.Services.AddHttpClient<ISmsGateClient, SmsGateClient>(h => h.Timeout = TimeSpan.FromSeconds(20));
        builder.Services.AddScoped<ICustomerSigningOtpSender, SmsGateSigningOtpSender>();
        builder.Services.AddScoped<IElectronicSigningPdfService, ContractManagement.Infrastructure.Files.ElectronicSigningPdfService>();
        builder.Services.AddScoped<ICustomerPortalRepository, CustomerPortalRepository>();
        builder.Services.AddScoped<SmsCallbackProcessor>();
        builder
            .Services.AddOptions<EsmsOptions>()
            .Bind(builder.Configuration.GetSection("Esms"))
            .Validate(
                o =>
                    !o.Enabled
                    || (
                        !string.IsNullOrWhiteSpace(o.ApiKey)
                        && !string.IsNullOrWhiteSpace(o.SecretKey)
                        && !string.IsNullOrWhiteSpace(o.Brandname)
                        && Uri.TryCreate(o.BaseUrl, UriKind.Absolute, out var uri)
                        && uri.Scheme == Uri.UriSchemeHttps
                    ),
                "Enabled eSMS requires API key, secret, brandname and an HTTPS base URL."
            )
            .ValidateOnStart();
        var dataProtection = builder.Services.AddDataProtection();
        // Keep local internal sessions isolated from legacy keys protected for a different
        // Windows identity. Reusing those keys can make Kestrel abort every session request.
        if (builder.Environment.IsDevelopment() && OperatingSystem.IsWindows())
        {
            var keyDirectory = Path.GetFullPath(
                Path.Combine(builder.Environment.ContentRootPath, "..", "..", ".local", "internal-data-protection-dev")
            );
            Directory.CreateDirectory(keyDirectory);
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));
        }
        builder.Services.AddSingleton<SmsOutboxWriter>();
        if (builder.Configuration.GetValue<bool>("SmsGate:Enabled"))
            builder.Services.AddTransient<ISmsSender, SmsGateSmsSender>();
        else if (builder.Configuration.GetValue<bool>("Esms:Enabled"))
            builder.Services.AddHttpClient<ISmsSender, EsmsSmsSender>(h => h.Timeout = TimeSpan.FromSeconds(30));
        else
            builder.Services.AddSingleton<ISmsSender, FakeSmsSender>();
        builder.Services.AddHostedService<SmsOutboxWorker>();
        builder.Services.AddOptions<SmtpEmailOptions>().Bind(builder.Configuration.GetSection(SmtpEmailOptions.SectionName));
        builder.Services.AddSingleton<IEmailTransport, SmtpEmailTransport>();
        builder.Services.AddScoped<ContractExpiryReminders>();
        builder.Services.AddScoped<PaperReturnReminders>();
        builder.Services.AddScoped<ContractNotificationFeed>();
        builder.Services.AddScoped<CustomerContractMailer>();
        builder.Services.AddHostedService<ContractExpiryReminderWorker>();
        builder.Services.AddScoped<ReviewLinkMailer>();
        builder.Services.AddScoped<ICustomerOtpMail, CustomerOtpMailer>();
        builder.Services.AddScoped<ReviewLinkOtp>();
        builder.Services.AddMemoryCache();
        ScanEndpoints.Register(builder.Services, builder.Configuration);
        OnlyOfficeEndpoints.Register(builder.Services);
        // Contract PDFs, draft Word copies and templates are encrypted at rest (ContractFileCipher); scans have their own keys.
        var templateRoot = InternalTemplateStorage.ResolveRoot(
            builder.Configuration["InternalStorage:Root"],
            builder.Environment.ContentRootPath,
            AppContext.BaseDirectory
        );
        builder.Services.AddSingleton(sp => new ContractFileCipher(
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<ContractManagement.Infrastructure.Persistence.Master.Scans.FileEncryptionOptions>>(),
            sp.GetRequiredService<IHostEnvironment>(),
            sp.GetService<ContractManagement.Infrastructure.Persistence.Master.Scans.IRecoveryPublicKey>()
        ));
        builder.Services.AddSingleton(sp => new InternalTemplateStorage(templateRoot, sp.GetRequiredService<ContractFileCipher>()));
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new StringLongConverter()));
        builder.Services.AddDistributedMemoryCache();
        var secure = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        builder.Services.AddSession(o =>
        {
            o.Cookie.Name = ".ConTrack.Internal";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = secure;
            o.IdleTimeout = TimeSpan.FromHours(8);
        });
        // Customers get their own cookie; a request is served by exactly one of the two sessions, chosen by path.
        var customerSession = new SessionOptions { IdleTimeout = TimeSpan.FromHours(2) };
        customerSession.Cookie.Name = ".ConTrack.Customer";
        customerSession.Cookie.HttpOnly = true;
        customerSession.Cookie.SameSite = SameSiteMode.Strict;
        customerSession.Cookie.SecurePolicy = secure;
        customerSession.Cookie.IsEssential = true;
        builder.Services.AddAntiforgery(o =>
        {
            o.HeaderName = "X-CSRF-TOKEN";
            o.Cookie.Name = ".ConTrack.Internal.Csrf";
            o.Cookie.SameSite = SameSiteMode.Strict;
        });
        // Browsers come through the Next.js server on this machine, so they share one address and one, larger, allowance; the lock
        // per account stops password guessing. Next.js passes on whatever X-Forwarded-For a browser claims, so it is not believed here:
        // only behind a proxy that overwrites it (nginx) set ASPNETCORE_FORWARDEDHEADERS_ENABLED=true, and each address counts on its own.
        static int Allowance(HttpContext context, int direct) =>
            context.Connection.RemoteIpAddress is { } ip && System.Net.IPAddress.IsLoopback(ip) ? 60 : direct;
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = 429;
            o.AddPolicy("internal-login", context =>
                RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "local", _ =>
                    new()
                    {
                        PermitLimit = Allowance(context, 15),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }
                )
            );
            o.AddPolicy("customer-login", context =>
                RateLimitPartition.GetFixedWindowLimiter("customer:" + (context.Connection.RemoteIpAddress?.ToString() ?? "local"), _ =>
                    new()
                    {
                        PermitLimit = Allowance(context, 10),
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }
                )
            );
        });
        // Program.cs returns into this host before its Swagger registration, so Internal mode registers its own.
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(o =>
        {
            o.CustomSchemaIds(t => t.FullName!.Replace('+', '.'));
            o.AddSecurityDefinition(
                "csrf",
                new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey,
                    In = ParameterLocation.Header,
                    Name = "X-CSRF-TOKEN",
                    Description =
                        "Gọi GET /api/internal/auth/csrf (hoặc /api/customer/auth/csrf), dán giá trị token vào đây. Session nằm trong cookie của trình duyệt.",
                }
            );
            o.AddSecurityRequirement(doc => new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("csrf", doc)] = [] });
        });
        return customerSession;
    }

    private static void UsePipeline(WebApplication app, SessionOptions customerSession)
    {
        // Messages written for people come from this solution; a framework exception's text stays in the log.
        string Shown(Exception e, string fallback)
        {
            if (e.Source?.StartsWith("ContractManagement", StringComparison.Ordinal) == true)
                return e.Message;
            app.Logger.LogWarning(e, "Request refused by the framework");
            return fallback;
        }
        app.Use(
            async (context, next) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers.XContentTypeOptions = "nosniff";
                try
                {
                    await next(context);
                }
                catch (ContractManagement.Domain.Internal.DraftValidationException e)
                {
                    context.Response.StatusCode = 422;
                    await context.Response.WriteAsJsonAsync(
                        new
                        {
                            message = e.Message,
                            code = "draft_validation",
                            issues = e.Issues,
                        }
                    );
                }
                catch (InternalAppException e)
                {
                    context.Response.StatusCode = e.Status;
                    await context.Response.WriteAsJsonAsync(new { message = e.Message, code = e.Code });
                }
                catch (ArgumentException e)
                {
                    context.Response.StatusCode = 400;
                    await context.Response.WriteAsJsonAsync(
                        new { message = Shown(e, "Dữ liệu gửi lên không hợp lệ. Kiểm tra rồi thử lại.") }
                    );
                }
                catch (KeyNotFoundException e)
                {
                    context.Response.StatusCode = 404;
                    await context.Response.WriteAsJsonAsync(new { message = Shown(e, "Không tìm thấy dữ liệu yêu cầu.") });
                }
                catch (InvalidOperationException e)
                {
                    context.Response.StatusCode = 409;
                    await context.Response.WriteAsJsonAsync(
                        new { message = Shown(e, "Không thực hiện được yêu cầu. Tải lại trang và thử lại.") }
                    );
                }
                catch (BadHttpRequestException e)
                {
                    app.Logger.LogWarning(e, "Bad HTTP request: {Message}", e.Message);
                    context.Response.StatusCode = e.StatusCode;
                    await context.Response.WriteAsJsonAsync(
                        new
                        {
                            message = e.StatusCode == 413 ? "Tệp gửi lên quá lớn." : "Dữ liệu gửi lên không hợp lệ. Kiểm tra rồi thử lại.",
                        }
                    );
                }
                catch (AntiforgeryValidationException)
                {
                    context.Response.StatusCode = 400;
                    await context.Response.WriteAsJsonAsync(new { message = "Phiên bảo vệ đã hết hạn. Tải lại trang và thử lại." });
                }
                catch (DbUpdateException e)
                {
                    app.Logger.LogWarning(e, "Internal database write failed");
                    context.Response.StatusCode = 409;
                    await context.Response.WriteAsJsonAsync(new { message = "Dữ liệu trùng hoặc đã thay đổi. Kiểm tra rồi thử lại." });
                }
                catch (Exception e) when (!context.RequestAborted.IsCancellationRequested)
                {
                    app.Logger.LogError(e, "Internal request failed: {Method} {Path}", context.Request.Method, context.Request.Path);
                    context.Response.StatusCode = 500;
                    var message = HttpMethods.IsGet(context.Request.Method)
                        ? "Không thể tải dữ liệu yêu cầu. Vui lòng thử lại."
                        : "Không thể xác nhận kết quả lưu. Hãy kiểm tra hồ sơ trước khi gửi lại.";
                    await context.Response.WriteAsJsonAsync(new { message });
                }
            }
        );
        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }
        static bool IsCustomer(HttpContext c) => c.Request.Path.StartsWithSegments("/api/customer");
        app.UseWhen(IsCustomer, b => b.UseSession(customerSession));
        app.UseWhen(c => !IsCustomer(c), b => b.UseSession());
        app.Use(
            async (context, next) =>
            {
                await SessionSignIn.EndIfPasswordChanged(context);
                await next(context);
            }
        );
        app.UseRateLimiter();
    }

    private static void MapHealth(WebApplication app)
    {
        app.MapGet("/health/onlyoffice", async (IConfiguration settings, IHttpClientFactory http, CancellationToken ct) =>
        {
            try
            {
                if (
                    (
                        await http.CreateClient(OnlyOfficeConverter.Client)
                            .GetStringAsync(OnlyOfficeConverter.ServerUrl(settings) + "/healthcheck", ct)
                    ).Trim() == "true"
                )
                    return Results.Ok(new { status = "Ready" });
            }
            catch (Exception e) when (e is HttpRequestException or InternalAppException) { }
            return Results.Json(new { status = "Unavailable" }, statusCode: 503);
        });
        app.MapGet("/health/master", async (MasterDbContext db, CancellationToken ct) =>
        {
            await db.ContractDocuments.AsNoTracking().Take(1).ToListAsync(ct);
            await db.Employees.AsNoTracking().Take(1).ToListAsync(ct);
            return Results.Ok(new { status = "Ready", mode = "Internal" });
        });
    }

    // Screen groups: any one permission opens the group; writes inside may require more (checked per endpoint).
    private static RouteGroupBuilder Screen(RouteGroupBuilder api, string prefix, string denied, params string[] permissions) =>
        api.MapGroup(prefix)
            .AddEndpointFilter(
                async (invocation, next) =>
                {
                    var c = invocation.HttpContext;
                    var user = await User(c, c.RequestServices.GetRequiredService<IInternalRepository>(), c.RequestAborted);
                    RequirePasswordChanged(user);
                    if (!permissions.Any(user.Permissions.Contains) && !user.IsManager && user.Username != "sysadmin")
                        throw new InternalAppException(403, denied);
                    c.Items[UserKey] = user;
                    if (!HttpMethods.IsGet(c.Request.Method))
                        await c.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(c);
                    return await next(invocation);
                }
            );

    private static RouteGroupBuilder PermissionGroup(
        RouteGroupBuilder api,
        string prefix,
        Func<InternalUser, bool> allowed,
        string denied
    ) =>
        api.MapGroup(prefix)
            .AddEndpointFilter(
                async (invocation, next) =>
                {
                    var c = invocation.HttpContext;
                    var user = await User(c, c.RequestServices.GetRequiredService<IInternalRepository>(), c.RequestAborted);
                    RequirePasswordChanged(user);
                    if (!allowed(user))
                        throw new InternalAppException(403, denied);
                    c.Items[UserKey] = user;
                    if (!HttpMethods.IsGet(c.Request.Method))
                        await c.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(c);
                    return await next(invocation);
                }
            );

    private static InternalUser Current(HttpContext c) => (InternalUser)c.Items[UserKey]!;

    private static (int Id, string Name) TicketActor(HttpContext c)
    {
        var user = Current(c);
        return (CustomerPortalEndpoints.TicketId(user.Id), user.Name);
    }

    /// <summary>Assigning, closing, replying to the customer and changing status are the department head's (main's workflow; the service relies on the UI for assign).</summary>
    private static (int Id, string Name) TicketManager(HttpContext c) =>
        (
            Current(c).Permissions.Contains("ticket.manage.all")
            || Current(c).Permissions.Contains("ticket.oversee")
            || Current(c).IsManager
            || Current(c).Username == "sysadmin"
        )
            ? TicketActor(c)
            : throw new InternalAppException(403, "Chỉ trưởng phòng được phân công, trao đổi với khách hoặc đóng yêu cầu hỗ trợ.");

    private static IResult Found<T>(T? value)
        where T : class => value is null ? throw new InternalAppException(404, "Không tìm thấy yêu cầu hỗ trợ.") : Results.Ok(value);

    private static InternalUser RequireProductManage(HttpContext c) =>
        Current(c) is var user && user.Permissions.Contains(CatalogRules.ProductManage)
            ? user
            : throw new InternalAppException(403, "Chỉ quản lý kinh doanh được thêm hoặc sửa sản phẩm.");

    private static void RequirePasswordChanged(InternalUser user)
    {
        if (user.MustChangePassword)
            throw new InternalAppException(403, "Bạn cần đổi mật khẩu tạm trước khi tiếp tục.", "PASSWORD_CHANGE_REQUIRED");
    }

    private static async Task<InternalUser> User(HttpContext context, IInternalRepository repository, CancellationToken ct)
    {
        if (!long.TryParse(context.Session.GetString(UserKey), out var id))
            throw new InternalAppException(401, "Vui lòng đăng nhập.");
        return await repository.GetUser(id, ct) ?? throw new InternalAppException(401, "Phiên đăng nhập hết hạn hoặc tài khoản đã khóa.");
    }

    private const int MaxLoginFailures = 5;

    private static string LoginFailureKey(long? employeeId, string username) =>
        "employee-login:" + (employeeId?.ToString() ?? "?" + username.ToUpperInvariant());

    public sealed record LoginInput(string Username, string Password);

    public sealed record CustomerOwnerInput(long? OwnerId);

    public sealed record CustomerOwnerOption(long Id, string Name);

    private static bool AllCustomers(InternalUser user) => user.Permissions.Contains(CatalogRules.CustomerManageAll);

    private static bool DraftSeesAllCustomers(InternalUser user) => AllCustomers(user) || user.CanManageAll;

    /// <summary>404 rather than 403, so a sale cannot learn that a customer of someone else exists.</summary>
    private static async Task RequireCustomer(MasterDbContext db, InternalUser user, long customerId, bool all, CancellationToken ct)
    {
        if (!await db.Customers.AnyAsync(x => x.CustomerId == customerId && (all || x.CustomerOwnerEmployeeId == user.Id), ct))
            throw new InternalAppException(404, "Không tìm thấy khách hàng.");
    }

    /// <summary>Active employees whose role lets them create and look after customers (customer.manage).</summary>
    private static Task<List<CustomerOwnerOption>> CustomerOwners(MasterDbContext db, CancellationToken ct) =>
        (
            from e in db.Employees
            where
                e.EmployeeStatus == "ACTIVE"
                && (
                    from er in db.EmployeeRoles
                    join rp in db.SystemRolePermissions on er.SystemRoleId equals rp.SystemRoleId
                    join p in db.SystemPermissions on rp.SystemPermissionId equals p.SystemPermissionId
                    where er.EmployeeId == e.EmployeeId && p.SystemPermissionCode == CatalogRules.CustomerManage
                    select er
                ).Any()
            orderby e.EmployeeDisplayName
            select new CustomerOwnerOption(e.EmployeeId, e.EmployeeDisplayName)
        ).ToListAsync(ct);

    public sealed record EmailCodeInput(string? Password, string? NewEmail);

    public sealed record EmailConfirmInput(string? Code);
}

public sealed class StringLongConverter : JsonConverter<long>
{
    public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.Number => reader.GetInt64(),
            JsonTokenType.String when long.TryParse(reader.GetString(), out var value) => value,
            _ => throw new JsonException("IDs must be numeric values or numeric strings."),
        };

    public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
