using System.Security.Cryptography;
using System.Text;
using ContractManagement.Infrastructure.Persistence.Master;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.API.Internal;

/// <summary>
/// Puts the signed-in person in the session together with a stamp of their password hash. A changed or reset password
/// changes the stamp, so every other session of that account (a stolen one too) ends at its next request.
/// </summary>
internal static class SessionSignIn
{
    private const string StampKey = "Session.PasswordStamp.v1";

    public static async Task Employee(HttpContext context, long id, CancellationToken ct)
    {
        var stamp = await EmployeeStamp(context, id, ct);
        context.Session.Clear();
        context.Session.SetString(InternalHost.UserKey, id.ToString());
        context.Session.SetString(StampKey, stamp);
    }

    public static async Task Customer(HttpContext context, long id, CancellationToken ct)
    {
        var stamp = await CustomerStamp(context, id, ct);
        context.Session.Clear();
        context.Session.SetString(CustomerPortalEndpoints.CustomerKey, id.ToString());
        context.Session.SetString(StampKey, stamp);
    }

    /// <summary>A session from an emailed link: it opens one contract and lives as long as the link, whatever the password.</summary>
    public static void CustomerLink(HttpContext context, long id, long reviewId)
    {
        context.Session.Clear();
        context.Session.SetString(CustomerPortalEndpoints.CustomerKey, id.ToString());
        context.Session.SetString(CustomerPortalEndpoints.LinkReviewKey, reviewId.ToString());
    }

    /// <summary>Ends the session when the account's password is no longer the one it was opened with.</summary>
    public static async Task EndIfPasswordChanged(HttpContext context)
    {
        var session = context.Session;
        string current;
        if (long.TryParse(session.GetString(InternalHost.UserKey), out var employee))
            current = await EmployeeStamp(context, employee, context.RequestAborted);
        else if (
            session.GetString(CustomerPortalEndpoints.LinkReviewKey) is null
            && long.TryParse(session.GetString(CustomerPortalEndpoints.CustomerKey), out var customer)
        )
            current = await CustomerStamp(context, customer, context.RequestAborted);
        else
            return;
        if (session.GetString(StampKey) != current)
            session.Clear();
    }

    private static async Task<string> EmployeeStamp(HttpContext context, long id, CancellationToken ct) =>
        Stamp(await Db(context).Employees.Where(e => e.EmployeeId == id).Select(e => e.EmployeePasswordHash).SingleOrDefaultAsync(ct));

    private static async Task<string> CustomerStamp(HttpContext context, long id, CancellationToken ct) =>
        Stamp(await Db(context).Customers.Where(c => c.CustomerId == id).Select(c => c.CustomerPasswordHash).SingleOrDefaultAsync(ct));

    private static MasterDbContext Db(HttpContext context) => context.RequestServices.GetRequiredService<MasterDbContext>();

    private static string Stamp(string? passwordHash) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash ?? "")));
}
