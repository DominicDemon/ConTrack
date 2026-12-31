using System.Text.Json;
using ContractManagement.API.Domains.Email;
using ContractManagement.Application.Common.Files;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domains.Services.File;
using ContractManagement.Infrastructure.Persistence.Master;
using ContractManagement.Infrastructure.Persistence.Master.Scans;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ContractManagement.API.Domains.Support;

/// <summary>Who may see or handle a ticket: roles, departments and heads.</summary>
public sealed partial class SupportTicketService
{
    /// <summary>What an employee may do with tickets. A database error is not caught: a guessed role would hide tickets or refuse their own.</summary>
    public async Task<(string Role, int? DepartmentId, string? DepartmentName)> ResolveEmployeeRoleInfoAsync(
        int employeeId,
        CancellationToken ct = default
    )
    {
        if (employeeId <= 0)
            return ("SYSADMIN", null, null);

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterDbContext>();
        var emp = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.EmployeeId == employeeId, ct);
        if (emp == null)
            return ("SYSADMIN", null, null);

        var (role, deptId) = ClassifyEmployee(emp, await LoadEmployeeDepartmentMapAsync(db, ct));
        return (role, deptId, deptId.HasValue ? GetDepartmentDisplayName(deptId.Value, null) : null);
    }

    /// <summary>Ban Giám Đốc: a department head's rights on the tickets of every department. Customers never address a ticket to them.</summary>
    private const string DirectorRole = "DIRECTOR";

    private static bool IsHeadOrDirector(string role) => role is "DEPARTMENT_HEAD" or DirectorRole;

    private static string ActorTitle(string role) => role == DirectorRole ? "Giám đốc" : "Trưởng phòng";

    private static bool CanEmployeeViewTicket(SupportTicketDto t, int employeeId, string role, int? employeeDeptId)
    {
        if (employeeId <= 0)
        {
            return false;
        }

        if (role == DirectorRole)
            return true;

        // Chỉ nhân sự thuộc 2 phòng ban tiếp nhận (2: Kỹ thuật, 5: Hành chính) mới được xem và xử lý ticket
        if (!employeeDeptId.HasValue || (employeeDeptId.Value != 2 && employeeDeptId.Value != 5))
        {
            return false;
        }

        if (role == "SYSADMIN")
        {
            return false;
        }

        if (role == "DEPARTMENT_HEAD")
        {
            var ticketDeptId = t.DepartmentId ?? ResolveDepartmentIdFromInput(null, t.Department);
            if (employeeDeptId.HasValue && ticketDeptId == employeeDeptId.Value)
                return true;
            if (t.DepartmentHeadEmployeeId == employeeId)
                return true;
            if (t.AssignedEmployeeId == employeeId || t.AssignedEmployeeIds.Contains(employeeId))
                return true;
            return false;
        }

        if (role == "STAFF")
        {
            if (t.AssignedEmployeeId == employeeId || t.AssignedEmployeeIds.Contains(employeeId))
                return true;
            // Somebody taken off the ticket still reads its history, unless it went to another department.
            var inDepartment = (t.DepartmentId ?? ResolveDepartmentIdFromInput(null, t.Department)) == employeeDeptId.Value;
            return t.Assignments.Any(a =>
                a.EmployeeId == employeeId
                && (inDepartment || a.UnassignedAt == null)
                && string.Equals(a.AssignmentRole, "ASSIGNEE", StringComparison.OrdinalIgnoreCase)
            );
        }

        return false;
    }

    private static bool BelongsToCustomerTenant(SupportTicketDto t, int tenantId, string tenantCode, int customerId)
    {
        // Khách hàng nào gửi yêu cầu thì CHỈ xem được yêu cầu do chính khách hàng đó gửi
        if (customerId > 0)
        {
            return t.CustomerId == customerId;
        }
        if (tenantId > 0 && t.TenantId == tenantId)
        {
            return true;
        }
        if (!string.IsNullOrWhiteSpace(tenantCode) && string.Equals(t.TenantCode, tenantCode, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return false;
    }

    private static async Task<Dictionary<int, (int DepartmentId, bool IsHead)>> LoadEmployeeDepartmentMapAsync(
        MasterDbContext db,
        CancellationToken ct
    )
    {
        var rows = await db
            .EmployeeDepartments.AsNoTracking()
            .Join(
                db.Departments.AsNoTracking(),
                ed => ed.DepartmentId,
                d => d.DepartmentId,
                (ed, d) =>
                    new
                    {
                        ed.EmployeeId,
                        ed.DepartmentId,
                        IsHead = d.DepartmentManagerEmployeeId == ed.EmployeeId,
                    }
            )
            .ToListAsync(ct);
        var map = new Dictionary<int, (int DepartmentId, bool IsHead)>();
        foreach (var row in rows)
            map[(int)row.EmployeeId] = ((int)row.DepartmentId, row.IsHead);
        return map;
    }

    private static async Task<Employee?> FindDepartmentHeadAsync(MasterDbContext db, int departmentId, CancellationToken ct)
    {
        var dept = await db.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.DepartmentId == departmentId, ct);

        if (dept?.DepartmentManagerEmployeeId.HasValue == true)
        {
            var manager = await db
                .Employees.AsNoTracking()
                .FirstOrDefaultAsync(e => e.EmployeeId == dept.DepartmentManagerEmployeeId.Value && e.EmployeeStatus == "ACTIVE", ct);
            if (manager != null)
            {
                return manager;
            }
        }

        var allEmps = await db.Employees.AsNoTracking().Where(e => e.EmployeeStatus == "ACTIVE").OrderBy(e => e.EmployeeId).ToListAsync(ct);

        var empDeptMap = await LoadEmployeeDepartmentMapAsync(db, ct);

        foreach (var emp in allEmps)
        {
            var (role, deptId) = ClassifyEmployee(emp, empDeptMap);
            if (role == "DEPARTMENT_HEAD" && deptId == departmentId)
            {
                return emp;
            }
        }

        return null;
    }

    private static int ResolveDepartmentIdFromInput(int? departmentId, string? departmentText)
    {
        if (departmentId.HasValue && (departmentId.Value == 2 || departmentId.Value == 5))
        {
            return departmentId.Value;
        }

        var d = (departmentText ?? string.Empty).Trim().ToUpperInvariant();
        // There is no accounting department any more: questions about invoices and payments go to Hành chính.
        if (d.Contains("KẾ TOÁN") || d.Contains("TÀI CHÍNH") || d.Contains("ACCOUNT"))
            return 5;
        if (d.Contains("GÓP Ý") || d.Contains("PHÁP CHẾ") || d.Contains("HÀNH CHÍNH") || d.Contains("LEGAL"))
            return 5;
        return 2; // Mặc định: Phòng Kỹ Thuật & Hỗ Trợ (2)
    }

    private static string GetDepartmentDisplayName(int departmentId, string? fallback)
    {
        return departmentId switch
        {
            2 => "Phòng Kỹ Thuật & Hỗ Trợ",
            3 => "Phòng Kinh Doanh",
            5 => "Phòng Hành Chính - Pháp Chế",
            _ => !string.IsNullOrWhiteSpace(fallback) ? fallback : "Phòng Kỹ Thuật & Hỗ Trợ",
        };
    }

    private static (string Role, int? DepartmentId) ClassifyEmployee(
        Employee emp,
        Dictionary<int, (int DepartmentId, bool IsHead)> empDeptMap
    )
    {
        if (emp.EmployeeCode == "ADM-SYSADMIN" || emp.EmployeeUsername == "sysadmin")
        {
            return (DirectorRole, null);
        }

        // Chưa xếp phòng ban: không thuộc phòng nào, chỉ thấy ticket được giao đích danh.
        if (!empDeptMap.TryGetValue((int)emp.EmployeeId, out var membership))
        {
            var fallbackIsHead = emp.EmployeeUsername.StartsWith("head.");
            return (fallbackIsHead ? "DEPARTMENT_HEAD" : "STAFF", null);
        }

        // Ban Giám Đốc (phòng 1)
        if (membership.DepartmentId == 1)
        {
            return (DirectorRole, null);
        }

        var isHead = membership.IsHead;
        return (isHead ? "DEPARTMENT_HEAD" : "STAFF", membership.DepartmentId);
    }
}
