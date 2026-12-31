using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal;
using Microsoft.EntityFrameworkCore;

namespace ContractManagement.Infrastructure.Persistence.Master;

public sealed class QuotationDocumentService(MasterDbContext db, InternalTemplateStorage storage)
{
    public const string Kind = "QUOTATION_XLSX";
    public const string WordKind = "QUOTATION_DOCX";
    public const int DocumentType = 99;
    public const string XlsxMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string DocxMime = InternalWordDocument.Mime;
    private const int MaxBytes = 20 * 1024 * 1024;
    private const string UploadTemplateCode = "QUOTE_XLSX_UPLOAD";

    public sealed record CreateInput(string? FileName, string? Base64, long? CustomerId, string? Title);

    public sealed record CustomerInput(long? CustomerId);

    public sealed record Row(
        long Id,
        string Number,
        string Title,
        long? CustomerId,
        string? CustomerName,
        string Status,
        long VersionNo,
        string FileName,
        DateTime UpdatedAt,
        long? ReviewId,
        string? ReviewStatus
    );

    public sealed record EditorFile(string FileName, string Base64);

    public async Task<List<Row>> List(InternalUser actor, CancellationToken ct)
    {
        var docs = await (
            from document in db.ContractDocuments.AsNoTracking()
            join value in db.ContractDynamicValues.AsNoTracking()
                on new { document.ContractDocumentId, VersionId = document.ContractDocumentCurrentVersionId!.Value } equals new
                {
                    value.ContractDocumentId,
                    VersionId = value.ContractVersionId,
                }
            join version in db.ContractVersions.AsNoTracking() on document.ContractDocumentCurrentVersionId equals version.ContractVersionId
            join customer in db.Customers.AsNoTracking() on document.CustomerId equals (long?)customer.CustomerId into customers
            from customer in customers.DefaultIfEmpty()
            where
                document.TenantId == null
                && document.ContractDocumentType == DocumentType
                && value.FieldKey == InternalRepository.SnapshotKey
                && (value.FieldValue.Contains(Kind) || value.FieldValue.Contains(WordKind))
                && (
                    actor.CanManageAll
                    || actor.Username == "sysadmin"
                    || document.CustomerId == null && document.EmployeeId == actor.Id
                    || customer != null && customer.CustomerOwnerEmployeeId == actor.Id
                )
            select new
            {
                Document = document,
                Version = version,
                Customer = customer,
                Snapshot = value.FieldValue,
            }
        ).ToListAsync(ct);

        var ids = docs.Select(x => x.Document.ContractDocumentId).ToArray();
        var latestReviews = await db
            .ContractReviewRequests.AsNoTracking()
            .Where(x => ids.Contains(x.ContractDocumentId))
            .GroupBy(x => x.ContractDocumentId)
            .Select(group => new
            {
                DocumentId = group.Key,
                ReviewId = group
                    .OrderByDescending(review => review.ContractReviewRequestId)
                    .Select(review => (long?)review.ContractReviewRequestId)
                    .FirstOrDefault(),
                Status = group
                    .OrderByDescending(review => review.ContractReviewRequestId)
                    .Select(review => review.ContractReviewRequestStatus)
                    .FirstOrDefault(),
            })
            .ToDictionaryAsync(x => x.DocumentId, ct);
        var versionIds = docs.Select(x => x.Version.ContractVersionId).ToArray();
        var files = await db
            .FileStorages.AsNoTracking()
            .Where(file =>
                file.FileStorageObjecttype == "CONTRACT_VERSION"
                && file.FileStorageObjectid != null
                && versionIds.Contains(file.FileStorageObjectid.Value)
            )
            .ToListAsync(ct);

        return docs.Select(row =>
            {
                latestReviews.TryGetValue(row.Document.ContractDocumentId, out var review);
                var file = files
                    .Where(x => x.FileStorageObjectid == row.Version.ContractVersionId)
                    .OrderByDescending(x => x.FileStorageFileid)
                    .FirstOrDefault();
                var content = JsonSerializer.Deserialize<DraftContent>(row.Snapshot, InternalRepository.Json)!;
                if (!IsQuotationKind(content.DocumentKind))
                    throw new InternalAppException(409, "Không đọc được định dạng báo giá.");
                var fileName = file?.FileStorageFilename ?? content.Name + (content.DocumentKind == WordKind ? ".docx" : ".xlsx");
                return new Row(
                    row.Document.ContractDocumentId,
                    row.Document.ContractDocumentCode ?? "",
                    row.Document.ContractDocumentName,
                    row.Customer?.CustomerId,
                    row.Customer?.CustomerDisplayName,
                    review?.Status ?? (row.Document.ContractDocumentStatus == 0 ? "Draft" : "Sent"),
                    row.Version.ContractVersionVersionNo,
                    fileName,
                    row.Document.UpdatedDate ?? row.Document.CreatedDate,
                    review?.ReviewId,
                    review?.Status
                );
            })
            .OrderByDescending(row => row.UpdatedAt)
            .ToList();
    }

