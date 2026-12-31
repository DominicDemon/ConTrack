using ContractManagement.Application.Common.Paging;
using ContractManagement.Domain.Internal;

namespace ContractManagement.Application.Features.Internal;

public sealed record CustomerRow(
    long Id,
    string Name,
    string Phone,
    string? Email,
    string? Address,
    string? TaxIdentifier,
    bool Active,
    int BusinessCount,
    DateTime CreatedAt,
    DateTime? LastLoginAt,
    long? OwnerId = null,
    string? OwnerName = null,
    string? PartyType = null,
    string? GroupName = null,
    string? ContactTitle = null,
    PersonHolder? Holder = null
);

/// <param name="Status">ACTIVE or LOCKED.</param>
/// <param name="Kind">PERSON, BUSINESS or GROUP.</param>
/// <param name="OwnerId">The employee looking after them, or NONE for nobody.</param>
public sealed record CustomerListQuery(
    string? Search = null,
    string? Status = null,
    string? Kind = null,
    string? OwnerId = null,
    int Page = 1,
    string? Sort = null,
    bool Desc = false
) : ListQuery(Search, Page, Sort, Desc);

/// <summary>Who a person customer's contracts name as Bên A, apart from the account (the contact person). Address and tax code stay on the customer.</summary>
public sealed record PersonHolder(string? Name, string? Phone, string? Email, string? BankAccountNumber, string? BankName);

/// <summary>The account is the contact person; PartyType PERSON, BUSINESS or GROUP (tổng công ty, which needs GroupName). Null keeps the stored type.</summary>
public sealed record CustomerUpdateInput(
    string? Name,
    string? Phone,
    string? Email,
    string? Address,
    string? TaxIdentifier,
    string? PartyType = null,
    string? GroupName = null,
    string? ContactTitle = null,
    PersonHolder? Holder = null
);

public sealed record ActiveInput(bool Active);

public sealed record ProductRow(
    long Id,
    string? Code,
    string Name,
    string? Unit,
    int? CategoryId,
    string? CategoryName,
    decimal? Price,
    string? Description
);

public sealed record ProductInput(string? Code, string? Name, string? Unit, int? CategoryId, decimal? Price, string? Description);

public sealed record CategoryOption(int Id, string Name);

public sealed record ServiceRow(long Id, string Name, string? Unit, decimal? Price, string? TypeName, bool Active);

public sealed record DepartmentRow(
    long Id,
    string Code,
    string Name,
    string? Description,
    string Status,
    string? ManagerName,
    int MemberCount,
    string? StaffRoleName,
    string ManagerRoleName
);

public sealed record DepartmentInput(string? Name, string? Description);

/// <summary>Khách hàng, Sản phẩm và dịch vụ, Phòng ban on MASTER. Each endpoint group checks its own permission.</summary>
public interface ICatalogAdmin
{
    /// <param name="owner">Only the customers this employee looks after; null for every customer.</param>
    Task<ListPage<CustomerRow>> Customers(CustomerListQuery query, long? owner, CancellationToken ct);
    Task<CustomerRow> UpdateCustomer(long id, CustomerUpdateInput input, InternalUser actor, CancellationToken ct);
    Task<CustomerRow> SetCustomerStatus(long id, ActiveInput input, InternalUser actor, CancellationToken ct);
    Task<CustomerRow> SetCustomerOwner(long id, long? ownerId, InternalUser actor, CancellationToken ct);
    Task<CustomerRow> CustomerRow(long id, CancellationToken ct);
    Task<List<ProductRow>> Products(string? search, CancellationToken ct);
    Task<List<CategoryOption>> Categories(CancellationToken ct);
    Task<List<ServiceRow>> Services(CancellationToken ct);
    Task<ProductRow> SaveProduct(long? id, ProductInput input, InternalUser actor, CancellationToken ct);
    Task<List<DepartmentRow>> Departments(CancellationToken ct);
    Task<DepartmentRow> UpdateDepartment(long id, DepartmentInput input, InternalUser actor, CancellationToken ct);
}

