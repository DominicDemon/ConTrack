using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Entities.Master;
using ContractManagement.Domain.Internal;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace ContractManagement.Infrastructure.Persistence.Master;

public sealed class InternalWordTemplates(
    MasterDbContext db,
    InternalTemplateStorage storage,
    InternalWordDocument word,
    IDataProtectionProvider protection,
    IMemoryCache? previewCache = null
)
{
    private readonly IMemoryCache cache = previewCache ?? new MemoryCache(new MemoryCacheOptions());
    private readonly IDataProtector protector = protection.CreateProtector("InternalWordTemplates.Preview.v1");

    private sealed record Receipt(long Actor, string Fingerprint, string SourceHash, string DocumentHash, DateTime Expires);

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    // No list and an empty list are the same edit: a preview sent without rows/layouts (OnlyOffice) and the save sending [] must match.
    internal static string Fingerprint(WordTemplateInput input) =>
        Hash(
            JsonSerializer.SerializeToUtf8Bytes(
                input with
                {
                    Tables = input.Tables ?? [],
                    Additions = input.Additions ?? [],
                    Rows = input.Rows ?? [],
                    Layouts = input.Layouts ?? [],
                }
            )
        );

    private static DraftField[] CoreFields =>
        DraftCompletionPolicy.PartyFields.Concat(DraftCompletionPolicy.ComputedKeys.Select(key => new DraftField(key, key))).ToArray();

    public async Task<WordExtraction> Extract(TemplateFileInput input, long actor, CancellationToken ct)
    {
        var document = await word.Normalize(input, ct);
        var blocks = InternalWordDocument.Blocks(document, true);
        if (blocks.Sum(b => b.Text.Length) > 100000 || blocks.Count > 2000)
            throw new ArgumentException("Mẫu quá lớn để chỉnh sửa.");
        // A signed normalization receipt prevents replacing the converted document with an unrelated file.
        var receipt = new Receipt(
            actor,
            input.FileName,
            Hash(InternalWordDocument.Decode(input.Base64)),
            Hash(document),
            DateTime.UtcNow.AddHours(8)
        );
        // A file that opens but does not work as a template is accepted; the editor warns so it is fixed before activation.
        return new(Path.GetFileNameWithoutExtension(input.FileName), Convert.ToBase64String(document), blocks, CoreFields.ToList())
        {
            SourceToken = protector.Protect(JsonSerializer.Serialize(receipt)),
            PlaceholderCount = blocks.Sum(b => InternalWordDocument.PlaceholderPattern.Count(b.Text)),
            HasItemsTable = InternalWordDocument.HasItemsTable(document),
        };
    }

    private Receipt ReadReceipt(string token, long actor)
    {
        try
        {
            var receipt = JsonSerializer.Deserialize<Receipt>(protector.Unprotect(token));
            if (receipt is null || receipt.Actor != actor || receipt.Expires < DateTime.UtcNow)
                throw new ArgumentException("Phiên xem trước đã hết hạn. Hãy xem trước lại.");
            return receipt;
        }
        catch (CryptographicException)
        {
            throw new ArgumentException("Xác nhận xem trước không hợp lệ.");
        }
    }

    private byte[] Prepare(WordTemplateInput input, long actor)
    {
        var receipt = ReadReceipt(input.SourceToken, actor);
        var original = InternalWordDocument.Decode(input.Base64);
        var document = InternalWordDocument.Decode(input.DocumentBase64);
        if (receipt.Fingerprint != input.FileName || receipt.SourceHash != Hash(original) || receipt.DocumentHash != Hash(document))
            throw new ArgumentException("File đã thay đổi. Hãy tải file lên lại.");
        if (input.DocumentType < 1 || string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 500)
            throw new ArgumentException("Nhập tên và chọn loại mẫu hợp lệ.");
        if (
            input.Fields is null
            || input.Blocks is null
            || input.SampleValues is null
            || input.Fields.Any(f => f is null || CoreFields.Any(c => c.Key == f.Key))
            || input.Blocks.Any(b => b is null || b.Text is null || b.Location is null)
            || input.SampleValues.Any(p => p.Value is null)
        )
            throw new ArgumentException("Trường mở rộng trùng trường lõi hoặc dữ liệu không hợp lệ.");
        var fields = DraftCompletionPolicy.PartyFields.Concat(input.Fields).ToList();
        InternalWordDocument.Validate(document);
        var edited = InternalWordDocument.Edit(
            document,
            input.Blocks,
            input.Tables,
            input.Additions,
            input.BodyOrder,
            input.Rows,
            input.Layouts
        );
        var terms = InternalWordDocument.Blocks(edited).Select(b => new DraftTerm(b.Id, b.Location, b.Text)).ToList();
        // Validate field definitions using the existing policy, then scan every paragraph including headers/tables.
        DraftCompletionPolicy.ValidateTemplate(new(0, input.Name, "", false, fields, [new("BODY", "Nội dung", "")]));
        if (!input.ManualContent)
            DraftCompletionPolicy.ValidatePlaceholders(terms, fields);
        if (!terms.Any(t => !string.IsNullOrWhiteSpace(t.Content)))
            throw new ArgumentException("Mẫu phải có nội dung.");
        var allowed = fields.Select(f => f.Key).Concat(DraftCompletionPolicy.ComputedKeys).ToHashSet();
        if (input.SampleValues.Any(p => !allowed.Contains(p.Key) || p.Value.Length > 4000))
            throw new ArgumentException("Dữ liệu thử không hợp lệ.");
        foreach (var field in fields)
        {
            var value = input.SampleValues.GetValueOrDefault(field.Key, "");
            if (string.IsNullOrWhiteSpace(value))
                continue;
            if (
                field.DataType == "NUMBER"
                    && (
                        !decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var n)
                        || n < field.Min
                        || n > field.Max
                    )
                || field.DataType == "DATE" && !DateOnly.TryParseExact(value, "yyyy-MM-dd", out _)
                || field.DataType == "SELECT" && !(field.Options?.Contains(value) ?? false)
            )
                throw new ArgumentException("Dữ liệu thử sai kiểu: " + field.Label);
        }
        return edited;
    }

    public async Task<WordPreview> Preview(WordTemplateInput input, long actor, CancellationToken ct, ContractFormat? format = null)
    {
        var document = Prepare(input, actor);
        var sample = new Dictionary<string, string>
        {
            ["CONTRACT_NUMBER"] = "HD-20261117-000001",
            ["VAT"] = "100.000",
            ["TOTAL_AMOUNT"] = "1.100.000",
            ["TOTAL_AMOUNT_WORDS"] = "Một triệu một trăm nghìn đồng chẵn",
            ["PAYMENT_METHOD"] = "Chuyển khoản",
            ["PAYMENT_SCHEDULE"] = "Đợt 1: 1.100.000 VND — 5 ngày lịch sau ngày ký đủ",
            ["ITEM_LIST"] = "1. Phần mềm quản lý: 1 bộ × 1.000.000 VND, VAT 10%, thành tiền 1.100.000 VND",
        };
        var previewDocument =
            !input.ManualContent ? InternalWordDocument.Fill(document, input.SampleValues)
            : input.DocumentType == 1
            && InternalWordDocument
                .Blocks(document)
                .Any(block => sample.Keys.Any(key => block.Text.Contains("{{" + key + "}}", StringComparison.Ordinal)))
                ? InternalWordDocument.Fill(document, sample, preserveUnknown: true)
            : document;
        var output = format?.WordOverrides is not null
            ? InternalWordDocument.ApplyPrintFormat(previewDocument, format)
            : InternalWordDocument.StandardizeContractFont(previewDocument);
        var pdf = await Print(output, ct);
        var receipt = new Receipt(
            actor,
            Fingerprint(input),
            Hash(InternalWordDocument.Decode(input.Base64)),
            Hash(document),
            DateTime.UtcNow.AddHours(2)
        );
        var token = protector.Protect(JsonSerializer.Serialize(receipt));
        return new(Convert.ToBase64String(pdf), token);
    }

    public async Task<WordExtraction> OpenTemplate(TemplateDefinition template, long actor, CancellationToken ct)
    {
        byte[] bytes;
        // Opened repaired (a .doc run LibreOffice left without its font): saving the edit stores the repaired file.
        if (template.WordStorageKey != null)
            bytes = InternalWordDocument.RestoreParagraphLook(await ReadWord(template, ct));
        else
        {
            using var stream = new MemoryStream();
            using (
                var doc = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Create(
                    stream,
                    DocumentFormat.OpenXml.WordprocessingDocumentType.Document
                )
            )
            {
                var body = new DocumentFormat.OpenXml.Wordprocessing.Body();
                doc.AddMainDocumentPart().Document = new DocumentFormat.OpenXml.Wordprocessing.Document(body);
                void Paragraph(string text) =>
                    body.AppendChild(
                        new DocumentFormat.OpenXml.Wordprocessing.Paragraph(
                            new DocumentFormat.OpenXml.Wordprocessing.Run(new DocumentFormat.OpenXml.Wordprocessing.Text(text))
                        )
                    );
                Paragraph(template.Name);
                foreach (var field in template.Fields)
                    Paragraph(field.Label + ": {{" + field.Key + "}}");
                foreach (var term in template.Terms)
                {
                    Paragraph(term.Title);
                    foreach (var line in term.Content.Replace("\r", "").Split('\n'))
                        Paragraph(line);
                }
            }
            bytes = stream.ToArray();
        }
        var hash = Hash(bytes);
        var receipt = new Receipt(actor, "template.docx", hash, hash, DateTime.UtcNow.AddHours(8));
        return new(template.Name, Convert.ToBase64String(bytes), InternalWordDocument.Blocks(bytes, true), CoreFields.ToList())
        {
            SourceToken = protector.Protect(JsonSerializer.Serialize(receipt)),
        };
    }

    public async Task<TemplateDefinition> Activate(
        WordActivation request,
        long actor,
        CancellationToken ct,
        long? editId = null,
        string? expectedStamp = null
    )
    {
        var input = request.Input;
        var receipt = ReadReceipt(request.PreviewToken, actor);
        if (receipt.Fingerprint != Fingerprint(input))
            throw new ArgumentException("Nội dung đã thay đổi. Hãy xem trước lại trước khi kích hoạt.");
        var document = Prepare(input, actor);
        if (receipt.DocumentHash != Hash(document))
            throw new ArgumentException("Bản mẫu không khớp với bản xem trước.");
        // Deterministic code makes a repeated activation of the same preview idempotent.
        var code = "WORD_" + Hash(Encoding.UTF8.GetBytes(request.PreviewToken))[..40];
        return await db
            .Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
                var existing = await db.ContractTemplates.SingleOrDefaultAsync(t => t.ContractTemplateCode == code, ct);
                // Editing in the Word editor (editId, with its stamp) and replacing the Word file (ReplaceTemplateId) both update one template in place.
                var targetId = editId ?? request.ReplaceTemplateId;
                if (targetId is null && existing is not null)
                {
                    var metadata = await db
                        .FileStorages.Where(f =>
                            f.FileStorageObjecttype == "INTERNAL_TEMPLATE" && f.FileStorageObjectid == existing.ContractTemplateId
                        )
                        .OrderByDescending(f => f.FileStorageFileid)
                        .FirstAsync(ct);
                    return await storage.Read(metadata, ct);
                }
                var paths = new List<string>();
                var commitAttempted = false;
                try
                {
                    ContractTemplate template;
                    if (targetId is long replaceId)
                    {
                        // New Word content for an existing template: drafts keep the snapshot they were made from.
                        template = await db.ContractTemplates.SingleOrDefaultAsync(t => t.ContractTemplateId == replaceId && t.IsActive, ct)
                            ?? throw new InternalAppException(404, "Không tìm thấy mẫu văn bản đang dùng.");
                        if (expectedStamp is not null && (template.UpdatedDate ?? template.CreatedDate).Ticks.ToString() != expectedStamp)
                            throw new InternalAppException(409, "Mẫu đã thay đổi. Hãy mở lại trước khi sửa.");
                        await TemplateHierarchy.Validate(db, replaceId, input.DocumentType, template.ParentTemplateId, ct);
                        template.ContractTemplateName = input.Name.Trim();
                        template.ContractTemplateDocumentType = input.DocumentType;
                        template.UpdatedDate = DateTime.UtcNow;
                        template.ModifiedEmployeeId = checked((int)actor);
                        db.ContractTemplateFields.RemoveRange(
                            await db.ContractTemplateFields.Where(f => f.ContractTemplateId == replaceId).ToListAsync(ct)
                        );
                    }
                    else
                    {
                        await TemplateHierarchy.Validate(db, null, input.DocumentType, request.ParentTemplateId, ct);
                        template = new ContractTemplate
                        {
                            ContractTemplateCode = code,
                            ContractTemplateName = input.Name.Trim(),
                            ContractTemplateDocumentType = input.DocumentType,
                            ContractTemplateLanguageMode = 1,
                            IsActive = true,
                            CreatedEmployeeId = checked((int)actor),
                            CreatedDate = DateTime.UtcNow,
                            ParentTemplateId = request.ParentTemplateId,
                        };
                        db.ContractTemplates.Add(template);
                    }
                    await db.SaveChangesAsync(ct);
                    Directory.CreateDirectory(storage.Root);
                    async Task<string> Store(byte[] bytes, string extension, string objectType, string mime, string filename)
                    {
                        var key = Guid.NewGuid().ToString("N") + extension;
                        var path = Path.Combine(storage.Root, key);
                        paths.Add(path);
                        await storage.WriteAsync(path, bytes, ct);
                        db.FileStorages.Add(
                            new FileStorage
                            {
                                FileStorageObjecttype = objectType,
                                FileStorageObjectid = template.ContractTemplateId,
                                FileStorageFiletype = objectType,
                                FileStorageFilename = filename,
                                FileStorageFilepath = key,
                                FileStorageStoragekey = key,
                                FileStorageContenttype = mime,
                                FileStorageFilesize = bytes.Length,
                                FileStorageSha256 = Hash(bytes),
                                FileStorageUploadedbyemployeeid = actor,
                                FileStorageUploadeddate = DateTime.UtcNow,
                            }
                        );
                        return key;
                    }
                    var ext = Path.GetExtension(input.FileName).ToLowerInvariant();
                    await Store(
                        InternalWordDocument.Decode(input.Base64),
                        ext,
                        "INTERNAL_TEMPLATE_SOURCE",
                        ext == ".doc" ? "application/msword" : InternalWordDocument.Mime,
                        Path.GetFileName(input.FileName)
                    );
                    var key = await Store(document, ".docx", "INTERNAL_TEMPLATE_WORD", InternalWordDocument.Mime, input.Name + ".docx");
                    var fields = DraftCompletionPolicy.PartyFields.Concat(input.Fields).ToList();
                    var blocks = InternalWordDocument.Blocks(document);
                    var terms = Sections(blocks);
                    // A draft holds at most 100 terms: a file with more sections falls back to consecutive 20,000-character bodies.
                    if (terms.Count > 100)
                    {
                        var grouped = new List<DraftTerm>();
                        foreach (
                            var term in blocks
                                .Where(b => !string.IsNullOrWhiteSpace(b.Text))
                                .Select(b => new DraftTerm("WORD_" + b.Id, b.Location, InternalDraftPolicy.Text(b.Text, 20000), false))
                        )
                        {
                            if (grouped.Count == 0 || grouped[^1].Content.Length + term.Content.Length + 1 > 20000)
                                grouped.Add(new("WORD_BODY_" + grouped.Count, "Nội dung Word " + (grouped.Count + 1), term.Content, false));
                            else
                                grouped[^1] = grouped[^1] with { Content = grouped[^1].Content + "\n" + term.Content };
                        }
                        terms = grouped;
                    }
                    var definition = new TemplateDefinition(
                        template.ContractTemplateId,
                        template.ContractTemplateName,
                        code,
                        false,
                        fields,
                        terms,
                        true,
                        input.DocumentType,
                        key,
                        Hash(document),
                        input.ManualContent,
                        template.ParentTemplateId
                    );
                    await Store(
                        JsonSerializer.SerializeToUtf8Bytes(definition, InternalRepository.Json),
                        ".json",
                        "INTERNAL_TEMPLATE",
                        "application/json",
                        input.Name + ".json"
                    );
                    foreach (var field in fields)
                        db.ContractTemplateFields.Add(
                            new()
                            {
                                ContractTemplateId = template.ContractTemplateId,
                                ContractTemplateFieldKey = field.Key,
                                ContractTemplateFieldLabel = field.Label,
                                ContractTemplateFieldDataType = field.DataType,
                                IsRequired = field.Required,
                                ExtraOptions = JsonSerializer.Serialize(
                                    new
                                    {
                                        field.Options,
                                        field.Min,
                                        field.Max,
                                    },
                                    InternalRepository.Json
                                ),
                            }
                        );
                    db.AuditLogs.Add(
                        new()
                        {
                            ActionType =
                                targetId is null ? "CREATE"
                                : editId.HasValue ? "UPDATE"
                                : "REPLACE_TEMPLATE_WORD",
                            EntityName = "CONTRACT_TEMPLATE",
                            EntityId = template.ContractTemplateId.ToString(),
                            ActorType = "EMPLOYEE",
                            ActorId = actor,
                            CreatedAt = DateTime.UtcNow,
                            NewData = JsonSerializer.Serialize(
                                new { parentTemplateId = template.ParentTemplateId, documentType = input.DocumentType }
                            ),
                        }
                    );
                    await db.SaveChangesAsync(ct);
                    commitAttempted = true;
                    await tx.CommitAsync(ct);
                    return definition;
                }
                catch
                {
                    // A lost commit response can mean the rows are already durable. Verify before removing their files.
                    if (commitAttempted && targetId.HasValue)
                        throw;
                    if (commitAttempted)
                    {
                        await tx.DisposeAsync();
                        db.ChangeTracker.Clear();
                        var committed = await db
                            .ContractTemplates.AsNoTracking()
                            .SingleOrDefaultAsync(t => t.ContractTemplateCode == code, CancellationToken.None);
                        if (committed is not null)
                        {
                            var metadata = await db
                                .FileStorages.AsNoTracking()
                                .SingleAsync(
                                    f =>
                                        f.FileStorageObjecttype == "INTERNAL_TEMPLATE"
                                        && f.FileStorageObjectid == committed.ContractTemplateId,
                                    CancellationToken.None
                                );
                            return await storage.Read(metadata, CancellationToken.None);
                        }
                    }
                    foreach (var path in paths)
                    {
                        try
                        {
                            File.Delete(path);
                        }
                        catch (IOException) { }
                    }
                    throw;
                }
            });
    }

    /// <summary>One term per section of the Word file: each heading (Điều N, an all-caps title, a Word heading style) starts
    /// a term titled by it; text before the first heading and header/footer text form their own terms. Long sections continue.</summary>
    public static List<DraftTerm> Sections(IEnumerable<WordBlock> blocks)
    {
        var terms = new List<DraftTerm>();
        var group = "";
        foreach (var block in blocks)
        {
            var text = block.Text.Trim();
            if (text.Length == 0)
                continue;
            var location = block.Location.Split(" · ")[0];
            if (block.Heading)
            {
                // Consecutive title lines ("HỢP ĐỒNG" / "CUNG CẤP PHẦN MỀM") form one title rather than empty terms.
                var heading = Regex.Replace(text, @"\s+", " ");
                var merge =
                    !Regex.IsMatch(heading, @"^Điều\s*\d+", RegexOptions.IgnoreCase)
                    && terms.Count > 0
                    && !Regex.IsMatch(terms[^1].Title, @"^Điều\s*\d+", RegexOptions.IgnoreCase)
                    && group == location
                    && terms[^1].Content.Length == 0
                    && terms[^1].Title != "Phần mở đầu"
                    && terms[^1].Title.Length + heading.Length < 200;
                if (merge)
                    heading = terms[^1].Title + " " + heading;
                var title = heading.Length <= 200 ? heading : heading[..200] + "…";
                var term = new DraftTerm(
                    merge ? terms[^1].Key : "WORD_" + block.Id,
                    title,
                    title == heading ? "" : InternalDraftPolicy.Text(text, 20000),
                    false
                );
                if (merge)
                    terms[^1] = term;
                else
                    terms.Add(term);
                group = location;
                continue;
            }
            if (location != group || terms.Count == 0)
            {
                terms.Add(new("WORD_" + block.Id, location == "Nội dung" ? "Phần mở đầu" : location, "", false));
                group = location;
            }
            var last = terms[^1];
            if (last.Content.Length + text.Length + 1 > 20000)
                terms.Add(new("WORD_" + block.Id, last.Title.TrimEnd('…') + " (tiếp)", InternalDraftPolicy.Text(text, 20000), false));
            else
                terms[^1] = last with { Content = last.Content.Length == 0 ? text : last.Content + "\n" + text };
        }
        return terms;
    }

    private const string OfficeFingerprint = "onlyoffice";

    /// <summary>The values worked out from the items table: filled each time the contract is printed, never into the stored Word.</summary>
    private static readonly HashSet<string> AmountKeys =
    [
        "SUBTOTAL",
        "DISCOUNT",
        "VAT",
        "TOTAL_AMOUNT",
        "TOTAL_AMOUNT_WORDS",
        "CONTRACT_TOTAL_AMOUNT",
        "ITEM_LIST",
        "PAYMENT_SCHEDULE",
    ];

    /// <summary>
    /// The draft's Word to open in OnlyOffice: the page's block edits (Bên A, contract number) applied, the items table's
    /// amounts and totals computed and the draft's values filled in. An empty value and every amount keep their placeholder for the print.
    /// </summary>
    /// <param name="saved">The draft as saved, when the source is its own Word: lines typed there by hand are kept.</param>
    public WordOfficeDocument OfficeOpen(WordEditorPreview input, TemplateDefinition source, long actor, DraftContent? saved = null)
    {
        var extracted = ReadReceipt(input.Document.SourceToken, actor);
        if (!string.Equals(extracted.SourceHash, source.WordSha256, StringComparison.OrdinalIgnoreCase))
            throw new InternalAppException(409, "Nguồn Word đã thay đổi.");
        // Repaired before the receipt below is made, so the file OnlyOffice gives back matches it.
        var bytes = InternalWordDocument.RestoreParagraphLook(Prepare(input.Document, actor));
        input.Content.Terms = source.Terms.ToList();
        (bytes, var items) = ApplyItemsTable(bytes, input.Content, source);
        var print = PrintValues(input.Content, source);
        // Bên A's lines take the draft's values even where the template wrote sample text instead of {{…}}.
        bytes = InternalWordDetails.FillParty(
            bytes,
            print,
            clearMissing: input.Content.CustomerId > 0,
            saved is null ? null : PrintValues(saved, source)
        );
        // Amounts keep their placeholder too: prices are typed after this, and a filled amount would never change again.
        var values = print.Where(p => !string.IsNullOrWhiteSpace(p.Value) && !AmountKeys.Contains(p.Key)).ToDictionary();
        bytes = InternalWordDocument.Fill(bytes, values, preserveUnknown: true);
        var token = protector.Protect(
            JsonSerializer.Serialize(new Receipt(actor, OfficeFingerprint, extracted.SourceHash, Hash(bytes), DateTime.UtcNow.AddHours(8)))
        );
        return new(Convert.ToBase64String(bytes), token, items, input.Content.VatPercent);
    }

    /// <summary>
    /// The items table of the Word content is where the draft's items are written: they are read from it (replacing the
    /// draft's items) and its amount, VAT and total cells are computed. Without such a table the draft's items stay.
    /// </summary>
    private static (byte[] Bytes, List<DraftItem>? Items) ApplyItemsTable(byte[] bytes, DraftContent content, TemplateDefinition source)
    {
        var read = InternalWordDocument.ReadItemsTable(bytes, content.VatPercent);
        // An items table whose rows carry no price, but whose "Tổng cộng" was typed by hand: that total is the value, as for a
        // price table that is not an items table (below). Rows with a quantity and a price always win over a typed total.
        if (
            read is { } found
            && found.Items.Sum(i => i.Quantity * i.UnitPrice) == 0
            && InternalWordDocument.ReadTableTotal(bytes) is { } typed
        )
        {
            content.Items = [new DraftItem(null, "Tổng cộng theo bảng đơn giá trong văn bản", 1, typed, 0, 0)];
            content.VatPercent = 0;
        }
        else if (read is { } found2)
        {
            content.Items = found2.Items;
            content.VatPercent = found2.VatPercent;
        }
        // Without an items table the contract's value is the "Tổng cộng" typed in the Word's price table, as one line, so the
        // payment schedule is split from it; with no total either, the draft has no items and none is required.
        else
        {
            content.Items = InternalWordDocument.ReadTableTotal(bytes) is { } total
                ? [new DraftItem(null, "Tổng cộng theo bảng đơn giá trong văn bản", 1, total, 0, 0)]
                : [];
            content.VatPercent = 0;
        }
        content.WordItemsTable = read is not null;
        InternalDraftPolicy.Prepare(content, source, forPreview: true);
        // The page takes the items back from here: the "Tổng cộng" line too, or null when the Word gives no value at all.
        return read is null
            ? (bytes, content.Items.Count > 0 ? content.Items : null)
            : (InternalWordDocument.FillItemsTotals(bytes, content), content.Items);
    }

    /// <summary>
    /// Previews the file OnlyOffice gives back and issues a receipt for it, so saving the draft
    /// (<see cref="ReviewedDocument"/>) is unchanged. The token proves the file was opened from this draft's source.
    /// </summary>
    public async Task<WordOfficePreviewResult> OfficePreview(
        WordOfficePreview input,
        TemplateDefinition source,
        long? draftId,
        long actor,
        CancellationToken ct
    )
    {
        var opened = ReadReceipt(input.SourceToken, actor);
        if (
            opened.Fingerprint != OfficeFingerprint
            || !string.Equals(opened.SourceHash, source.WordSha256, StringComparison.OrdinalIgnoreCase)
        )
            throw new InternalAppException(409, "Nguồn Word đã thay đổi. Mở lại trình soạn.");
        var bytes = InternalWordDocument.Decode(input.DocumentBase64);
        InternalWordDocument.Validate(bytes);
        var blocks = InternalWordDocument.Blocks(bytes);
        if (blocks.Sum(b => b.Text.Length) > 100000 || blocks.Count > 2000)
            throw new ArgumentException("Nội dung quá lớn.");
        if (!blocks.Any(b => !string.IsNullOrWhiteSpace(b.Text)))
            throw new ArgumentException("Hợp đồng phải có nội dung.");
        input.Content.UseTimesNewRoman = true;
        input.Content.Terms = source.Terms.ToList();
        (bytes, var items) = ApplyItemsTable(bytes, input.Content, source);
        var pdf = await RenderBytes(input.Content, source with { WordSha256 = Hash(bytes) }, bytes, true, ct);
        var token = protector.Protect(
            JsonSerializer.Serialize(
                new Receipt(
                    actor,
                    DraftSignature(input.Content, source, draftId),
                    opened.SourceHash,
                    Hash(bytes),
                    DateTime.UtcNow.AddMinutes(30)
                )
            )
        );
        cache.Set("draft-word:" + token, bytes, TimeSpan.FromMinutes(30));
        return new(Convert.ToBase64String(pdf), token, items, input.Content.VatPercent);
    }

    /// <summary>"Điền dữ liệu" on a draft already edited in OnlyOffice: the file the editor gives back takes the values changed since it was last filled.</summary>
    public async Task<WordOfficeRefillResult> OfficeRefill(
        WordOfficeRefill input,
        TemplateDefinition source,
        bool newDraft,
        long actor,
        CancellationToken ct
    )
    {
        var opened = ReadReceipt(input.SourceToken, actor);
        if (
            opened.Fingerprint != OfficeFingerprint
            || !string.Equals(opened.SourceHash, source.WordSha256, StringComparison.OrdinalIgnoreCase)
        )
            throw new InternalAppException(409, "Nguồn Word đã thay đổi. Mở lại trình soạn.");
        var bytes = InternalWordDocument.Decode(input.DocumentBase64);
        InternalWordDocument.Validate(bytes);
        input.Content.Terms = source.Terms.ToList();
        (bytes, var items) = ApplyItemsTable(bytes, input.Content, source);
        Dictionary<string, string> Values(DraftContent content) =>
            PrintValues(content, source).Where(p => !AmountKeys.Contains(p.Key)).ToDictionary();
        (bytes, var unfilled) = InternalWordDetails.Refill(
            bytes,
            await ReadWord(source, ct),
            Values(input.Previous),
            Values(input.Content),
            clearMissing: input.Content.CustomerId > 0,
            template: newDraft
        );
        var token = protector.Protect(
            JsonSerializer.Serialize(new Receipt(actor, OfficeFingerprint, opened.SourceHash, Hash(bytes), DateTime.UtcNow.AddHours(8)))
        );
        return new(Convert.ToBase64String(bytes), token, items, input.Content.VatPercent, unfilled);
    }

    private static string DraftSignature(DraftContent content, TemplateDefinition template, long? draftId) =>
        Hash(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    draftId,
                    template.Id,
                    template.PrintFormat,
                    content.UseTimesNewRoman,
                    Values = PrintValues(content, template).OrderBy(p => p.Key, StringComparer.Ordinal),
                }
            )
        );

    internal byte[] ReviewedDocument(string token, long actor, TemplateDefinition template, long? draftId, DraftContent content)
    {
        var receipt = ReadReceipt(token, actor);
        if (receipt.Fingerprint != DraftSignature(content, template, draftId))
            throw new ArgumentException("Thông tin hợp đồng đã thay đổi trong lúc lưu. Bấm Lưu nháp lại.");
        if (template.WordStorageKey == null || !string.Equals(template.WordSha256, receipt.SourceHash, StringComparison.OrdinalIgnoreCase))
            throw new InternalAppException(409, "Nguồn Word đã thay đổi.");
        if (!cache.TryGetValue("draft-word:" + token, out byte[]? bytes) || bytes == null || Hash(bytes) != receipt.DocumentHash)
            throw new ArgumentException("Bản Word chờ lưu đã hết hạn. Bấm Lưu nháp lại.");
        return bytes;
    }

    public async Task SaveDraftWord(long id, WordDraftSave request, InternalUser actor, CancellationToken ct)
    {
        if (!actor.CanCheck && !actor.CanWrite)
            throw new InternalAppException(403, "Bạn không có quyền sửa Word.");
        var receipt = ReadReceipt(request.Document.PreviewToken, actor.Id);
        if (receipt.Fingerprint != Fingerprint(request.Document.Input))
            throw new ArgumentException("Hãy xem trước lại nội dung đã sửa.");
        var bytes = Prepare(request.Document.Input, actor.Id);
        if (receipt.DocumentHash != Hash(bytes))
            throw new ArgumentException("Nội dung không khớp bản đã xem trước.");
        var key = Guid.NewGuid().ToString("N") + ".docx";
        var path = Path.Combine(storage.Root, key);
        await storage.WriteAsync(path, bytes, ct);
        try
        {
            await ReviewData.InTransaction(
                db,
                async () =>
                {
                    var doc = await db.ContractDocuments.SingleOrDefaultAsync(d => d.ContractDocumentId == id && d.TenantId == null, ct)
                        ?? throw new InternalAppException(404, "Không tìm thấy hợp đồng.");
                    if (!actor.CanEditDraftTerms(doc.EmployeeId))
                        throw new InternalAppException(403, "Bạn không có quyền sửa Word của nháp này.");
                    var version = await db.ContractVersions.SingleAsync(
                        v => v.ContractVersionId == doc.ContractDocumentCurrentVersionId,
                        ct
                    );
                    ReviewData.Expect(doc.RowVersion, request.RowVersion);
                    ReviewData.Expect(version.ContractVersionRowversion, request.VersionRowVersion);
                    if (!ContractReviewPolicy.CanEdit(doc.ContractDocumentStatus, version.ContractVersionIslocked))
                        throw new InternalAppException(409, "Trả hồ sơ về chỉnh sửa trước khi sửa Word.");
                    var snapshot = await db.ContractDynamicValues.SingleAsync(
                        x =>
                            x.ContractDocumentId == id
                            && x.ContractVersionId == version.ContractVersionId
                            && x.FieldKey == InternalRepository.SnapshotKey,
                        ct
                    );
                    var content = JsonSerializer.Deserialize<DraftContent>(snapshot.FieldValue, InternalRepository.Json)!;
                    var template = content.TemplateSnapshot ?? throw new InternalAppException(409, "Thiếu bản chụp mẫu.");
                    if (
                        template.WordStorageKey is null
                        || !string.Equals(template.WordSha256, receipt.SourceHash, StringComparison.OrdinalIgnoreCase)
                    )
                        throw new InternalAppException(409, "Bản Word đã thay đổi. Mở lại trình sửa để lấy bản mới.");
                    var terms = Sections(InternalWordDocument.Blocks(bytes));
                    content.UseTimesNewRoman = true;
                    content.TemplateSnapshot = template with
                    {
                        WordStorageKey = key,
                        WordSha256 = Hash(bytes),
                        ManualWordContent = true,
                        Terms = terms,
                    };
                    content.Terms = terms;
                    var storedTerms = await db
                        .ContractTerms.Where(t => t.ContractDocumentId == id && t.ContractVersionId == version.ContractVersionId)
                        .ToListAsync(ct);
                    foreach (var term in terms)
                    {
                        var stored = storedTerms.FirstOrDefault(t => t.ContractTermTermcode == term.Key);
                        if (stored is null)
                        {
                            stored = new()
                            {
                                ContractDocumentId = id,
                                ContractVersionId = version.ContractVersionId,
                                ContractTermTermcode = term.Key,
                                CreatedAt = DateTime.UtcNow,
                            };
                            db.ContractTerms.Add(stored);
                        }
                        stored.ContractTermTermtitle = term.Title;
                        stored.ContractTermTermcontent = term.Content;
                        stored.ContractTermDisplayorder = terms.IndexOf(term);
                        stored.ContractTermIsnegotiable = true;
                    }
                    foreach (var removed in storedTerms.Where(t => terms.All(x => x.Key != t.ContractTermTermcode)))
                    {
                        removed.ContractTermTermcontent = "";
                        removed.ContractTermTermtitle = "Nội dung đã xóa — chọn lại liên kết thanh toán";
                    }
                    DraftValidation.Recheck(content);
                    snapshot.FieldValue = JsonSerializer.Serialize(content, InternalRepository.Json);
                    var now = DateTime.UtcNow;
                    doc.UpdatedDate = now;
                    version.ContractVersionChangenote = "Sửa nội dung Word " + now.ToString("O");
                    db.FileStorages.Add(
                        new()
                        {
                            FileStorageObjecttype = "CONTRACT_VERSION",
                            FileStorageObjectid = version.ContractVersionId,
                            FileStorageStoragekey = key,
                            FileStorageSha256 = Hash(bytes),
                            FileStorageContenttype = InternalWordDocument.Mime,
                            FileStorageFilesize = bytes.Length,
                            FileStorageFilename = request.Document.Input.Name + ".docx",
                            FileStorageFilepath = key,
                            FileStorageFiletype = "DOCX",
                            FileStorageUploadedbyemployeeid = actor.Id,
                            FileStorageUploadeddate = now,
                        }
                    );
                    ReviewData.Audit(db, "EDIT_WORD", "CONTRACT_DOCUMENTS", id, "EMPLOYEE", actor.Id, now);
                    await db.SaveChangesAsync(ct);
                    return true;
                },
                ct
            );
        }
        catch
        {
            db.ChangeTracker.Clear();
            if (!await db.FileStorages.AnyAsync(f => f.FileStorageStoragekey == key, CancellationToken.None))
                File.Delete(path);
            throw;
        }
    }

    public async Task<byte[]> CustomerWord(long reviewId, long customerId, bool pdf, CancellationToken ct)
    {
        var review = await db
            .ContractReviewRequests.AsNoTracking()
            .SingleOrDefaultAsync(r => r.ContractReviewRequestId == reviewId && r.CustomerId == customerId, ct)
            ?? throw new InternalAppException(404, "Không tìm thấy hợp đồng.");
        var snapshot = await db
            .ContractDynamicValues.AsNoTracking()
            .SingleAsync(
                x =>
                    x.ContractDocumentId == review.ContractDocumentId
                    && x.ContractVersionId == review.ContractVersionId
                    && x.FieldKey == InternalRepository.SnapshotKey,
                ct
            );
        if (SnapshotHash.Compute(snapshot.FieldValue) != review.ContractReviewRequestDocumentHash)
            throw new InternalAppException(409, "Nội dung không khớp bản đã gửi.");
        var content = JsonSerializer.Deserialize<DraftContent>(snapshot.FieldValue, InternalRepository.Json)!;
        return await Render(content, content.TemplateSnapshot!, pdf, ct);
    }

    /// <summary>The Word of a template that has none: the blank contract, made once per process (its zip dates differ per build).</summary>
    public const string BlankWordKey = "contrack-blank-contract.docx";
    private static readonly Lazy<byte[]> BlankWord = new(InternalWordDocument.BlankContract);

    public static TemplateDefinition WithBlankWord(TemplateDefinition template) =>
        template with
        {
            WordStorageKey = BlankWordKey,
            WordSha256 = Hash(BlankWord.Value),
            Terms = Sections(InternalWordDocument.Blocks(BlankWord.Value)),
        };

    public async Task<byte[]> ReadWord(TemplateDefinition template, CancellationToken ct)
    {
        if (template.WordStorageKey == BlankWordKey)
            return BlankWord.Value.ToArray();
        if (template.WordStorageKey is null || Path.GetFileName(template.WordStorageKey) != template.WordStorageKey)
            throw new ArgumentException("Mẫu này không có bản Word.");
        var bytes = await storage.ReadAsync(Path.Combine(storage.Root, template.WordStorageKey), ct);
        if (Hash(bytes) != template.WordSha256)
            throw new ArgumentException("File mẫu không khớp bản đã lưu.");
        return bytes;
    }

    public async Task<byte[]> PreviewStoredWord(TemplateDefinition template, bool pdf, CancellationToken ct)
    {
        var raw = await ReadWord(template, ct);
        var bytes = FormatWord(raw, template, standardizeLegacy: true);
        return pdf ? await Print(bytes, ct) : bytes;
    }

    public async Task<byte[]> Render(DraftContent content, TemplateDefinition template, bool pdf, CancellationToken ct)
    {
        return await RenderBytes(content, template, await ReadWord(template, ct), pdf, ct);
    }

    private async Task<byte[]> RenderBytes(DraftContent content, TemplateDefinition template, byte[] bytes, bool pdf, CancellationToken ct)
    {
        InternalDraftPolicy.Prepare(content, template, forPreview: true);
        var values = PrintValues(content, template);
        if (string.IsNullOrWhiteSpace(content.ContractNumber))
            values["CONTRACT_NUMBER"] = "Chờ cấp số khi lưu nháp";
        // Manual Word content keeps its own text; only placeholders that have a draft value are filled.
        var filled = InternalWordDocument.Fill(bytes, values, preserveUnknown: template.ManualWordContent);
        if (!pdf)
            return FormatWord(filled, template, content.UseTimesNewRoman);
        // The print depends only on the placeholders the file uses: an edit to anything else reuses the last PDF of this
        // template instead of converting again. One entry per template keeps memory bounded while typing.
        var used = cache.GetOrCreate("word-placeholders:" + template.WordSha256, entry =>
        {
            entry.SlidingExpiration = TimeSpan.FromHours(1);
            return InternalWordDocument
                .Blocks(bytes)
                .SelectMany(b => Placeholder.Matches(b.Text).Select(m => m.Groups[1].Value))
                .ToHashSet();
        })!;
        // The contract number is also stamped on the "Số: …" line without a placeholder, so it always belongs to the signature.
        var signature =
            $"{template.ManualWordContent}|{content.UseTimesNewRoman}|{JsonSerializer.Serialize(template.PrintFormat)}|"
            + string.Join(
                "\u0001",
                used.Append("CONTRACT_NUMBER").Distinct().Order().Select(k => k + "\u0002" + values.GetValueOrDefault(k))
            );
        var lastKey = "word-pdf-last:" + template.WordSha256;
        if (cache.TryGetValue(lastKey, out (string Signature, byte[] Pdf) last) && last.Signature == signature)
            return last.Pdf;
        filled = FormatWord(filled, template, content.UseTimesNewRoman);
        var result = await Print(filled, ct);
        cache.Set(lastKey, (signature, result), new MemoryCacheEntryOptions { SlidingExpiration = TimeSpan.FromMinutes(10) });
        return result;
    }

    // A template saved before .doc uploads were repaired (InternalWordDocument.RestoreParagraphLook) keeps its file and its
    // hash; it is repaired only in what is printed or opened for editing, never in what the receipts compare.
    private Task<byte[]> Print(byte[] bytes, CancellationToken ct) => word.Pdf(InternalWordDocument.RestoreParagraphLook(bytes), ct);

    private static byte[] FormatWord(byte[] bytes, TemplateDefinition template, bool standardizeLegacy) =>
        template.PrintFormat?.WordOverrides is not null ? InternalWordDocument.ApplyPrintFormat(bytes, template.PrintFormat)
        : standardizeLegacy ? InternalWordDocument.StandardizeContractFont(bytes)
        : bytes;

    private static Dictionary<string, string> PrintValues(DraftContent content, TemplateDefinition template)
    {
        var culture = CultureInfo.GetCultureInfo("vi-VN");
        var legacy = content.ContractNumber is null && content.PaymentMethod is null;
        string Money(decimal amount) => amount.ToString(legacy ? "N2" : "#,0.##", culture);
        string Due(DraftMilestone milestone) =>
            milestone.Anchor == "DATE"
                ? milestone.DueDate?.ToString("dd/MM/yyyy", culture) ?? "Chưa chọn ngày"
                : $"{milestone.OffsetDays} ngày lịch sau {(milestone.Anchor == "SIGNED" ? "ngày ký đủ" : "ngày bàn giao")}";
        var values = new Dictionary<string, string>(
            template.ManualWordContent
                ? content.Fields.Where(field => field.Key.StartsWith("CUSTOMER_", StringComparison.Ordinal))
                : content.Fields
        )
        {
            ["CONTRACT_NAME"] = content.Name,
            ["EFFECTIVE_DATE"] = content.EffectiveDate?.ToString("dd/MM/yyyy") ?? "",
            ["EXPIRE_DATE"] = content.ExpireDate?.ToString("dd/MM/yyyy") ?? "",
            ["CONTRACT_NUMBER"] = content.ContractNumber ?? "",
            ["PAYMENT_METHOD"] = InternalDraftPolicy.PaymentMethodLabel(content.PaymentMethod),
            ["SUBTOTAL"] = Money(content.Totals.Subtotal),
            ["DISCOUNT"] = Money(content.Totals.Discount),
            ["VAT"] = Money(content.Totals.Vat),
            ["TOTAL_AMOUNT"] = Money(content.Totals.Total),
            // The total in words, as contracts write it next to the figure: "Mười bốn triệu đồng chẵn".
            ["TOTAL_AMOUNT_WORDS"] = ContractManagement.Domains.Services.Contract.VietnameseMoneyTextFormatter.Format(
                content.Totals.Total,
                "VND"
            ),
            ["CONTRACT_TOTAL_AMOUNT"] = Money(content.Totals.Total),
            ["CONTRACT_CURRENCY"] = "VND",
            // The items as one line each, so a payment or value clause can name what is bought.
            ["ITEM_LIST"] = string.Join(
                "; ",
                content.Items.Select(
                    (item, i) =>
                    {
                        var (line, reduction, vat) = InternalDraftPolicy.LineAmounts(item, content.VatPercent);
                        var vatText =
                            item.VatExempt == true ? "không chịu thuế" : "VAT " + InternalDraftPolicy.VatText(item, content.VatPercent);
                        return $"{i + 1}. {item.Name}: {item.Quantity.ToString("0", culture)} {item.Unit ?? ""} × {Money(item.UnitPrice)} VND, {vatText}, thành tiền {Money(line - reduction + vat)} VND".Replace(
                            "  ",
                            " "
                        );
                    }
                )
            ),
            ["PAYMENT_SCHEDULE"] = string.Join(
                "; ",
                content.Milestones.Select(m =>
                    legacy
                        ? $"{m.Title}: {Money(m.Amount)}"
                        : $"{m.Title}: {Money(m.Amount)} VND — {Due(m)}{(string.IsNullOrEmpty(m.Condition) ? "" : "; " + m.Condition)}"
                )
            ),
        };
        values[DependentDocuments.EffectiveDateText] = content.EffectiveDate is DateOnly on ? DependentDocuments.DateText(on) : "";
        // A document that follows a signed contract prints that contract's number, date and value (copied when it was made).
        foreach (var key in DependentDocuments.Keys)
            if (content.ParentValues?.GetValueOrDefault(key) is string value)
                values[key] = value;
        return values;
    }

    /// <summary>The values a document made after <paramref name="contract"/> prints from it: its number, name, signing date, total and items.</summary>
    internal static Dictionary<string, string> ParentValues(DraftContent contract, string? code, DateOnly? signed)
    {
        var template = contract.TemplateSnapshot ?? throw new InternalAppException(409, "Hợp đồng thiếu bản chụp mẫu.");
        var values = PrintValues(contract, template);
        return new()
        {
            [DependentDocuments.ContractNumber] = string.IsNullOrWhiteSpace(code) ? contract.ContractNumber ?? "" : code,
            [DependentDocuments.ContractName] = contract.Name,
            [DependentDocuments.SignDate] = signed?.ToString("dd/MM/yyyy") ?? "",
            [DependentDocuments.SignDateText] = signed is DateOnly on ? DependentDocuments.DateText(on) : "",
            [DependentDocuments.TotalAmount] = values["TOTAL_AMOUNT"],
            [DependentDocuments.TotalAmountWords] = values["TOTAL_AMOUNT_WORDS"],
            [DependentDocuments.ItemList] = values["ITEM_LIST"],
        };
    }

    private static readonly Regex Placeholder = new(@"\{\{([A-Z][A-Z0-9_]*)\}\}", RegexOptions.Compiled);
}