    public async Task<Row> Create(CreateInput input, InternalUser actor, CancellationToken ct)
    {
        EnsureWriter(actor);
        var title = InternalDraftPolicy.Text(input.Title, 300);
        if (title.Length == 0 && !string.IsNullOrWhiteSpace(input.FileName))
            title = Path.GetFileNameWithoutExtension(input.FileName);
        if (title.Length == 0)
            throw new ArgumentException("Nhập tên báo giá hoặc tải lên file có tên hợp lệ.");
        var fileName = SafeFileName(input.FileName, title);
        var bytes = DecodeDocument(input.Base64, fileName);
        var template = await UploadTemplate(actor, ct);
        return await CreateDraft(
            input with
            {
                Title = title,
            },
            template.ContractTemplateId,
            template.ContractTemplateName,
            bytes,
            fileName,
            actor,
            ct
        );
    }

    public async Task<Row> AssignCustomer(long id, CustomerInput input, InternalUser actor, CancellationToken ct)
    {
        EnsureWriter(actor);
        var document = await Owned(id, actor, ct);
        if (
            document.ContractDocumentStatus != ContractDocumentStatus.Draft
            || await db.ContractVersions.AsNoTracking().AnyAsync(x => x.ContractDocumentId == id && x.ContractVersionIslocked, ct)
            || await db.ContractReviewRequests.AsNoTracking().AnyAsync(x => x.ContractDocumentId == id, ct)
        )
            throw new InternalAppException(409, "Chỉ có thể đổi khách hàng khi báo giá còn là bản nháp chưa gửi.");

        if (input.CustomerId is <= 0)
            throw new ArgumentException("Khách hàng không hợp lệ.");
        if (input.CustomerId is long customerId)
        {
            var accessible = await db.Customers.AnyAsync(
                x =>
                    x.CustomerId == customerId
                    && x.CustomerStatus == 1
                    && (actor.CanManageAll || actor.Username == "sysadmin" || x.CustomerOwnerEmployeeId == actor.Id),
                ct
            );
            if (!accessible)
                throw new InternalAppException(404, "Không tìm thấy khách hàng hoặc bạn không có quyền truy cập.");
        }

        var versionId = document.ContractDocumentCurrentVersionId ?? throw new InternalAppException(409, "Báo giá chưa có phiên bản.");
        var snapshot = await db.ContractDynamicValues.SingleAsync(
            x => x.ContractDocumentId == id && x.ContractVersionId == versionId && x.FieldKey == InternalRepository.SnapshotKey,
            ct
        );
        var content = JsonSerializer.Deserialize<DraftContent>(snapshot.FieldValue, InternalRepository.Json)
            ?? throw new InternalAppException(409, "Không đọc được nội dung báo giá.");
        document.CustomerId = input.CustomerId;
        document.UpdatedDate = DateTime.UtcNow;
        content.CustomerId = input.CustomerId ?? 0;
        snapshot.FieldValue = JsonSerializer.Serialize(content, InternalRepository.Json);
        await db.SaveChangesAsync(ct);
        return (await List(actor, ct)).First(row => row.Id == id);
    }

    public async Task<Row> Duplicate(long id, InternalUser actor, CancellationToken ct)
    {
        EnsureWriter(actor);
        var source = await Owned(id, actor, ct);
        var versionId = source.ContractDocumentCurrentVersionId ?? throw new InternalAppException(409, "Hồ sơ chưa có phiên bản.");
        var sourceFile = await ReadVersion(versionId, ct);
        var bytes = Convert.FromBase64String(sourceFile.Base64);
        var template = await UploadTemplate(actor, ct);
        var input = new CreateInput(sourceFile.FileName, null, null, source.ContractDocumentName);
        return await CreateDraft(input, template.ContractTemplateId, template.ContractTemplateName, bytes, sourceFile.FileName, actor, ct);
    }