public static class CatalogRules
{
    /// <summary>customer.manage: create customers and manage one's own; customer.manage.all: every customer and who looks after it.</summary>
    public const string CustomerManageAll = "customer.manage.all";
    public const string CustomerManage = "customer.manage",
        ProductRead = "product.read",
        ProductManage = "product.manage",
        DepartmentManage = "department.manage";

    /// <returns>Trimmed text, null when blank; throws when longer than <paramref name="max"/>.</returns>
    public static string? Optional(string? value, int max, string label)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;
        return text.Length <= max ? text : throw new ArgumentException($"{label} tối đa {max} ký tự.");
    }

    public static string Required(string? value, int max, string label) =>
        Optional(value, max, label) ?? throw new ArgumentException($"{label} bắt buộc.");

    public static CustomerUpdateInput Customer(CustomerUpdateInput input)
    {
        var phone = PhoneNumber.Normalize(input.Phone) ?? throw new ArgumentException("Số điện thoại Việt Nam không hợp lệ.");
        var email = Optional(input.Email, 255, "Email")?.ToLowerInvariant();
        if (email is not null && !System.Net.Mail.MailAddress.TryCreate(email, out _))
            throw new ArgumentException("Email không hợp lệ.");
        var tax = Optional(input.TaxIdentifier, 20, "Mã số thuế cá nhân");
        if (tax is not null && !tax.All(char.IsLetterOrDigit))
            throw new ArgumentException("Mã số thuế chỉ gồm chữ và số.");
        var type = Optional(input.PartyType, 20, "Loại khách hàng")?.ToUpperInvariant();
        if (type is not (null or "PERSON" or "BUSINESS" or "GROUP"))
            throw new ArgumentException("Loại khách hàng là Cá nhân, Doanh nghiệp hoặc Tổng công ty.");
        var group = Optional(input.GroupName, 500, "Tên tổng công ty");
        if (type == "GROUP" && group is null)
            throw new ArgumentException("Nhập tên tổng công ty.");
        return new(
            Required(input.Name, 200, "Tên khách hàng"),
            phone,
            email,
            Optional(input.Address, 1000, "Địa chỉ"),
            tax,
            type,
            type == "GROUP" ? group : null,
            Optional(input.ContactTitle, 200, "Chức vụ người liên hệ"),
            type == "PERSON" ? Holder(input.Holder) : null
        );
    }

    /// <summary>A person customer's Bên A, apart from the contact person. Empty = the contact person is also the holder.</summary>
    public static PersonHolder? Holder(PersonHolder? input)
    {
        if (input is null)
            return null;
        var holderPhone = Optional(input.Phone, 20, "Điện thoại người đứng tên");
        if (holderPhone is not null)
            holderPhone = PhoneNumber.Normalize(holderPhone) ?? throw new ArgumentException("Điện thoại người đứng tên không hợp lệ.");
        var holderEmail = Optional(input.Email, 255, "Email người đứng tên")?.ToLowerInvariant();
        if (holderEmail is not null && !System.Net.Mail.MailAddress.TryCreate(holderEmail, out _))
            throw new ArgumentException("Email người đứng tên không hợp lệ.");
        return new(
            Optional(input.Name, 200, "Họ tên người đứng tên"),
            holderPhone,
            holderEmail,
            Optional(input.BankAccountNumber, 50, "Tài khoản số"),
            Optional(input.BankName, 500, "Ngân hàng")
        );
    }

    public static ProductInput Product(ProductInput input)
    {
        if (input.Price is < 0 or > 1_000_000_000_000m)
            throw new ArgumentException("Giá phải từ 0 đến 1.000 tỷ.");
        var code = Optional(input.Code, 20, "Mã sản phẩm")?.ToUpperInvariant();
        return new(
            code,
            Required(input.Name, 500, "Tên sản phẩm"),
            Optional(input.Unit, 100, "Đơn vị tính"),
            input.CategoryId,
            input.Price,
            Optional(input.Description, 2000, "Mô tả")
        );
    }

    public static DepartmentInput Department(DepartmentInput input) =>
        new(Required(input.Name, 500, "Tên phòng ban"), Optional(input.Description, 2000, "Mô tả"));
}