    private async Task<Row> CreateDraft(
        CreateInput input,
        long templateId,
        string templateName,
        byte[] bytes,
        string fileName,
        InternalUser actor,
        CancellationToken ct
    )
    {
        var customer = input.CustomerId is long customerId
            ? await db.Customers.SingleOrDefaultAsync(
                x =>
                    x.CustomerId == customerId
                    && x.CustomerStatus == 1
                    && (actor.CanManageAll || actor.Username == "sysadmin" || x.CustomerOwnerEmployeeId == actor.Id),
                ct
            ) ?? throw new InternalAppException(404, "Không tìm thấy khách hàng hoặc bạn không có quyền truy cập.")
            : null;
        var title = InternalDraftPolicy.Text(input.Title, 300);
        if (title.Length == 0)
            throw new ArgumentException("Nhập tên báo giá.");
        ValidateDocument(bytes, fileName);

        var now = DateTime.UtcNow;
        var number = "BG-" + now.ToString("yyyyMMddHHmmss") + "-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(3));
        var document = new ContractDocument
        {
            CustomerId = customer?.CustomerId,
            EmployeeId = actor.Id,
            ContractTemplateId = templateId,
            ContractDocumentCode = number,
            ContractDocumentName = title,
            ContractDocumentType = DocumentType,
            ContractDocumentStatus = ContractDocumentStatus.Draft,
            CreatedDate = now,
            UpdatedDate = now,
        };
        db.ContractDocuments.Add(document);
        await db.SaveChangesAsync(ct);

        var version = new ContractVersion
        {
            ContractDocumentId = document.ContractDocumentId,
            ContractTemplateId = templateId,
            ContractVersionVersionNo = 1,
            ContractVersionCurrencycode = "VND",
            ContractVersionChangenote = $"File báo giá {Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant()} ban đầu",
            ContractVersionCreatedDate = now,
        };
        db.ContractVersions.Add(version);
        await db.SaveChangesAsync(ct);
        document.ContractDocumentCurrentVersionId = version.ContractVersionId;
        await SaveQuotationFile(document, version, bytes, SafeFileName(fileName, title), actor.Id, now, ct);

        var content = new DraftContent
        {
            DocumentKind = IsWordFile(fileName) ? WordKind : Kind,
            FormatVersion = 2,
            TemplateId = templateId,
            CustomerId = customer?.CustomerId ?? 0,
            Name = title,
            Fields = [],
            Items = [],
            Terms = [],
            Totals = new(0, 0, 0, 0),
            TemplateSnapshot = new TemplateDefinition(
                templateId,
                templateName,
                Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant(),
                false,
                [],
                [],
                DocumentType: DocumentType
            ),
        };
        db.ContractDynamicValues.Add(
            new ContractDynamicValue
            {
                ContractDocumentId = document.ContractDocumentId,
                ContractVersionId = version.ContractVersionId,
                FieldKey = InternalRepository.SnapshotKey,
                FieldValue = JsonSerializer.Serialize(content, InternalRepository.Json),
            }
        );
        await db.SaveChangesAsync(ct);
        return (await List(actor, ct)).First(row => row.Id == document.ContractDocumentId);
    }

    public async Task<EditorFile> Read(long id, InternalUser actor, CancellationToken ct)
    {
        var document = await Owned(id, actor, ct);
        var versionId = document.ContractDocumentCurrentVersionId ?? throw new InternalAppException(409, "Báo giá chưa có phiên bản.");
        return await ReadVersion(versionId, ct);
    }

    public async Task<Row> Save(long id, EditorFile input, InternalUser actor, CancellationToken ct)
    {
        var document = await Owned(id, actor, ct);
        EnsureWriter(actor);
        var oldVersion = await db.ContractVersions.SingleAsync(x => x.ContractVersionId == document.ContractDocumentCurrentVersionId, ct);
        if (oldVersion.ContractVersionIslocked)
        {
            var latestStatus = await db
                .ContractReviewRequests.AsNoTracking()
                .Where(x => x.ContractDocumentId == id)
                .OrderByDescending(x => x.ContractReviewRequestId)
                .Select(x => x.ContractReviewRequestStatus)
                .FirstOrDefaultAsync(ct);
            if (latestStatus != ContractReviewStatus.ChangesRequested)
                throw new InternalAppException(409, "Phiên bản đang chờ khách hoặc đã được chấp nhận. Bạn chưa thể sửa file.");
        }
        var oldFileName = await db
            .FileStorages.AsNoTracking()
            .Where(x => x.FileStorageObjecttype == "CONTRACT_VERSION" && x.FileStorageObjectid == oldVersion.ContractVersionId)
            .OrderByDescending(x => x.FileStorageFileid)
            .Select(x => x.FileStorageFilename)
            .FirstOrDefaultAsync(ct)
            ?? throw new InternalAppException(404, "Không tìm thấy file báo giá.");
        var fileName = SafeFileName(input.FileName, document.ContractDocumentName, Path.GetExtension(oldFileName));
        if (!Path.GetExtension(fileName).Equals(Path.GetExtension(oldFileName), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Không thể đổi định dạng file khi đang sửa báo giá.");
        var bytes = DecodeDocument(input.Base64, fileName);
        var now = DateTime.UtcNow;
        var version = new ContractVersion
        {
            ContractDocumentId = id,
            ContractTemplateId = oldVersion.ContractTemplateId,
            ContractVersionVersionNo = oldVersion.ContractVersionVersionNo + 1,
            ContractVersionCurrencycode = oldVersion.ContractVersionCurrencycode,
            ContractVersionChangenote = $"Chỉnh sửa từ phiên bản {oldVersion.ContractVersionVersionNo}",
            ContractVersionCreatedDate = now,
        };
        db.ContractVersions.Add(version);
        await db.SaveChangesAsync(ct);
        document.ContractDocumentCurrentVersionId = version.ContractVersionId;
        document.UpdatedDate = now;
        var oldSnapshot = await db
            .ContractDynamicValues.AsNoTracking()
            .SingleAsync(
                x =>
                    x.ContractDocumentId == id
                    && x.ContractVersionId == oldVersion.ContractVersionId
                    && x.FieldKey == InternalRepository.SnapshotKey,
                ct
            );
        db.ContractDynamicValues.Add(
            new ContractDynamicValue
            {
                ContractDocumentId = id,
                ContractVersionId = version.ContractVersionId,
                FieldKey = InternalRepository.SnapshotKey,
                FieldValue = oldSnapshot.FieldValue,
            }
        );
        await SaveQuotationFile(document, version, bytes, fileName, actor.Id, now, ct);
        await db.SaveChangesAsync(ct);
        return (await List(actor, ct)).First(row => row.Id == id);
    }

    public async Task<(long DocumentId, long VersionId, string RowVersion, string VersionRowVersion)> SendState(
        long id,
        InternalUser actor,
        CancellationToken ct
    )
    {
        var document = await Owned(id, actor, ct);
        if (document.CustomerId is null)
            throw new InternalAppException(409, "Chọn khách hàng trước khi gửi báo giá.");
        var version = await db.ContractVersions.SingleAsync(x => x.ContractVersionId == document.ContractDocumentCurrentVersionId, ct);
        return (
            id,
            version.ContractVersionId,
            Convert.ToBase64String(document.RowVersion),
            Convert.ToBase64String(version.ContractVersionRowversion)
        );
    }

    public async Task<(byte[] Bytes, string FileName)> CustomerFile(long reviewId, long customerId, CancellationToken ct)
    {
        var review = await db
            .ContractReviewRequests.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ContractReviewRequestId == reviewId && x.CustomerId == customerId, ct)
            ?? throw new InternalAppException(404, "Không tìm thấy file được chia sẻ.");
        var marker = await db
            .ContractDynamicValues.AsNoTracking()
            .Where(x =>
                x.ContractDocumentId == review.ContractDocumentId
                && x.ContractVersionId == review.ContractVersionId
                && x.FieldKey == InternalRepository.SnapshotKey
            )
            .Select(x => x.FieldValue)
            .SingleOrDefaultAsync(ct);
        var content = marker is null ? null : JsonSerializer.Deserialize<DraftContent>(marker, InternalRepository.Json);
        if (content is null || !IsQuotationKind(content.DocumentKind))
            throw new InternalAppException(404, "Không tìm thấy file báo giá được chia sẻ.");
        var file = await ReadVersion(review.ContractVersionId, ct);
        return (Convert.FromBase64String(file.Base64), file.FileName);
    }

    private async Task<EditorFile> ReadVersion(long versionId, CancellationToken ct)
    {
        var file = await db
            .FileStorages.AsNoTracking()
            .Where(x => x.FileStorageObjecttype == "CONTRACT_VERSION" && x.FileStorageObjectid == versionId)
            .OrderByDescending(x => x.FileStorageFileid)
            .FirstOrDefaultAsync(ct)
            ?? throw new InternalAppException(404, "Không tìm thấy file báo giá.");
        var bytes = await storage.ReadAsync(Path.Combine(storage.Root, file.FileStorageStoragekey), ct);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(file.FileStorageSha256, StringComparison.OrdinalIgnoreCase))
            throw new InternalAppException(409, "File báo giá không khớp checksum.");
        return new(file.FileStorageFilename, Convert.ToBase64String(bytes));
    }

    private async Task SaveQuotationFile(
        ContractDocument document,
        ContractVersion version,
        byte[] bytes,
        string fileName,
        long actor,
        DateTime now,
        CancellationToken ct
    )
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var spreadsheet = extension == ".xlsx";
        var key = Guid.NewGuid().ToString("N") + extension;
        await storage.WriteAsync(Path.Combine(storage.Root, key), bytes, ct);
        var storedFile = new FileStorage
        {
            FileStorageObjecttype = "CONTRACT_VERSION",
            FileStorageObjectid = version.ContractVersionId,
            FileStorageFiletype = spreadsheet ? "XLSX" : "DOCX",
            FileStorageFilename = fileName,
            FileStorageFilepath = key,
            FileStorageStoragekey = key,
            FileStorageContenttype = spreadsheet ? XlsxMime : DocxMime,
            FileStorageFilesize = bytes.Length,
            FileStorageSha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            FileStorageUploadedbyemployeeid = actor,
            FileStorageUploadeddate = now,
        };
        db.FileStorages.Add(storedFile);
        await db.SaveChangesAsync(ct);
        db.ContractDocumentFiles.Add(
            new ContractDocumentFile
            {
                ContractDocumentId = document.ContractDocumentId,
                ContractVersionId = version.ContractVersionId,
                FileStorageFileid = storedFile.FileStorageFileid,
                ContractDocumentFileRole = 1,
                IsPrimary = true,
                CreatedDate = now,
                CreatedEmployeeId = actor,
            }
        );
        await db.SaveChangesAsync(ct);
    }

    private async Task<ContractDocument> Owned(long id, InternalUser actor, CancellationToken ct)
    {
        var document = await db.ContractDocuments.SingleOrDefaultAsync(
            x => x.ContractDocumentId == id && x.TenantId == null && x.ContractDocumentType == DocumentType,
            ct
        ) ?? throw new InternalAppException(404, "Không tìm thấy báo giá.");
        var marker = await db
            .ContractDynamicValues.AsNoTracking()
            .AnyAsync(
                x =>
                    x.ContractDocumentId == id
                    && x.ContractVersionId == document.ContractDocumentCurrentVersionId
                    && x.FieldKey == InternalRepository.SnapshotKey
                    && (x.FieldValue.Contains(Kind) || x.FieldValue.Contains(WordKind)),
                ct
            );
        if (!marker)
            throw new InternalAppException(404, "Không tìm thấy báo giá.");
        if (!actor.CanManageAll && actor.Username != "sysadmin")
        {
            if (document.CustomerId is long customerId)
            {
                var owner = await db
                    .Customers.AsNoTracking()
                    .Where(x => x.CustomerId == customerId)
                    .Select(x => (long?)x.CustomerOwnerEmployeeId)
                    .SingleOrDefaultAsync(ct);
                if (owner != actor.Id)
                    throw new InternalAppException(404, "Không tìm thấy báo giá.");
            }
            else if (document.EmployeeId != actor.Id)
                throw new InternalAppException(404, "Không tìm thấy báo giá.");
        }
        return document;
    }

    private async Task<ContractTemplate> UploadTemplate(InternalUser actor, CancellationToken ct)
    {
        var existing = await db.ContractTemplates.SingleOrDefaultAsync(x => x.ContractTemplateCode == UploadTemplateCode, ct);
        if (existing is not null)
            return existing;

        var categoryExists = await db
            .DocumentCategories.AsNoTracking()
            .AnyAsync(x => x.DocumentCategoryId == DocumentType && x.DocumentCategoryName == "Báo giá Excel nội bộ" && !x.IsActive, ct);
        if (!categoryExists)
            throw new InternalAppException(
                409,
                "Loại văn bản Báo giá nội bộ chưa được cấu hình. Hãy nhờ quản trị cơ sở dữ liệu áp dụng script 027-quotation-draft-customer-optional.sql; không cần tạo bảng mới."
            );

        var template = new ContractTemplate
        {
            ContractTemplateCode = UploadTemplateCode,
            ContractTemplateName = "Báo giá tải lên",
            ContractTemplateDescription = "Mẫu hệ thống liên kết các file báo giá do Sale tải lên.",
            ContractTemplateDocumentType = DocumentType,
            ContractTemplateLanguageMode = 1,
            IsActive = false,
            CreatedEmployeeId = checked((int)actor.Id),
            CreatedDate = DateTime.UtcNow,
        };
        db.ContractTemplates.Add(template);
        try
        {
            await db.SaveChangesAsync(ct);
            return template;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var concurrentlyCreated = await db.ContractTemplates.SingleOrDefaultAsync(
                x => x.ContractTemplateCode == UploadTemplateCode,
                ct
            );
            if (concurrentlyCreated is not null)
                return concurrentlyCreated;
            throw;
        }
    }

    public static bool IsQuotationKind(string? documentKind) => documentKind is Kind or WordKind;

    public static bool IsWordFile(string fileName) => Path.GetExtension(fileName).Equals(".docx", StringComparison.OrdinalIgnoreCase);

    internal static string SafeFileName(string? fileName, string title, string defaultExtension = ".xlsx")
    {
        var fallbackExtension = defaultExtension.ToLowerInvariant();
        if (fallbackExtension is not (".xlsx" or ".docx"))
            throw new ArgumentException("Định dạng file báo giá không hợp lệ.");
        var name = Path.GetFileName(string.IsNullOrWhiteSpace(fileName) ? title + fallbackExtension : fileName.Trim());
        var extension = Path.GetExtension(name);
        if (
            (
                !extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
                && !extension.Equals(".docx", StringComparison.OrdinalIgnoreCase)
            )
            || name.Length > 255
        )
            throw new ArgumentException("File báo giá phải là .xlsx hoặc .docx và tên tối đa 255 ký tự.");
        return name;
    }

    internal static byte[] DecodeDocument(string? base64, string fileName)
    {
        if (string.IsNullOrWhiteSpace(base64) || base64.Length > (MaxBytes + 2L) / 3 * 4)
            throw new ArgumentException("File báo giá phải có nội dung và không quá 20 MB.");
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            throw new ArgumentException("File báo giá không hợp lệ.");
        }
        ValidateDocument(bytes, fileName);
        return bytes;
    }

    internal static void ValidateDocument(byte[] bytes, string fileName)
    {
        if (bytes.Length is 0 or > MaxBytes)
            throw new ArgumentException("File báo giá không hợp lệ hoặc vượt quá 20 MB.");
        if (IsWordFile(fileName))
        {
            InternalWordDocument.Validate(bytes);
            return;
        }
        if (!Path.GetExtension(fileName).Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Chỉ nhận file báo giá .xlsx hoặc .docx.");
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var package = new ZipArchive(stream, ZipArchiveMode.Read);
            if (package.GetEntry("[Content_Types].xml") is null || package.GetEntry("xl/workbook.xml") is null)
                throw new ArgumentException("File không phải sách Excel .xlsx hợp lệ.");
        }
        catch (InvalidDataException)
        {
            throw new ArgumentException("File không phải sách Excel .xlsx hợp lệ.");
        }
    }

    private static void EnsureWriter(InternalUser actor)
    {
        if (!actor.CanWrite && !actor.CanManageAll && actor.Username != "sysadmin")
            throw new InternalAppException(403, "Bạn không có quyền sửa báo giá.");
    }
}
