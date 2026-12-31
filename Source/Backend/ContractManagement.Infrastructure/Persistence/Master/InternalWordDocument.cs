using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Internal;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace ContractManagement.Infrastructure.Persistence.Master;

public sealed class InternalWordDocument(OnlyOfficeConverter converter)
{
    public const string Mime = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    public static byte[] Decode(string encoded)
    {
        if (string.IsNullOrWhiteSpace(encoded) || encoded.Length > 14_000_000)
            throw new ArgumentException("File phải có nội dung và không quá 10 MB.");
        byte[] bytes;
        try
        {
            bytes = System.Convert.FromBase64String(encoded);
        }
        catch (FormatException)
        {
            throw new ArgumentException("Dữ liệu file không hợp lệ.");
        }
        if (bytes.Length == 0 || bytes.Length > 10 * 1024 * 1024)
            throw new ArgumentException("File vượt quá 10 MB.");
        return bytes;
    }

    public async Task<byte[]> Normalize(TemplateFileInput input, CancellationToken ct)
    {
        var bytes = Decode(input.Base64);
        var extension = Path.GetExtension(input.FileName).ToLowerInvariant();
        if (extension == ".doc")
        {
            byte[] signature = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
            if (!bytes.AsSpan().StartsWith(signature))
                throw new ArgumentException("File không phải Word DOC hợp lệ.");
            // Compound-file directory names are UTF-16. Reject encrypted documents and VBA storage before conversion.
            var directory = Encoding.Unicode.GetString(bytes);
            if (
                !directory.Contains("WordDocument", StringComparison.Ordinal)
                || new[] { "VBA", "Macros", "EncryptedPackage", "EncryptionInfo" }.Any(directory.Contains)
            )
                throw new ArgumentException("DOC không hợp lệ, có macro hoặc được mã hóa.");
            for (var offset = 512; offset + 128 <= bytes.Length; offset += 128)
            {
                if (Encoding.Unicode.GetString(bytes, offset, 26) != "WordDocument\0")
                    continue;
                var shift = BitConverter.ToUInt16(bytes, 30);
                if (shift is not (9 or 12))
                    throw new ArgumentException("Cấu trúc DOC không hợp lệ.");
                var position = ((long)BitConverter.ToUInt32(bytes, offset + 116) + 1) * (1 << shift);
                if (position + 12 > bytes.Length || position < 512)
                    throw new ArgumentException("Cấu trúc DOC không hợp lệ.");
                var flags = BitConverter.ToUInt16(bytes, (int)position + 10);
                if ((flags & 0x8100) != 0)
                    throw new ArgumentException("Không hỗ trợ DOC được mã hóa hoặc đặt mật khẩu.");
                break;
            }
            bytes = await converter.Convert(bytes, "doc", "docx", ct);
            Validate(bytes);
            return RestoreParagraphLook(bytes);
        }
        else if (extension != ".docx")
            throw new ArgumentException("Chọn file Word .doc hoặc .docx.");
        // A .docx comes back byte for byte: a stored template is read again through here and must keep its hash.
        Validate(bytes);
        return bytes;
    }

    /// <summary>
    /// A .doc converted by LibreOffice (templates stored before OnlyOffice did it, or files saved there) may keep a paragraph's font,
    /// bold, size… on the paragraph alone and leave a run of it without any of its own: LibreOffice shows that run with the
    /// paragraph's look, Word and OnlyOffice with the document default ("CÔNG TY TN" in Times bold, "HH CÔNG NGHỆ…" in Calibri).
    /// Such a run is given the paragraph's look, so the file prints as it was written. A run with only part of a look of its own
    /// (bold, but no font or size) takes the rest from the paragraph. A run with a character style keeps it. Files from elsewhere
    /// are left alone.
    /// </summary>
    internal static byte[] RestoreParagraphLook(byte[] bytes)
    {
        using var stream = new MemoryStream();
        stream.Write(bytes);
        stream.Position = 0;
        var changed = false;
        using (var doc = WordprocessingDocument.Open(stream, true, new OpenSettings { MaxCharactersInPart = 2_000_000 }))
        {
            if (
                doc.ExtendedFilePropertiesPart?.Properties?.Application?.Text?.Contains("LibreOffice", StringComparison.OrdinalIgnoreCase)
                != true
            )
                return bytes;
            foreach (var (_, root) in Roots(doc))
            {
                foreach (var paragraph in root.Descendants<Paragraph>())
                {
                    if (paragraph.ParagraphProperties?.ParagraphMarkRunProperties is not { HasChildren: true } mark)
                        continue;
                    var look = mark.ChildElements.Where(e => e is not (Inserted or Deleted or MoveFrom or MoveTo)).ToList();
                    if (look.Count == 0)
                        continue;
                    foreach (
                        var run in paragraph
                            .Descendants<Run>()
                            .Where(r => ReferenceEquals(r.Ancestors<Paragraph>().FirstOrDefault(), paragraph))
                    )
                    {
                        if (!run.Elements<Text>().Any() || run.RunProperties?.RunStyle != null)
                            continue;
                        var own = run.RunProperties?.ChildElements.ToList() ?? [];
                        var missing = look.Where(e => own.All(o => o.GetType() != e.GetType())).ToList();
                        if (missing.Count == 0)
                            continue;
                        run.RunProperties?.Remove();
                        // The run keeps its own values and gains only what it lacks, in the order the Word schema requires.
                        run.PrependChild(
                            new RunProperties(
                                own.Concat(missing.Select(e => e.CloneNode(true)))
                                    .OrderBy(e => RunPropertyOrder(e.LocalName))
                                    .Select(e => e.CloneNode(true))
                            )
                        );
                        changed = true;
                    }
                }
                if (changed)
                    root.Save();
            }
        }
        return changed ? stream.ToArray() : bytes;
    }

    private static readonly string[] RunPropertySequence =
    [
        "rStyle",
        "rFonts",
        "b",
        "bCs",
        "i",
        "iCs",
        "caps",
        "smallCaps",
        "strike",
        "dstrike",
        "outline",
        "shadow",
        "emboss",
        "imprint",
        "noProof",
        "snapToGrid",
        "vanish",
        "webHidden",
        "color",
        "spacing",
        "w",
        "kern",
        "position",
        "sz",
        "szCs",
        "highlight",
        "u",
        "effect",
        "bdr",
        "shd",
        "fitText",
        "vertAlign",
        "rtl",
        "cs",
        "em",
        "lang",
        "eastAsianLayout",
        "specVanish",
        "oMath",
    ];

    private static int RunPropertyOrder(string name) =>
        Array.IndexOf(RunPropertySequence, name) is var i and >= 0 ? i : RunPropertySequence.Length;

    public static void Validate(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes);
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
            {
                if (
                    zip.Entries.Count > 2000
                    || zip.Entries.Sum(e => e.Length) > 50 * 1024 * 1024
                    || zip.Entries.Any(e => e.FullName.Contains("vbaProject", StringComparison.OrdinalIgnoreCase))
                )
                    throw new ArgumentException("DOCX quá lớn hoặc chứa macro.");
            }
            stream.Position = 0;
            using var doc = WordprocessingDocument.Open(stream, false, new OpenSettings { MaxCharactersInPart = 2_000_000 });
            if (
                doc.DocumentType != WordprocessingDocumentType.Document
                || doc.MainDocumentPart?.Document?.Body is null
                || doc.MainDocumentPart.VbaProjectPart is not null
            )
                throw new ArgumentException("DOCX không có nội dung hợp lệ.");
        }
        catch (ArgumentException)
        {
            throw;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or OpenXmlPackageException or System.Xml.XmlException)
        {
            throw new ArgumentException("Không đọc được DOCX. Kiểm tra định dạng và mật khẩu.");
        }
    }

    private static IEnumerable<(string Location, OpenXmlPartRootElement Root)> Roots(WordprocessingDocument doc)
    {
        var main = doc.MainDocumentPart!;
        yield return ("Nội dung", main.Document!);
        foreach (var part in main.HeaderParts.OrderBy(p => p.Uri.ToString()))
            yield return ("Đầu trang", part.Header!);
        foreach (var part in main.FooterParts.OrderBy(p => p.Uri.ToString()))
            yield return ("Chân trang", part.Footer!);
        if (main.FootnotesPart?.Footnotes is { } footnotes)
            yield return ("Chú thích", footnotes);
        if (main.EndnotesPart?.Endnotes is { } endnotes)
            yield return ("Chú thích cuối", endnotes);
    }

    private static IEnumerable<Text> TextNodes(Paragraph paragraph) =>
        paragraph.Descendants<Text>().Where(text => ReferenceEquals(text.Ancestors<Paragraph>().FirstOrDefault(), paragraph));

    private static readonly Regex ArticleHeading = new(
        @"^(Điều|ĐIỀU|Article|ARTICLE|Chương|CHƯƠNG|Phụ lục|PHỤ LỤC|Mục|MỤC)\s*[\dIVXLC]+\b",
        RegexOptions.Compiled
    );

    /// <summary>A section title of the body: Word heading style / outline level, "Điều N ...", or a short all-caps line
    /// (auto-numbered titles such as "ĐIỀU KHOẢN HỢP ĐỒNG" keep their number outside the text).</summary>
    private static bool IsHeading(Paragraph paragraph, string text)
    {
        var value = text.Trim();
        if (value.Length is < 3 or > 300 || value.Contains("{{"))
            return false;
        var style = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? "";
        if (
            style.StartsWith("Heading", StringComparison.OrdinalIgnoreCase)
            || style.Equals("Title", StringComparison.OrdinalIgnoreCase)
            || paragraph.ParagraphProperties?.OutlineLevel?.Val?.Value is 0 or 1
            || ArticleHeading.IsMatch(value)
        )
            return true;
        return value.Length <= 150
            && value.Any(char.IsLetter)
            && value == value.ToUpperInvariant()
            && !Regex.IsMatch(value, "^(CỘNG HÒA|CỘNG HOÀ|ĐỘC LẬP)");
    }

    private static List<(WordBlock Block, Paragraph Paragraph)> Paragraphs(WordprocessingDocument doc, bool includeImages = false)
    {
        var result = new List<(WordBlock, Paragraph)>();
        var units = new Dictionary<OpenXmlElement, string>();
        var tables = Roots(doc).SelectMany(r => r.Root.Descendants<Table>()).ToList();
        foreach (var (location, root) in Roots(doc))
        foreach (var paragraph in root.Descendants<Paragraph>())
        {
            var text = string.Concat(TextNodes(paragraph).Select(t => t.Text));
            var cell = paragraph.Ancestors<TableCell>().FirstOrDefault();
            var row = cell?.Ancestors<TableRow>().FirstOrDefault();
            var table = row?.Ancestors<Table>().FirstOrDefault();
            var merge = cell?.TableCellProperties?.VerticalMerge;
            var unit = paragraph.Ancestors().Prepend(paragraph).FirstOrDefault(e => e.Parent is Body);
            if (unit != null)
                units.TryAdd(unit, result.Count.ToString());
            result.Add(
                (
                    new(
                        result.Count.ToString(),
                        cell is null ? location : location + " · Ô bảng",
                        text,
                        table is null ? null : tables.IndexOf(table),
                        table is null ? null : table.Elements<TableRow>().ToList().IndexOf(row!),
                        row is null ? null : row.Elements<TableCell>().ToList().IndexOf(cell!),
                        cell?.TableCellProperties?.GridSpan?.Val?.Value ?? 1,
                        merge is null ? null
                            : merge.Val?.Value == MergedCellValues.Restart ? "restart"
                            : "continue",
                        Heading: cell is null && location == "Nội dung" && IsHeading(paragraph, text),
                        BodyUnit: unit == null ? null : units[unit],
                        ClauseTitle: paragraph
                            .Elements<BookmarkStart>()
                            .Any(b => b.Name?.Value?.StartsWith("ConTrackClause_", StringComparison.Ordinal) == true),
                        Align: AlignName(paragraph.ParagraphProperties?.Justification?.Val?.Value),
                        PageBreak: paragraph.ParagraphProperties?.PageBreakBefore is { } pageBreak && (pageBreak.Val?.Value ?? true)
                    ),
                    paragraph
                )
            );
            if (includeImages)
            {
                var images = new List<WordImagePreview>();
                var owner = root.OpenXmlPart;
                var relationships = paragraph
                    .Descendants<A.Blip>()
                    .Select(b => b.Embed?.Value)
                    .Concat(paragraph.Descendants<DocumentFormat.OpenXml.Vml.ImageData>().Select(b => b.RelationshipId?.Value));
                foreach (var id in relationships.Where(id => id is not null).Distinct())
                {
                    if (
                        owner?.TryGetPartById(id!, out var part) == true
                        && part is ImagePart image
                        && image.ContentType is "image/png" or "image/jpeg"
                    )
                    {
                        using var imageStream = image.GetStream();
                        using var data = new MemoryStream();
                        imageStream.CopyTo(data);
                        if (data.Length <= 5 * 1024 * 1024)
                            images.Add(new(image.ContentType, System.Convert.ToBase64String(data.ToArray())));
                    }
                }
                if (images.Count > 0)
                    result[^1] = (result[^1].Item1 with { Images = images }, paragraph);
            }
        }
        return result;
    }

    /// <summary>Takes out lines the contract has nothing to say on (Bên A's empty fields), by block id: a table row whose other cells are
    /// empty goes, a field sharing its row with another (Điện thoại | … | Fax: | …) only loses its text, a line outside a table goes.</summary>
    internal static byte[] DropLines(byte[] bytes, IReadOnlySet<string> ids)
    {
        if (ids.Count == 0)
            return bytes;
        using var stream = new MemoryStream();
        stream.Write(bytes);
        stream.Position = 0;
        using (var doc = WordprocessingDocument.Open(stream, true))
        {
            var chosen = Paragraphs(doc).Where(p => ids.Contains(p.Block.Id)).Select(p => p.Paragraph).ToList();
            foreach (var row in chosen.Select(p => p.Ancestors<TableRow>().FirstOrDefault()).OfType<TableRow>().Distinct().ToList())
            {
                var mine = chosen.Where(p => p.Ancestors<TableRow>().FirstOrDefault() == row).ToList();
                if (row.Descendants<Paragraph>().Except(mine).All(p => p.InnerText.Trim().Length == 0))
                {
                    var table = row.Parent as Table;
                    row.Remove();
                    if (table is not null && !table.Elements<TableRow>().Any())
                        table.Remove();
                }
                else
                    foreach (var text in mine.SelectMany(p => p.Descendants<Text>()))
                        text.Text = "";
            }
            foreach (var paragraph in chosen.Where(p => p.Parent is not null && !p.Ancestors<TableRow>().Any()))
                paragraph.Remove();
        }
        return stream.ToArray();
    }

    public static List<WordBlock> Blocks(byte[] bytes, bool includeImages = false)
    {
        using var stream = new MemoryStream(bytes);
        using var doc = WordprocessingDocument.Open(stream, false);
        return Paragraphs(doc, includeImages).Select(p => p.Block).ToList();
    }

    public static byte[] Edit(
        byte[] bytes,
        IReadOnlyList<WordBlock> blocks,
        IReadOnlyList<WordTable>? tables = null,
        IReadOnlyList<WordContent>? additions = null,
        IReadOnlyList<WordBodyEntry>? bodyOrder = null,
        IReadOnlyList<WordTableRowAddition>? rows = null,
        IReadOnlyList<WordTableLayout>? layouts = null
    )
    {
        using var stream = new MemoryStream();
        stream.Write(bytes);
        stream.Position = 0;
        using (var doc = WordprocessingDocument.Open(stream, true))
        {
            var paragraphs = Paragraphs(doc);
            // The tables and rows as the editor numbered them (WordBlock.TableId / Row), before rows are added or removed.
            var originalTables = Roots(doc).SelectMany(r => r.Root.Descendants<Table>()).ToList();
            var originalRows = originalTables.Select(t => t.Elements<TableRow>().ToList()).ToList();
            if (
                blocks.Count != paragraphs.Count
                || blocks.Select(b => b.Id).Distinct().Count() != blocks.Count
                || blocks.Sum(b => b.Text.Length) > 100000
            )
                throw new ArgumentException("Danh sách đoạn văn không khớp với file.");
            var sizeBookmarkId = Roots(doc)
                .SelectMany(r => r.Root.Descendants<BookmarkStart>())
                .Select(b => int.TryParse(b.Id, out var id) ? id : 0)
                .DefaultIfEmpty()
                .Max();
            for (var i = 0; i < paragraphs.Count; i++)
            {
                if (blocks[i].Id != paragraphs[i].Block.Id || blocks[i].Text.Length > 20000)
                    throw new ArgumentException("Đoạn văn không hợp lệ.");
                Replace(paragraphs[i].Paragraph, paragraphs[i].Block.Text, blocks[i].Text);
                if (blocks[i].Formatting is { Count: > 0 } changes)
                    ApplyTextFormatting(paragraphs[i].Paragraph, blocks[i].Text.Length, changes, ref sizeBookmarkId);
                ApplyLayout(paragraphs[i].Paragraph, paragraphs[i].Block, blocks[i]);
            }
            var addedRows = AddTableRows(paragraphs, rows ?? [], blocks.Sum(b => (long)b.Text.Length));
            if (bodyOrder != null)
            {
                var body = doc.MainDocumentPart!.Document!.Body!;
                var units = paragraphs
                    .Where(p => p.Block.Id == p.Block.BodyUnit)
                    .ToDictionary(p => p.Block.Id, p => p.Paragraph.Ancestors().Prepend(p.Paragraph).First(e => e.Parent == body));
                if (
                    bodyOrder.Count > 2200
                    || bodyOrder.Any(e => e is null)
                    || bodyOrder.Select(x => x.Id).Distinct().Count() != bodyOrder.Count
                )
                    throw new ArgumentException("Thứ tự nội dung Word không hợp lệ.");
                var entries = new List<OpenXmlElement>();
                var format = paragraphs.FirstOrDefault(p => p.Block.BodyUnit != null && p.Block.TableId == null).Paragraph
                    ?? new Paragraph();
                var bookmarkId = body.Descendants<BookmarkStart>()
                    .Select(b => int.TryParse(b.Id, out var id) ? id : 0)
                    .DefaultIfEmpty()
                    .Max();
                if (bodyOrder.Sum(e => (long)(e.Text?.Length ?? 0)) + blocks.Sum(b => (long)b.Text.Length) > 100000)
                    throw new ArgumentException("Nội dung quá dài.");
                foreach (var entry in bodyOrder)
                {
                    if (units.TryGetValue(entry.Id, out var node))
                    {
                        entries.Add(node);
                        if (node is Paragraph p)
                            format = p;
                    }
                    else
                    {
                        if (!Guid.TryParse(entry.Id, out _) || entry.Text == null || entry.Text.Length > 20000)
                            throw new ArgumentException("Đoạn Word mới không hợp lệ.");
                        var created = InheritParagraph(format, entry.Text, entry.Heading);
                        if (entry.Heading && Regex.IsMatch(entry.Text, @"^\s*phụ\s+lục", RegexOptions.IgnoreCase))
                            created.ParagraphProperties!.PageBreakBefore = new PageBreakBefore();
                        if (entry.Align is not null)
                            ApplyLayout(created, new WordBlock(entry.Id, "", ""), new WordBlock(entry.Id, "", "", Align: entry.Align));
                        entries.Add(created);
                        paragraphs.Add((new WordBlock(entry.Id, "Nội dung", entry.Text, BodyUnit: entry.Id), created));
                    }
                    if (
                        entry.Heading
                        && entries[^1] is Paragraph heading
                        && !heading
                            .Elements<BookmarkStart>()
                            .Any(b => b.Name?.Value?.StartsWith("ConTrackClause_", StringComparison.Ordinal) == true)
                    )
                    {
                        var mark = (++bookmarkId).ToString();
                        heading.Append(new BookmarkStart { Id = mark, Name = "ConTrackClause_" + mark }, new BookmarkEnd { Id = mark });
                    }
                }
                // Keep unsupported body elements (e.g. bookmarks) and terminal section properties in their original slots.
                var slots = body
                    .ChildElements.Where(units.ContainsValue)
                    .ToList()
                    .Select(n =>
                    {
                        var marker = new Paragraph();
                        n.InsertBeforeSelf(marker);
                        n.Remove();
                        return marker;
                    })
                    .ToList();
                for (var i = 0; i < entries.Count; i++)
                {
                    if (slots.Count != 0)
                        slots[Math.Min(i, slots.Count - 1)].InsertBeforeSelf(entries[i]);
                    else
                        body.InsertBefore(entries[i], body.Elements<SectionProperties>().LastOrDefault());
                }
                foreach (var slot in slots)
                    slot.Remove();
            }
            tables ??= [];
            if (
                tables.Count > 20
                || tables.Any(t => t is null || string.IsNullOrWhiteSpace(t.Id))
                || tables.Select(t => t.Id).Distinct().Count() != tables.Count
            )
                throw new ArgumentException("Tối đa 20 bảng mới, mỗi bảng cần mã riêng.");
            var anchors = new Dictionary<string, OpenXmlElement>();
            var pending = new List<(string Anchor, long Order, OpenXmlElement Node)>();
            var addedLength = 0;
            foreach (var table in tables)
            {
                var source = paragraphs.FirstOrDefault(p => p.Block.Id == table.AfterBlockId).Paragraph;
                if (source is null || source.Ancestors<Body>().FirstOrDefault() is null)
                    throw new ArgumentException("Chỉ chèn bảng tại vị trí trong nội dung chính.");
                if (
                    table.Rows is null
                    || table.Rows.Count is < 1 or > 50
                    || table.Rows.Any(r =>
                        r is null
                        || r.Count is < 1 or > 12
                        || r.Any(c => c is null || c.Text is null || c.Text.Length > 20000 || c.ColSpan is < 1 or > 12)
                    )
                )
                    throw new ArgumentException("Bảng cần 1–50 hàng và 1–12 cột hợp lệ.");
                var columns = table.Rows[0].Sum(c => c.ColSpan);
                if (columns > 12 || table.Rows.Any(r => r.Sum(c => c.ColSpan) != columns))
                    throw new ArgumentException("Số cột và ô gộp giữa các hàng không khớp.");
                if (
                    table.ColumnWidths is { } relative
                        && (relative.Count != columns || relative.Any(w => !double.IsFinite(w) || w < 0) || relative.Sum() <= 0)
                    || table.RowHeights is { } heights && (heights.Count > table.Rows.Count || heights.Any(h => h is < 0 or > 20000))
                )
                    throw new ArgumentException("Độ rộng cột hoặc chiều cao hàng của bảng mới không hợp lệ.");
                addedLength += table.Rows.Sum(r => r.Sum(c => c.Text.Length));
                if (addedLength + blocks.Sum(b => b.Text.Length) > 100000)
                    throw new ArgumentException("Nội dung mẫu vượt quá giới hạn.");
                var value = table.Borders ? BorderValues.Single : BorderValues.Nil;
                var created = new Table(
                    new TableProperties(
                        new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct },
                        new TableBorders(
                            new TopBorder { Val = value, Size = 4 },
                            new LeftBorder { Val = value, Size = 4 },
                            new BottomBorder { Val = value, Size = 4 },
                            new RightBorder { Val = value, Size = 4 },
                            new InsideHorizontalBorder { Val = value, Size = 4 },
                            new InsideVerticalBorder { Val = value, Size = 4 }
                        )
                    ),
                    new TableGrid(Enumerable.Range(0, columns).Select(_ => new GridColumn { Width = (9000 / columns).ToString() }))
                );
                foreach (var cells in table.Rows)
                {
                    var row = new TableRow();
                    foreach (var cell in cells)
                    {
                        var element = new TableCell(new TableCellProperties(new GridSpan { Val = cell.ColSpan }));
                        element.Append(
                            cell.Text.Split('\n')
                                .Select(line => new Paragraph(
                                    new Run(TextFont(source), new Text(line) { Space = SpaceProcessingModeValues.Preserve })
                                ))
                        );
                        row.Append(element);
                    }
                    if (
                        table.RowHeights is { } rowHeights
                        && created.Elements<TableRow>().Count() < rowHeights.Count
                        && rowHeights[created.Elements<TableRow>().Count()] > 0
                    )
                        SetRowHeight(row, rowHeights[created.Elements<TableRow>().Count()]);
                    created.Append(row);
                }
                if (table.ColumnWidths is { } dragged)
                    SetColumnWidths(created, dragged.Select(w => (int)Math.Round(9000 * w / dragged.Sum())).ToList(), 9000);
                pending.Add((table.AfterBlockId, table.Order, created));
            }
            additions ??= [];
            if (
                additions.Count > 50
                || additions.Any(a => a is null || string.IsNullOrWhiteSpace(a.Id))
                || additions.Select(a => a.Id).Distinct().Count() != additions.Count
            )
                throw new ArgumentException("Tối đa 50 nội dung chèn thêm, mỗi nội dung cần mã riêng.");
            long imageBytes = 0;
            uint drawingId =
                doc.MainDocumentPart!.Document!.Descendants<DW.DocProperties>().Select(p => p.Id?.Value ?? 0).DefaultIfEmpty().Max() + 1;
            foreach (var item in additions)
            {
                var formatSource = paragraphs.FirstOrDefault(p => p.Block.Id == item.AfterBlockId).Paragraph;
                if (formatSource is null || formatSource.Ancestors<Body>().FirstOrDefault() is null)
                    throw new ArgumentException("Chọn vị trí chèn trong nội dung chính.");
                if (item.Title is null || item.Text is null || item.Title.Length > 500 || item.Text.Length > 20000)
                    throw new ArgumentException("Tiêu đề hoặc nội dung chèn thêm quá dài.");
                addedLength += item.Title.Length + item.Text.Length;
                if (addedLength + blocks.Sum(b => b.Text.Length) > 100000)
                    throw new ArgumentException("Nội dung mẫu vượt quá giới hạn.");
                if (item.Kind is "clause" or "paragraph" or "definition" or "appendix")
                {
                    if (item.Kind != "paragraph")
                    {
                        var title = InheritParagraph(formatSource, item.Title, true);
                        // An appendix starts on its own page.
                        if (item.Kind == "appendix")
                            title.ParagraphProperties!.PageBreakBefore = new PageBreakBefore();
                        pending.Add((item.AfterBlockId, item.Order, title));
                    }
                    foreach (var line in item.Text.Split('\n'))
                        pending.Add((item.AfterBlockId, item.Order, InheritParagraph(formatSource, line)));
                }
                else if (item.Kind == "image")
                {
                    var image = Decode(item.ImageBase64 ?? "");
                    imageBytes += image.Length;
                    if (image.Length > 5 * 1024 * 1024 || imageBytes > 10 * 1024 * 1024)
                        throw new ArgumentException("Mỗi ảnh tối đa 5 MB, tổng ảnh mới tối đa 10 MB.");
                    var (mime, width, height) = ImageDimensions(image);
                    if (item.WidthCm is < 1 or > 16 || item.Align is not ("left" or "center" or "right"))
                        throw new ArgumentException("Chiều rộng ảnh phải từ 1 đến 16 cm và chọn căn lề hợp lệ.");
                    long cx = (long)(item.WidthCm * 360000),
                        cy = cx * height / width;
                    if (cy > 24 * 360000)
                    {
                        cx = cx * (24 * 360000) / cy;
                        cy = 24 * 360000;
                    }
                    var main = doc.MainDocumentPart!;
                    var relationshipId = "rIdConTrack" + System.Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(item.Id)))[..24];
                    var part = main.AddImagePart(mime, relationshipId);
                    using (var imageStream = new MemoryStream(image))
                        part.FeedData(imageStream);
                    var pic = new PIC.Picture(
                        new PIC.NonVisualPictureProperties(
                            new PIC.NonVisualDrawingProperties { Id = drawingId, Name = "Ảnh chèn thêm" },
                            new PIC.NonVisualPictureDrawingProperties()
                        ),
                        new PIC.BlipFill(new A.Blip { Embed = main.GetIdOfPart(part) }, new A.Stretch(new A.FillRectangle())),
                        new PIC.ShapeProperties(
                            new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = cx, Cy = cy }),
                            new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle }
                        )
                    );
                    var drawing = new Drawing(
                        new DW.Inline(
                            new DW.Extent { Cx = cx, Cy = cy },
                            new DW.DocProperties
                            {
                                Id = drawingId++,
                                Name = "Ảnh chèn thêm",
                                Description = item.Title,
                            },
                            new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
                            new A.Graphic(new A.GraphicData(pic) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" })
                        )
                    );
                    var align =
                        item.Align == "left" ? JustificationValues.Left
                        : item.Align == "right" ? JustificationValues.Right
                        : JustificationValues.Center;
                    pending.Add(
                        (
                            item.AfterBlockId,
                            item.Order,
                            new Paragraph(new ParagraphProperties(new Justification { Val = align }), new Run(drawing))
                        )
                    );
                    if (!string.IsNullOrWhiteSpace(item.Title))
                    {
                        var caption = InheritParagraph(formatSource, item.Title);
                        caption.ParagraphProperties!.RemoveAllChildren<NumberingProperties>();
                        caption.ParagraphProperties.Justification = new Justification { Val = align };
                        pending.Add((item.AfterBlockId, item.Order, caption));
                    }
                }
                else
                    throw new ArgumentException("Loại nội dung chèn thêm không hợp lệ.");
            }
            foreach (var item in pending.OrderBy(p => p.Order))
            {
                var source = paragraphs.FirstOrDefault(p => p.Block.Id == item.Anchor).Paragraph;
                if (source is null || source.Ancestors<Body>().FirstOrDefault() is null)
                    throw new ArgumentException("Chọn vị trí chèn trong nội dung chính.");
                OpenXmlElement anchor = source.Ancestors<Table>().LastOrDefault() ?? (OpenXmlElement)source;
                // Several additions at the same position keep their submitted order.
                var key = paragraphs.First(p => ReferenceEquals(p.Paragraph, source)).Block.Id;
                if (anchors.TryGetValue(key, out var previous))
                    anchor = previous;
                anchor.InsertAfterSelf(item.Node);
                anchors[key] = item.Node;
            }
            // Last: removing rows and columns must not move what was inserted next to them.
            ApplyTableLayouts(originalTables, originalRows, addedRows, layouts ?? []);
            AlignAmountCells(doc);
        }
        return StablePackage(stream.ToArray());
    }

    private static int Span(TableCell cell) => Math.Max(1, cell.TableCellProperties?.GridSpan?.Val?.Value ?? 1);

    /// <summary>Rows and grid columns removed, column widths and minimum row heights, as set by dragging in the editor.</summary>
    private static void ApplyTableLayouts(
        List<Table> tables,
        List<List<TableRow>> rows,
        Dictionary<string, TableRow> addedRows,
        IReadOnlyList<WordTableLayout> layouts
    )
    {
        if (
            layouts.Count > 100
            || layouts.Any(l => l is null || l.TableId < 0 || l.TableId >= tables.Count)
            || layouts.Select(l => l.TableId).Distinct().Count() != layouts.Count
        )
            throw new ArgumentException("Bố cục bảng không hợp lệ.");
        foreach (var layout in layouts)
        {
            var table = tables[layout.TableId];
            var tableRows = rows[layout.TableId];
            var grid = table.GetFirstChild<TableGrid>();
            var gridWidths = grid?.Elements<GridColumn>().Select(g => double.TryParse(g.Width?.Value, out var w) ? w : 0).ToList() ?? [];
            var columns = Math.Max(gridWidths.Count, tableRows.Select(r => r.Elements<TableCell>().Sum(Span)).DefaultIfEmpty(0).Max());
            var deletedRows = (layout.DeletedRows ?? []).Distinct().Order().ToList();
            var deletedColumns = (layout.DeletedColumns ?? []).ToHashSet();
            var inserted = (layout.InsertedColumns ?? []).Select((column, index) => (Column: column, Index: index)).ToList();
            if (
                deletedRows.Any(r => r < 0 || r >= tableRows.Count)
                || deletedColumns.Any(c => c < 0 || c >= columns)
                || layout.ColumnWidths is { } widths && (widths.Count != columns || widths.Any(w => !double.IsFinite(w) || w < 0))
                || (layout.RowHeights ?? []).Any(h => h.Key < 0 || h.Key >= tableRows.Count || h.Value is < 0 or > 20000)
                || inserted.Count > 20
                || inserted.Any(i =>
                    i.Column is null
                    || i.Column.After < -1
                    || i.Column.After >= columns
                    || i.Column.Width is { } width && (!double.IsFinite(width) || width < 0)
                    || i.Column.Texts is { } texts && (texts.Count > 500 || texts.Values.Any(t => t is null || t.Length > 20000))
                )
            )
                throw new ArgumentException("Bố cục bảng không hợp lệ.");
            var kept = Enumerable.Range(0, columns).Where(c => !deletedColumns.Contains(c)).ToList();

            // Every row or every column removed: the table goes.
            if (deletedRows.Count == tableRows.Count || kept.Count == 0)
            {
                var parent = table.Parent;
                table.Remove();
                if (parent is TableCell cell && !cell.Elements<Paragraph>().Any())
                    cell.AppendChild(new Paragraph());
                continue;
            }
            // Which row each text of an added column goes to: the row index, or the id of a row added in the editor.
            var rowKeys = tableRows.Select((row, index) => (row, key: index.ToString())).ToDictionary(x => x.row, x => x.key);
            foreach (var (id, row) in addedRows)
                rowKeys.TryAdd(row, id);

            foreach (var (index, height) in layout.RowHeights ?? [])
                SetRowHeight(tableRows[index], height);

            // A merged cell starting in a removed row now starts in the row below it.
            foreach (var index in deletedRows)
            {
                var cells = tableRows[index].Elements<TableCell>().ToList();
                var next = index + 1 < tableRows.Count ? tableRows[index + 1].Elements<TableCell>().ToList() : [];
                for (var i = 0; i < cells.Count && i < next.Count; i++)
                    if (
                        cells[i].TableCellProperties?.VerticalMerge?.Val?.Value == MergedCellValues.Restart
                        && next[i].TableCellProperties?.VerticalMerge is { } below
                    )
                        below.Val = MergedCellValues.Restart;
            }
            foreach (var index in deletedRows)
                tableRows[index].Remove();

            if (deletedColumns.Count > 0)
            {
                foreach (var row in table.Elements<TableRow>().ToList())
                {
                    var at = row.TableRowProperties?.GetFirstChild<GridBefore>()?.Val?.Value ?? 0;
                    foreach (var cell in row.Elements<TableCell>().ToList())
                    {
                        var span = Span(cell);
                        var removed = Enumerable.Range(at, span).Count(deletedColumns.Contains);
                        at += span;
                        if (removed == span)
                            cell.Remove();
                        else if (removed > 0)
                            SetSpan(cell, span - removed);
                    }
                    if (!row.Elements<TableCell>().Any())
                        row.Remove();
                }
            }

            // Added columns go in once others are removed: their place counts the columns kept before them.
            int Boundary(WordTableColumnInsertion column) => kept.Count(c => c <= column.After);
            foreach (var (column, _) in inserted.OrderByDescending(i => i.Column.After).ThenByDescending(i => i.Index))
            {
                var boundary = Boundary(column);
                foreach (var row in table.Elements<TableRow>().ToList())
                {
                    var cells = row.Elements<TableCell>().ToList();
                    if (cells.Count == 0)
                        continue;
                    var at = row.TableRowProperties?.GetFirstChild<GridBefore>()?.Val?.Value ?? 0;
                    TableCell? before = null,
                        across = null;
                    foreach (var cell in cells)
                    {
                        var span = Span(cell);
                        if (at < boundary && boundary < at + span)
                        {
                            across = cell;
                            break;
                        }
                        if (at + span <= boundary)
                            before = cell;
                        at += span;
                    }
                    // A merged cell the new column falls inside spans it too.
                    if (across != null)
                    {
                        SetSpan(across, Span(across) + 1);
                        continue;
                    }
                    var added = (TableCell)(before ?? cells[0]).CloneNode(true);
                    if (added.TableCellProperties is { } properties)
                    {
                        properties.GridSpan = null;
                        properties.VerticalMerge = null;
                    }
                    FillCell(added, column.Texts?.GetValueOrDefault(rowKeys.GetValueOrDefault(row, "")) ?? "");
                    if (before != null)
                        before.InsertAfterSelf(added);
                    else
                        cells[0].InsertBeforeSelf(added);
                }
            }

            // Widths: as dragged, or after removing or adding columns the columns share the table's width as before.
            var relative = layout.ColumnWidths
                ?? ((deletedColumns.Count > 0 || inserted.Count > 0) && gridWidths.Count == columns ? gridWidths : null);
            if (relative is null && inserted.Count == 0)
                continue;
            relative ??= Enumerable.Repeat(1.0, columns).ToList();
            var keptWidths = kept.Select(c => relative[c]).Where(w => w > 0).ToList();
            var average = keptWidths.Count > 0 ? keptWidths.Average() : 1;
            var order = new List<double>();
            var placed = inserted.OrderBy(i => i.Column.After).ThenBy(i => i.Index).ToList();
            for (var k = 0; k <= kept.Count; k++)
            {
                order.AddRange(
                    placed.Where(i => Boundary(i.Column) == k).Select(i => i.Column.Width is double width and > 0 ? width : average)
                );
                if (k < kept.Count)
                    order.Add(relative[kept[k]]);
            }
            var total =
                table.GetFirstChild<TableProperties>()?.TableWidth is { Type.Value: var type, Width.Value: var w }
                && type == TableWidthUnitValues.Dxa
                && double.TryParse(w, out var dxa)
                && dxa > 0
                    ? dxa
                : gridWidths.Sum() > 0 ? gridWidths.Sum()
                : 9000;
            var sum = order.Sum();
            var twips = order.Select(x => (int)Math.Round(total * (sum > 0 ? x / sum : 1.0 / order.Count))).ToList();
            SetColumnWidths(table, twips, (int)total);
        }
    }

    private static void SetSpan(TableCell cell, int span)
    {
        var properties = cell.TableCellProperties ??= new TableCellProperties();
        if (span <= 1)
            properties.GridSpan = null;
        else
            properties.GridSpan = new GridSpan { Val = span };
    }

    private static void SetRowHeight(TableRow row, int twips)
    {
        var properties = row.TableRowProperties ??= new TableRowProperties();
        properties.RemoveAllChildren<TableRowHeight>();
        if (twips > 0)
            properties.AddChild(new TableRowHeight { Val = (uint)twips, HeightType = HeightRuleValues.AtLeast }, false);
    }

    /// <summary>A fixed layout with these grid widths (twips); every cell takes the width of the columns it spans.</summary>
    private static void SetColumnWidths(Table table, IReadOnlyList<int> twips, int total)
    {
        var properties = table.GetFirstChild<TableProperties>() ?? table.PrependChild(new TableProperties());
        properties.TableWidth = new TableWidth { Width = total.ToString(), Type = TableWidthUnitValues.Dxa };
        properties.TableLayout = new TableLayout { Type = TableLayoutValues.Fixed };
        var grid = table.GetFirstChild<TableGrid>() ?? properties.InsertAfterSelf(new TableGrid());
        grid.RemoveAllChildren<GridColumn>();
        foreach (var width in twips)
            grid.Append(new GridColumn { Width = width.ToString() });
        foreach (var row in table.Elements<TableRow>())
        {
            var at = row.TableRowProperties?.GetFirstChild<GridBefore>()?.Val?.Value ?? 0;
            foreach (var cell in row.Elements<TableCell>())
            {
                var span = Span(cell);
                var width = Enumerable.Range(at, span).Where(i => i < twips.Count).Sum(i => twips[i]);
                at += span;
                (cell.TableCellProperties ??= new TableCellProperties()).TableCellWidth = new TableCellWidth
                {
                    Width = width.ToString(),
                    Type = TableWidthUnitValues.Dxa,
                };
            }
        }
    }

    private static readonly Regex AmountText = new(@"^\d[\d.,\s]*(%|vn[đd]|đ)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ItemsHeader = new(@"số\s*lượng|đơn\s*giá|thành\s*tiền", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// In an items table (a header with "Số lượng", "Đơn giá" or "Thành tiền"), numbers sit at the right edge of their cell without
    /// the indent some Word files give them, and at the same height as the row's first cell, so every row lines up.
    /// </summary>
    private static void AlignAmountCells(WordprocessingDocument doc)
    {
        foreach (var table in doc.MainDocumentPart!.Document!.Body!.Descendants<Table>())
        {
            var tableRows = table.Elements<TableRow>().ToList();
            var header = tableRows.FindIndex(r => r.Elements<TableCell>().Count(c => ItemsHeader.IsMatch(c.InnerText)) >= 2);
            if (header < 0)
                continue;
            foreach (var row in tableRows.Skip(header + 1))
            {
                var spacing = row.Elements<TableCell>()
                    .FirstOrDefault()
                    ?.Elements<Paragraph>()
                    .FirstOrDefault()
                    ?.ParagraphProperties?.SpacingBetweenLines;
                foreach (var cell in row.Elements<TableCell>().Skip(1))
                {
                    if (!AmountText.IsMatch(cell.InnerText.Trim()))
                        continue;
                    foreach (var paragraph in cell.Elements<Paragraph>())
                    {
                        var properties = paragraph.ParagraphProperties ??= new ParagraphProperties();
                        properties.Indentation = new Indentation
                        {
                            Start = "0",
                            End = "0",
                            FirstLine = "0",
                        };
                        properties.Justification = new Justification { Val = JustificationValues.Right };
                        if (spacing != null)
                            properties.SpacingBetweenLines = (SpacingBetweenLines)spacing.CloneNode(true);
                    }
                }
            }
        }
    }

    /// <summary>
    /// A blank contract to write from scratch: national motto, title, the two parties, a few numbered clauses and a
    /// signature table that prints each signer's name. Bên A lines are "Label: value" so the draft editor refills them.
    /// </summary>
    public static byte[] Blank()
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.AddNewPart<StyleDefinitionsPart>().Styles = new Styles(
                new DocDefaults(
                    new RunPropertiesDefault(
                        new RunPropertiesBaseStyle(
                            ContractFonts(DraftContent.ContractFont),
                            new FontSize { Val = "26" },
                            new FontSizeComplexScript { Val = "26" }
                        )
                    ),
                    new ParagraphPropertiesDefault(
                        new ParagraphPropertiesBaseStyle(
                            new SpacingBetweenLines
                            {
                                After = "120",
                                Line = "276",
                                LineRule = LineSpacingRuleValues.Auto,
                            }
                        )
                    )
                )
            );
            Paragraph Line(string text, bool bold = false, JustificationValues? align = null)
            {
                var run = new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
                if (bold)
                    run.PrependChild(new RunProperties(new Bold()));
                return new Paragraph(new ParagraphProperties(new Justification { Val = align ?? JustificationValues.Both }), run);
            }
            TableCell Cell(params Paragraph[] lines) =>
                new([new TableCellProperties(new TableCellWidth { Width = "2500", Type = TableWidthUnitValues.Pct }), .. lines]);
            var none = BorderValues.Nil;
            var signatures = new Table(
                new TableProperties(
                    new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct },
                    new TableBorders(
                        new TopBorder { Val = none },
                        new LeftBorder { Val = none },
                        new BottomBorder { Val = none },
                        new RightBorder { Val = none },
                        new InsideHorizontalBorder { Val = none },
                        new InsideVerticalBorder { Val = none }
                    )
                ),
                new TableGrid(new GridColumn { Width = "4500" }, new GridColumn { Width = "4500" }),
                new TableRow(
                    Cell(
                        Line("ĐẠI DIỆN BÊN A", true, JustificationValues.Center),
                        Line("(Ký, ghi rõ họ tên)", false, JustificationValues.Center),
                        Line("", false, JustificationValues.Center),
                        Line("", false, JustificationValues.Center),
                        Line("{{CUSTOMER_CONTACT_NAME}}", true, JustificationValues.Center)
                    ),
                    Cell(
                        Line("ĐẠI DIỆN BÊN B", true, JustificationValues.Center),
                        Line("(Ký, ghi rõ họ tên, đóng dấu)", false, JustificationValues.Center),
                        Line("", false, JustificationValues.Center),
                        Line("", false, JustificationValues.Center),
                        Line("Họ và tên: ..............................", true, JustificationValues.Center)
                    )
                )
            );
            main.Document = new Document(
                new Body(
                    Line("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", true, JustificationValues.Center),
                    Line("Độc lập - Tự do - Hạnh phúc", true, JustificationValues.Center),
                    Line("HỢP ĐỒNG", true, JustificationValues.Center),
                    Line("Số: {{CONTRACT_NUMBER}}", false, JustificationValues.Center),
                    Line("Căn cứ:"),
                    Line("- Bộ luật Dân sự số 91/2015/QH13 ngày 24/11/2015;"),
                    Line("Hôm nay, chúng tôi gồm:"),
                    Line("Bên A: {{CUSTOMER_COMPANY}}", true),
                    Line("Địa chỉ: {{CUSTOMER_ADDRESS}}"),
                    Line("Mã số thuế: {{CUSTOMER_TAX_CODE}}"),
                    Line("Điện thoại: {{CUSTOMER_CONTACT_PHONE}}"),
                    Line("Đại diện: {{CUSTOMER_CONTACT_NAME}}"),
                    // Bên B is typed into the template once: a hand-written template fills only Bên A and the computed values.
                    Line("Bên B: ", true),
                    Line("Địa chỉ: "),
                    Line("Mã số thuế: "),
                    Line("Đại diện: "),
                    Line("Điều 1: Nội dung hợp đồng", true),
                    Line(""),
                    Line("Điều 2: Giá trị hợp đồng và thanh toán", true),
                    Line("{{ITEM_LIST}}"),
                    Line("Tổng giá trị hợp đồng (đã gồm VAT): {{TOTAL_AMOUNT}} VND."),
                    Line("Lịch thanh toán: {{PAYMENT_SCHEDULE}}."),
                    Line("Điều 3: Hiệu lực hợp đồng", true),
                    Line("Hợp đồng có hiệu lực từ ngày {{EFFECTIVE_DATE}} đến ngày {{EXPIRE_DATE}}."),
                    signatures,
                    new SectionProperties(
                        new PageSize { Width = 11906, Height = 16838 },
                        new PageMargin
                        {
                            Top = 1134,
                            Bottom = 1134,
                            Left = 1701,
                            Right = 1134,
                            Header = 708,
                            Footer = 708,
                            Gutter = 0,
                        }
                    )
                )
            );
        }
        return stream.ToArray();
    }

    /// <summary>
    /// The Word a contract made without a Word template starts from: the template's terms become free text typed in OnlyOffice.
    /// Bên A lists every line of its block ("Label: {{KEY}}", which FillParty fills), Bên B the company's party fields, an items
    /// table ReadItemsTable reads (STT | Tên | Đơn vị | Số lượng | Đơn giá | Thành tiền, then Cộng / VAT / Tổng cộng / Bằng chữ)
    /// and the two signers' names. Only keys of PartyFields and computed values, so the draft's checks accept it.
    /// </summary>
    public static byte[] BlankContract()
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.AddNewPart<StyleDefinitionsPart>().Styles = new Styles(
                new DocDefaults(
                    new RunPropertiesDefault(
                        new RunPropertiesBaseStyle(
                            ContractFonts(DraftContent.ContractFont),
                            new FontSize { Val = "26" },
                            new FontSizeComplexScript { Val = "26" }
                        )
                    ),
                    new ParagraphPropertiesDefault(
                        new ParagraphPropertiesBaseStyle(
                            new SpacingBetweenLines
                            {
                                After = "120",
                                Line = "276",
                                LineRule = LineSpacingRuleValues.Auto,
                            }
                        )
                    )
                )
            );
            Paragraph Line(string text, bool bold = false, JustificationValues? align = null)
            {
                var run = new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
                if (bold)
                    run.PrependChild(new RunProperties(new Bold()));
                return new Paragraph(new ParagraphProperties(new Justification { Val = align ?? JustificationValues.Both }), run);
            }
            var none = BorderValues.Nil;
            TableBorders Borders(BorderValues v) =>
                new(
                    new TopBorder { Val = v, Size = 4 },
                    new LeftBorder { Val = v, Size = 4 },
                    new BottomBorder { Val = v, Size = 4 },
                    new RightBorder { Val = v, Size = 4 },
                    new InsideHorizontalBorder { Val = v, Size = 4 },
                    new InsideVerticalBorder { Val = v, Size = 4 }
                );
            TableCell Cell(int width, params Paragraph[] lines) =>
                new([new TableCellProperties(new TableCellWidth { Width = width.ToString(), Type = TableWidthUnitValues.Dxa }), .. lines]);
            int[] widths = [600, 3100, 1000, 1000, 1500, 1800];
            TableRow Row(bool bold, params string[] cells) =>
                new(
                    cells.Select(
                        (text, i) => Cell(widths[i], Line(text, bold, i == 1 ? JustificationValues.Left : JustificationValues.Center))
                    )
                );
            var items = new Table(
                new TableProperties(new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct }, Borders(BorderValues.Single)),
                new TableGrid(widths.Select(w => new GridColumn { Width = w.ToString() })),
                Row(true, "STT", "Tên sản phẩm, dịch vụ", "Đơn vị", "Số lượng", "Đơn giá", "Thành tiền"),
                Row(false, "1", "", "", "1", "", ""),
                Row(false, "Cộng", "", "", "", "", ""),
                Row(false, "Thuế VAT", "", "", "", "", ""),
                Row(true, "Tổng cộng", "", "", "", "", ""),
                Row(false, "Bằng chữ", "", "", "", "", "")
            );
            // Bên A / Bên B laid out like the BA SAO contract: a borderless, indented table, label | value across the row
            // (Điện thoại | value | Fax: | value), values vertically centred, tight line spacing.
            int[] partyWidths = [1721, 3060, 709, 3161];
            TableCell PartyCell(int first, int span, string text, bool bold = false)
            {
                var props = new TableCellProperties(
                    new TableCellWidth { Width = partyWidths.Skip(first).Take(span).Sum().ToString(), Type = TableWidthUnitValues.Dxa }
                );
                if (span > 1)
                    props.Append(new GridSpan { Val = span });
                props.Append(new TableCellVerticalAlignment { Val = TableVerticalAlignmentValues.Center });
                var run = new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
                if (bold)
                    run.PrependChild(new RunProperties(new Bold()));
                return new TableCell(
                    props,
                    new Paragraph(
                        new ParagraphProperties(
                            new SpacingBetweenLines
                            {
                                Before = "0",
                                After = "72",
                                Line = "312",
                                LineRule = LineSpacingRuleValues.Auto,
                            },
                            new Justification { Val = JustificationValues.Left }
                        ),
                        run
                    )
                );
            }
            TableRow PartyRow(params TableCell[] cells) =>
                new([new TableRowProperties(new TableRowHeight { Val = 302, HeightType = HeightRuleValues.AtLeast }), .. cells]);
            TableRow Pair(string label, string value, bool bold = false) => PartyRow(PartyCell(0, 1, label), PartyCell(1, 3, value, bold));
            Table Party(params TableRow[] rows) =>
                new([
                    new TableProperties(
                        new TableWidth { Width = "8651", Type = TableWidthUnitValues.Dxa },
                        new TableIndentation { Width = 817, Type = TableWidthUnitValues.Dxa },
                        Borders(none),
                        new TableLayout { Type = TableLayoutValues.Fixed }
                    ),
                    new TableGrid(partyWidths.Select(w => new GridColumn { Width = w.ToString() })),
                    .. rows,
                ]);
            var partyA = Party(
                Pair("Địa chỉ", ""),
                PartyRow(PartyCell(0, 1, "Điện thoại"), PartyCell(1, 1, ""), PartyCell(2, 1, "Fax:"), PartyCell(3, 1, "")),
                Pair("Mã số thuế", ""),
                Pair("Đại diện", "", true),
                Pair("Chức vụ", "", true),
                Pair("Tài khoản số", ""),
                Pair("Tại ngân hàng", ""),
                Pair("Email", "")
            );
            var partyB = Party(
                Pair("Địa chỉ", "{{PROVIDER_ADDRESS}}"),
                PartyRow(
                    PartyCell(0, 1, "Điện thoại"),
                    PartyCell(1, 1, "{{PROVIDER_PHONE}}"),
                    PartyCell(2, 1, "Fax:"),
                    PartyCell(3, 1, "{{PROVIDER_FAX}}")
                ),
                Pair("Mã số thuế", "{{PROVIDER_TAX_CODE}}"),
                Pair("Đại diện", "{{PROVIDER_REPRESENTATIVE_NAME}}", true),
                Pair("Chức vụ", "{{PROVIDER_REPRESENTATIVE_TITLE}}", true),
                Pair("Tài khoản số", "{{PROVIDER_BANK_ACCOUNT_NUMBER}}"),
                Pair("Tại ngân hàng", "{{PROVIDER_BANK_NAME}}")
            );
            TableCell Signer(params Paragraph[] lines) =>
                new([new TableCellProperties(new TableCellWidth { Width = "2500", Type = TableWidthUnitValues.Pct }), .. lines]);
            var signatures = new Table(
                new TableProperties(new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct }, Borders(none)),
                new TableGrid(new GridColumn { Width = "4500" }, new GridColumn { Width = "4500" }),
                new TableRow(
                    Signer(
                        Line("ĐẠI DIỆN BÊN A", true, JustificationValues.Center),
                        Line("(Ký, ghi rõ họ tên)", false, JustificationValues.Center),
                        Line("", false, JustificationValues.Center),
                        Line("", false, JustificationValues.Center),
                        Line("{{CUSTOMER_CONTACT_NAME}}", true, JustificationValues.Center)
                    ),
                    Signer(
                        Line("ĐẠI DIỆN BÊN B", true, JustificationValues.Center),
                        Line("(Ký, ghi rõ họ tên, đóng dấu)", false, JustificationValues.Center),
                        Line("", false, JustificationValues.Center),
                        Line("", false, JustificationValues.Center),
                        Line("{{PROVIDER_REPRESENTATIVE_NAME}}", true, JustificationValues.Center)
                    )
                )
            );
            main.Document = new Document(
                new Body(
                    Line("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", true, JustificationValues.Center),
                    Line("Độc lập - Tự do - Hạnh phúc", true, JustificationValues.Center),
                    Line("HỢP ĐỒNG", true, JustificationValues.Center),
                    Line("Số: {{CONTRACT_NUMBER}}", false, JustificationValues.Center),
                    Line("Căn cứ:"),
                    Line("- Bộ luật Dân sự số 91/2015/QH13 ngày 24/11/2015;"),
                    Line("- Nhu cầu và khả năng của hai bên."),
                    Line("Hôm nay, chúng tôi gồm:"),
                    Line("Bên A:", true),
                    partyA,
                    Line("Bên B: {{PROVIDER_LEGAL_NAME}}", true),
                    partyB,
                    Line("Hai bên thống nhất ký kết hợp đồng với các điều khoản sau đây:"),
                    Line("Điều 1: Nội dung hợp đồng", true),
                    Line(""),
                    Line("Điều 2: Giá trị hợp đồng và thanh toán", true),
                    items,
                    Line("Tổng giá trị hợp đồng (đã gồm VAT): {{TOTAL_AMOUNT}} VND."),
                    Line("Lịch thanh toán: {{PAYMENT_SCHEDULE}}."),
                    Line("Điều 3: Quyền và nghĩa vụ của các bên", true),
                    Line(""),
                    Line("Điều 4: Hiệu lực hợp đồng", true),
                    Line("Hợp đồng có hiệu lực từ ngày {{EFFECTIVE_DATE}} đến ngày {{EXPIRE_DATE}}."),
                    Line("Hợp đồng được lập thành 02 bản có giá trị pháp lý như nhau, mỗi bên giữ 01 bản."),
                    signatures,
                    new SectionProperties(
                        new PageSize { Width = 11906, Height = 16838 },
                        new PageMargin
                        {
                            Top = 1134,
                            Bottom = 1134,
                            Left = 1701,
                            Right = 1134,
                            Header = 708,
                            Footer = 708,
                            Gutter = 0,
                        }
                    )
                )
            );
        }
        return stream.ToArray();
    }

    private static string? AlignName(JustificationValues? value) =>
        value == JustificationValues.Center ? "center"
        : value == JustificationValues.Right || value == JustificationValues.End ? "right"
        : value == JustificationValues.Both || value == JustificationValues.Distribute ? "justify"
        : value == JustificationValues.Left || value == JustificationValues.Start ? "left"
        : null;

    /// <summary>Alignment, a page break before the paragraph and removing its pictures, where the editor changed them.</summary>
    /// <summary>Each added row copies the row it follows (borders, widths, fonts, shading), then takes its own cell texts.
    /// Several rows after the same row keep their order.</summary>
    private static Dictionary<string, TableRow> AddTableRows(
        List<(WordBlock Block, Paragraph Paragraph)> paragraphs,
        IReadOnlyList<WordTableRowAddition> rows,
        long textLength
    )
    {
        var added = new Dictionary<string, TableRow>();
        if (
            rows.Count > 200
            || rows.Any(r =>
                r is null
                || !Guid.TryParse(r.Id, out _)
                || r.Cells is null
                || r.Cells.Count is < 1 or > 30
                || r.Cells.Any(c => c is null || c.Length > 20000)
            )
            || rows.Select(r => r.Id).Distinct().Count() != rows.Count
        )
            throw new ArgumentException("Hàng thêm vào bảng không hợp lệ.");
        if (rows.Sum(r => (long)r.Cells.Sum(c => c.Length)) + textLength > 100000)
            throw new ArgumentException("Nội dung quá dài.");
        var last = new Dictionary<TableRow, TableRow>();
        foreach (var addition in rows.OrderBy(r => r.Order))
        {
            var source = paragraphs.FirstOrDefault(p => p.Block.Id == addition.AfterBlockId).Paragraph
                ?? throw new ArgumentException("Không tìm thấy hàng bảng để thêm.");
            var row = source.Ancestors<TableRow>().FirstOrDefault() ?? throw new ArgumentException("Chỉ thêm hàng vào bảng.");
            var copy = (TableRow)row.CloneNode(true);
            var cells = copy.Elements<TableCell>().ToList();
            if (cells.Count != addition.Cells.Count)
                throw new ArgumentException("Số ô của hàng mới không khớp với bảng.");
            for (var i = 0; i < cells.Count; i++)
                FillCell(cells[i], addition.Cells[i]);
            var anchor = last.GetValueOrDefault(row, row);
            anchor.InsertAfterSelf(copy);
            last[row] = copy;
            added[addition.Id] = copy;
        }
        return added;
    }

    /// <summary>Keeps the cell's first paragraph and its first run's look; puts one line per text line.</summary>
    private static void FillCell(TableCell cell, string text)
    {
        foreach (var nested in cell.Elements<Table>().ToList())
            nested.Remove();
        var paragraphs = cell.Elements<Paragraph>().ToList();
        var first = paragraphs.FirstOrDefault() ?? cell.AppendChild(new Paragraph());
        foreach (var extra in paragraphs.Skip(1))
            extra.Remove();
        var runLook = first.Descendants<RunProperties>().FirstOrDefault()?.CloneNode(true);
        var paragraphLook = first.ParagraphProperties?.CloneNode(true);
        first.RemoveAllChildren();
        if (paragraphLook != null)
            first.Append(paragraphLook);
        var lines = text.Replace("\r", "").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var run = new Run();
            if (runLook != null)
                run.Append(runLook.CloneNode(true));
            if (i > 0)
                run.Append(new Break());
            run.Append(new Text(lines[i]) { Space = SpaceProcessingModeValues.Preserve });
            first.Append(run);
        }
    }

    private static void ApplyLayout(Paragraph paragraph, WordBlock before, WordBlock after)
    {
        if (after.Align is not null && after.Align != before.Align)
        {
            var value = after.Align switch
            {
                "left" => JustificationValues.Left,
                "center" => JustificationValues.Center,
                "right" => JustificationValues.Right,
                "justify" => JustificationValues.Both,
                _ => throw new ArgumentException("Căn lề không hợp lệ."),
            };
            (paragraph.ParagraphProperties ??= new ParagraphProperties()).Justification = new Justification { Val = value };
        }
        if (after.PageBreak != before.PageBreak)
            (paragraph.ParagraphProperties ??= new ParagraphProperties()).PageBreakBefore = after.PageBreak ? new PageBreakBefore() : null;
        if (after.DropImages)
            foreach (
                var picture in paragraph.Descendants<Drawing>().Cast<OpenXmlElement>().Concat(paragraph.Descendants<Picture>()).ToList()
            )
                picture.Remove();
    }

    /// <summary>Font and size of the paragraph's main run, without bold or other emphasis: new table text matches the body.</summary>
    private static RunProperties TextFont(Paragraph source)
    {
        var properties = source
            .Elements<Run>()
            .Where(r => r.Descendants<Text>().Any(t => !string.IsNullOrWhiteSpace(t.Text)))
            .OrderByDescending(r => r.InnerText.Length)
            .FirstOrDefault()
            ?.RunProperties;
        var result = new RunProperties();
        if (properties?.RunFonts?.CloneNode(true) is RunFonts fonts)
            result.RunFonts = fonts;
        if (properties?.FontSize?.CloneNode(true) is FontSize size)
            result.FontSize = size;
        if (properties?.FontSizeComplexScript?.CloneNode(true) is FontSizeComplexScript complexSize)
            result.FontSizeComplexScript = complexSize;
        return result;
    }

    private static Paragraph InheritParagraph(Paragraph source, string text, bool heading = false)
    {
        var properties = source.ParagraphProperties?.CloneNode(true) as ParagraphProperties ?? new ParagraphProperties();
        // Copy visual formatting and style references, not document boundaries or tracked edits.
        properties.RemoveAllChildren<SectionProperties>();
        properties.RemoveAllChildren<PageBreakBefore>();
        properties.RemoveAllChildren<ParagraphPropertiesChange>();
        var run = source
            .Elements<Run>()
            .Where(r => r.Descendants<Text>().Any(t => !string.IsNullOrWhiteSpace(t.Text)))
            .OrderByDescending(r => r.InnerText.Length)
            .FirstOrDefault();
        var runProperties = run?.RunProperties?.CloneNode(true) as RunProperties ?? new RunProperties();
        runProperties.RemoveAllChildren<RunPropertiesChange>();
        if (heading)
        {
            properties.RemoveAllChildren<NumberingProperties>();
            properties.KeepNext = new KeepNext();
            runProperties.Bold = new Bold();
        }
        return new Paragraph(
            properties,
            new Run(runProperties, new Text(text.TrimEnd('\r')) { Space = SpaceProcessingModeValues.Preserve })
        );
    }

    // New ZIP entries otherwise carry the current time, so an identical image edit can hash differently at activation.
    private static byte[] StablePackage(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        using var source = new ZipArchive(input, ZipArchiveMode.Read);
        using var output = new MemoryStream();
        using (var destination = new ZipArchive(output, ZipArchiveMode.Create, true))
            foreach (var entry in source.Entries.OrderBy(e => e.FullName, StringComparer.Ordinal))
            {
                var copy = destination.CreateEntry(entry.FullName, CompressionLevel.Optimal);
                copy.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var read = entry.Open();
                using var write = copy.Open();
                read.CopyTo(write);
            }
        return output.ToArray();
    }

    private static (string Mime, int Width, int Height) ImageDimensions(byte[] bytes)
    {
        int width = 0,
            height = 0;
        string mime;
        if (
            bytes.Length >= 33
            && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            && Encoding.ASCII.GetString(bytes, 12, 4) == "IHDR"
        )
        {
            mime = "image/png";
            width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4));
            height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4));
        }
        else if (bytes.Length > 4 && bytes[0] == 255 && bytes[1] == 216)
        {
            mime = "image/jpeg";
            var offset = 2;
            while (offset + 4 <= bytes.Length)
            {
                if (bytes[offset++] != 255)
                    break;
                while (offset < bytes.Length && bytes[offset] == 255)
                    offset++;
                if (offset >= bytes.Length)
                    break;
                var marker = bytes[offset++];
                if (marker is 0xD9 or 0xDA || offset + 2 > bytes.Length)
                    break;
                var length = (bytes[offset] << 8) | bytes[offset + 1];
                if (length < 2 || offset + length > bytes.Length)
                    break;
                if (marker is 0xC0 or 0xC1 or 0xC2 && length >= 8)
                {
                    height = (bytes[offset + 3] << 8) | bytes[offset + 4];
                    width = (bytes[offset + 5] << 8) | bytes[offset + 6];
                    break;
                }
                offset += length;
            }
        }
        else
            throw new ArgumentException("Chỉ hỗ trợ ảnh PNG hoặc JPEG đúng định dạng.");
        if (width <= 0 || height <= 0 || width > 12000 || height > 12000 || (long)width * height > 40000000)
            throw new ArgumentException("Ảnh lỗi hoặc kích thước vượt quá 40 triệu điểm ảnh.");
        return (mime, width, height);
    }

    // Keep unchanged prefix/suffix runs, including their formatting. Replacement inherits the first affected run.
    private static void ApplyTextFormatting(Paragraph paragraph, int length, List<WordTextFormat> changes, ref int bookmarkId)
    {
        if (
            changes.Count > 256
            || changes.Any(f =>
                f is null
                || f.Start < 0
                || f.End <= f.Start
                || f.End > length
                || f.Size is < 8 or > 72
                || (f.Bold is null && f.Size is null)
            )
        )
            throw new ArgumentException("Vùng chữ hoặc cỡ chữ không hợp lệ.");

        var offset = 0;
        foreach (var node in TextNodes(paragraph).ToList())
        {
            var start = offset;
            var text = node.Text;
            offset += text.Length;
            var edits = changes.Where(f => f.Start < offset && f.End > start).ToList();
            if (edits.Count == 0 || node.Parent is not Run run || text.Length == 0)
                continue;
            // Split around the text node, preserving tabs, drawings and field characters in their original order.
            var prefix = (Run)run.CloneNode(false);
            prefix.RunProperties = (RunProperties?)run.RunProperties?.CloneNode(true);
            foreach (var child in run.ChildElements.TakeWhile(c => c != node).Where(c => c is not RunProperties).ToList())
            {
                child.Remove();
                prefix.Append(child);
            }
            if (prefix.ChildElements.Any(c => c is not RunProperties))
                run.InsertBeforeSelf(prefix);
            var cuts = edits
                .SelectMany(f => new[] { Math.Max(start, f.Start), Math.Min(offset, f.End) })
                .Append(start)
                .Append(offset)
                .Distinct()
                .Order()
                .ToArray();
            for (var i = 1; i < cuts.Length; i++)
            {
                var part = (Run)run.CloneNode(false);
                var props = part.RunProperties = (RunProperties?)run.RunProperties?.CloneNode(true) ?? new RunProperties();
                foreach (var edit in edits.Where(f => f.Start <= cuts[i - 1] && f.End >= cuts[i]))
                {
                    if (edit.Bold is bool bold)
                    {
                        props.Bold = new Bold { Val = bold };
                        props.BoldComplexScript = new BoldComplexScript { Val = bold };
                    }
                    if (edit.Size is int size)
                    {
                        var value = (size * 2).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        props.FontSize = new FontSize { Val = value };
                        props.FontSizeComplexScript = new FontSizeComplexScript { Val = value };
                    }
                }
                part.Append(new Text(text[(cuts[i - 1] - start)..(cuts[i] - start)]) { Space = SpaceProcessingModeValues.Preserve });
                if (edits.Any(f => f.Size.HasValue && f.Start <= cuts[i - 1] && f.End >= cuts[i]))
                {
                    var id = (++bookmarkId).ToString();
                    run.InsertBeforeSelf(new BookmarkStart { Id = id, Name = "ConTrackSize_" + id });
                    run.InsertBeforeSelf(part);
                    run.InsertBeforeSelf(new BookmarkEnd { Id = id });
                }
                else
                    run.InsertBeforeSelf(part);
            }
            node.Remove();
            if (!run.ChildElements.Any(c => c is not RunProperties))
                run.Remove();
        }
    }

    private static void Replace(Paragraph paragraph, string oldText, string newText)
    {
        if (oldText == newText)
            return;
        var nodes = TextNodes(paragraph).ToList();
        if (nodes.Count == 0)
        {
            var run = new Run(new Text(newText) { Space = SpaceProcessingModeValues.Preserve });
            if (LookFor(paragraph) is { } look)
                run.PrependChild(look);
            paragraph.Append(run);
            return;
        }
        var prefix = 0;
        while (prefix < oldText.Length && prefix < newText.Length && oldText[prefix] == newText[prefix])
            prefix++;
        var suffix = 0;
        while (
            suffix < oldText.Length - prefix
            && suffix < newText.Length - prefix
            && oldText[oldText.Length - suffix - 1] == newText[newText.Length - suffix - 1]
        )
            suffix++;
        var replacement = newText.Substring(prefix, newText.Length - prefix - suffix);
        var end = oldText.Length - suffix;
        var offset = 0;
        var inserted = false;
        foreach (var node in nodes)
        {
            var original = node.Text;
            var nodeEnd = offset + original.Length;
            if (nodeEnd >= prefix && offset <= end)
            {
                var left = original[..Math.Clamp(prefix - offset, 0, original.Length)];
                var right = original[Math.Clamp(end - offset, 0, original.Length)..];
                node.Text = left + (inserted ? "" : replacement) + right;
                node.Space = SpaceProcessingModeValues.Preserve;
                inserted = true;
            }
            offset = nodeEnd;
        }
    }

    /// <summary>The look for text typed into an empty paragraph (an empty table cell filled with Bên A's data): the text beside it in the
    /// same row, else the same table, else the paragraph before, with the paragraph's own mark formatting (bold, size…) on top. Without it
    /// the new text falls back to the document default font and stands out from the contract.</summary>
    private static RunProperties? LookFor(Paragraph paragraph)
    {
        static RunProperties? FirstLook(IEnumerable<Paragraph> paragraphs) =>
            paragraphs
                .SelectMany(p => p.Elements<Run>())
                .Where(r => r.Elements<Text>().Any(t => t.Text.Trim().Length > 0))
                .Select(r => r.RunProperties)
                .FirstOrDefault(p => p != null);
        var row = paragraph.Ancestors<TableRow>().FirstOrDefault();
        var table = paragraph.Ancestors<Table>().FirstOrDefault();
        // An empty run left in the paragraph keeps its own look; otherwise the neighbours'.
        var source = paragraph.Elements<Run>().Select(r => r.RunProperties).FirstOrDefault(p => p?.RunFonts != null)
            ?? (row is null ? null : FirstLook(row.Descendants<Paragraph>()))
            ?? (table is null ? null : FirstLook(table.Descendants<Paragraph>()))
            ?? FirstLook(paragraph.ElementsBefore().OfType<Paragraph>().Reverse());
        var look = (RunProperties?)source?.CloneNode(true) ?? new RunProperties();
        // Text of its own is never copied from a neighbour: bold, italic and underline come only from this paragraph's mark.
        foreach (
            var own in look.Elements().Where(e => e is Bold or BoldComplexScript or Italic or ItalicComplexScript or Underline).ToList()
        )
            own.Remove();
        if (paragraph.ParagraphProperties?.ParagraphMarkRunProperties is { } mark)
            foreach (var item in mark.Elements().Where(e => e is not Inserted and not Deleted and not MoveFrom and not MoveTo))
            {
                foreach (var same in look.Elements().Where(e => e.GetType() == item.GetType()).ToList())
                    same.Remove();
                look.Append(item.CloneNode(true));
            }
        if (!look.HasChildren)
            return null;
        // Keep the schema order of rPr's children, which Word insists on.
        Type[] order =
        [
            typeof(RunStyle),
            typeof(RunFonts),
            typeof(Bold),
            typeof(BoldComplexScript),
            typeof(Italic),
            typeof(ItalicComplexScript),
            typeof(Caps),
            typeof(SmallCaps),
            typeof(Strike),
            typeof(DoubleStrike),
            typeof(Outline),
            typeof(Shadow),
            typeof(Emboss),
            typeof(Imprint),
            typeof(NoProof),
            typeof(SnapToGrid),
            typeof(Vanish),
            typeof(WebHidden),
            typeof(Color),
            typeof(Spacing),
            typeof(CharacterScale),
            typeof(Kern),
            typeof(Position),
            typeof(FontSize),
            typeof(FontSizeComplexScript),
            typeof(Highlight),
            typeof(Underline),
            typeof(TextEffect),
            typeof(Border),
            typeof(Shading),
            typeof(FitText),
            typeof(VerticalTextAlignment),
            typeof(RightToLeftText),
            typeof(ComplexScript),
            typeof(Emphasis),
            typeof(Languages),
            typeof(EastAsianLayout),
            typeof(SpecVanish),
        ];
        var sorted = look.Elements()
            .OrderBy(e => Array.IndexOf(order, e.GetType()) is var i && i < 0 ? order.Length : i)
            .Select(e => e.CloneNode(true))
            .ToList();
        return new RunProperties(sorted);
    }

    internal static byte[] StandardizeContractFont(byte[] bytes, string font = DraftContent.ContractFont)
    {
        using var stream = new MemoryStream();
        stream.Write(bytes);
        stream.Position = 0;
        using (var doc = WordprocessingDocument.Open(stream, true))
        {
            var main = doc.MainDocumentPart!;
            var stylePart = main.StyleDefinitionsPart ?? main.AddNewPart<StyleDefinitionsPart>();
            var styles = stylePart.Styles ??= new Styles();
            var defaults = styles.GetFirstChild<DocDefaults>() ?? styles.PrependChild(new DocDefaults());
            var defaultRun = defaults.GetFirstChild<RunPropertiesDefault>() ?? defaults.PrependChild(new RunPropertiesDefault());
            var defaultsBase = defaultRun.GetFirstChild<RunPropertiesBaseStyle>() ?? defaultRun.AppendChild(new RunPropertiesBaseStyle());
            defaultsBase.RunFonts = ContractFonts(font);

            var parts = new List<OpenXmlPart> { main, stylePart };
            parts.AddRange(main.HeaderParts);
            parts.AddRange(main.FooterParts);
            parts.AddRange(
                new OpenXmlPart?[]
                {
                    main.FootnotesPart,
                    main.EndnotesPart,
                    main.WordprocessingCommentsPart,
                    main.NumberingDefinitionsPart,
                }.OfType<OpenXmlPart>()
            );
            foreach (var part in parts)
            {
                if (part.RootElement is not { } root)
                    continue;
                foreach (var fonts in root.Descendants<RunFonts>().ToList())
                {
                    // A bullet label can be a private-use character mapped by Symbol or Wingdings.
                    if (
                        part is NumberingDefinitionsPart
                        && fonts.Ancestors<Level>().FirstOrDefault() is { } level
                        && level.NumberingFormat?.Val?.Value == NumberFormatValues.Bullet
                        && (
                            level.LevelText?.Val?.Value?.Any(c =>
                                char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.PrivateUse
                            ) == true
                            || fonts
                                .GetAttributes()
                                .Any(a =>
                                    Regex.IsMatch(
                                        a.Value ?? "",
                                        @"\A(?:Symbol|Webdings|Wingdings(?: [23])?)\z",
                                        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
                                    )
                                )
                        )
                    )
                        continue;
                    fonts.InsertAfterSelf(ContractFonts(font));
                    fonts.Remove();
                }
                foreach (var run in root.Descendants<Run>().Where(r => r.Elements<Text>().Any()))
                {
                    run.RunProperties ??= new RunProperties();
                    run.RunProperties.RunFonts ??= ContractFonts(font);
                }
            }
        }
        return stream.ToArray();
    }

    private static RunFonts ContractFonts(string font) =>
        new()
        {
            Ascii = font,
            HighAnsi = font,
            EastAsia = font,
            ComplexScript = font,
        };

    internal static byte[] ApplyPrintFormat(byte[] bytes, ContractFormat format)
    {
        var overrides = format.WordOverrides ?? [];
        if (overrides.Contains("font"))
            bytes = StandardizeContractFont(bytes, format.FontFamily);
        if (!overrides.Any(key => key != "font"))
            return bytes;

        using var stream = new MemoryStream();
        stream.Write(bytes);
        stream.Position = 0;
        using (var doc = WordprocessingDocument.Open(stream, true))
        {
            var main = doc.MainDocumentPart!;
            var document = main.Document!;
            if (overrides.Contains("margins"))
            {
                int Twips(double mm) => (int)Math.Round(ContractFormat.MmToPoints(mm) * 20);
                if (document.Body is { } body && body.GetFirstChild<SectionProperties>() is null)
                    body.AppendChild(new SectionProperties());
                foreach (var section in document.Descendants<SectionProperties>())
                {
                    var margin = section.GetFirstChild<PageMargin>();
                    if (margin is null)
                        section.AddChild(margin = new PageMargin());
                    margin.Top = Twips(format.MarginTopMm);
                    margin.Bottom = Twips(format.MarginBottomMm);
                    margin.Left = (uint)Twips(format.MarginLeftMm);
                    margin.Right = (uint)Twips(format.MarginRightMm);
                }
            }
            var roots = new List<OpenXmlPartRootElement> { document };
            roots.AddRange(main.HeaderParts.Select(p => p.Header).OfType<Header>());
            roots.AddRange(main.FooterParts.Select(p => p.Footer).OfType<Footer>());
            var styles = main.StyleDefinitionsPart?.Styles?.Elements<Style>()
                .Where(s => s.StyleId?.Value is not null)
                .ToDictionary(s => s.StyleId!.Value!)
                ?? [];
            foreach (var paragraph in roots.SelectMany(root => root.Descendants<Paragraph>()))
            {
                var styleId = paragraph.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? "";
                var styleName = styles.GetValueOrDefault(styleId)?.StyleName?.Val?.Value ?? styleId;
                var title =
                    styleName.Equals("Title", StringComparison.OrdinalIgnoreCase)
                    || Regex.IsMatch(paragraph.InnerText, @"^\s*HỢP ĐỒNG\s*$", RegexOptions.IgnoreCase);
                var heading =
                    Regex.IsMatch(styleName, @"^Heading\s*\d", RegexOptions.IgnoreCase)
                    || Regex.IsMatch(paragraph.InnerText, @"^\s*Điều\s+\d", RegexOptions.IgnoreCase);
                if (overrides.Contains("spacing"))
                {
                    paragraph.ParagraphProperties ??= new ParagraphProperties();
                    var spacing = paragraph.ParagraphProperties.SpacingBetweenLines ??= new SpacingBetweenLines();
                    spacing.LineRule = LineSpacingRuleValues.Auto;
                    spacing.Line = ((int)Math.Round(format.LineSpacing * 240)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    var inTable = paragraph.Ancestors<TableCell>().FirstOrDefault() is not null;
                    if (format.ParagraphSpacingPt > 0 && !inTable)
                        spacing.After = ((int)Math.Round(format.ParagraphSpacingPt * 20)).ToString(
                            System.Globalization.CultureInfo.InvariantCulture
                        );
                    // Distance of the text from the page margins, both sides; tables keep their own cell padding.
                    if (format.IndentMm > 0 && !inTable)
                    {
                        var indent = paragraph.ParagraphProperties.Indentation ??= new Indentation();
                        indent.Left = indent.Right = ((int)Math.Round(ContractFormat.MmToPoints(format.IndentMm) * 20)).ToString(
                            System.Globalization.CultureInfo.InvariantCulture
                        );
                    }
                    // Letter spacing, in twentieths of a point.
                    if (format.LetterSpacingPt != 0)
                        foreach (var run in paragraph.Elements<Run>().Where(r => r.Elements<Text>().Any()))
                        {
                            run.RunProperties ??= new RunProperties();
                            run.RunProperties.Spacing = new Spacing { Val = (int)Math.Round(format.LetterSpacingPt * 20) };
                        }
                }
                if (title && overrides.Contains("title"))
                {
                    foreach (var run in paragraph.Descendants<Run>())
                    {
                        run.RunProperties ??= new RunProperties();
                        run.RunProperties.Caps = new Caps { Val = format.TitleUppercase };
                    }
                }
                if (overrides.Contains("size"))
                {
                    var size =
                        title ? format.TitleFontSize
                        : heading ? format.HeadingFontSize
                        : format.BodyFontSize;
                    var localSizes = new HashSet<string>();
                    foreach (var element in paragraph.Descendants())
                    {
                        if (
                            element is BookmarkStart mark
                            && mark.Name?.Value?.StartsWith("ConTrackSize_", StringComparison.Ordinal) == true
                        )
                            localSizes.Add(mark.Id!.Value!);
                        if (element is BookmarkEnd end && end.Id?.Value is string id)
                            localSizes.Remove(id);
                        if (element is not Run run || localSizes.Count > 0 || !run.Elements<Text>().Any())
                            continue;
                        run.RunProperties ??= new RunProperties();
                        var halfPoints = ((int)Math.Round(size * 2)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        run.RunProperties.FontSize = new FontSize { Val = halfPoints };
                        run.RunProperties.FontSizeComplexScript = new FontSizeComplexScript { Val = halfPoints };
                    }
                }
            }
        }
        return stream.ToArray();
    }

    public static byte[] Fill(byte[] bytes, IReadOnlyDictionary<string, string> values, bool preserveUnknown = false)
    {
        using var stream = new MemoryStream();
        stream.Write(bytes);
        stream.Position = 0;
        using (var doc = WordprocessingDocument.Open(stream, true))
            foreach (var (_, paragraph) in Paragraphs(doc))
            {
                var original = string.Concat(TextNodes(paragraph).Select(t => t.Text));
                foreach (Match match in Regex.Matches(original, @"\{\{([A-Z][A-Z0-9_]*)\}\}").Reverse())
                {
                    if (preserveUnknown && !values.ContainsKey(match.Groups[1].Value))
                        continue;
                    var current = string.Concat(TextNodes(paragraph).Select(t => t.Text));
                    var replacement =
                        values.TryGetValue(match.Groups[1].Value, out var value) && (!preserveUnknown || !string.IsNullOrWhiteSpace(value))
                            ? value
                        : preserveUnknown ? match.Value
                        : "";
                    Replace(paragraph, current, current[..match.Index] + replacement + current[(match.Index + match.Length)..]);
                }
            }
        // The system issues the contract number; nobody types it. A template without {{CONTRACT_NUMBER}} still carries the
        // number of the document it was made from ("Số: DTC-PCM20140407/HDKT"), so that line gets the issued number.
        if (values.TryGetValue("CONTRACT_NUMBER", out var number) && !string.IsNullOrWhiteSpace(number))
        {
            stream.Position = 0;
            using (var doc = WordprocessingDocument.Open(stream, true))
                StampContractNumber(Paragraphs(doc).Select(p => p.Paragraph), number);
        }
        return stream.ToArray();
    }

    // The items table, recognised as SystemAdmin word-items-table.ts does: a header row with "Số lượng" and "Đơn giá" names
    // the columns; the rows under it are items until the first subtotal / VAT / total / "bằng chữ" row.
    private const RegexOptions Vi = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly (string Kind, Regex Pattern)[] ItemColumns =
    [
        // "STT" / "TT": the row number, filled 1, 2, 3… by FillItemsTotals; never read into an item.
        ("no", new(@"^(stt|tt|số\s*tt)\.?$", Vi)),
        // "Thành tiền sau VAT" / "Tổng tiền (gồm VAT)": before "amount", which "Thành tiền" would also match.
        ("amountAfterVat", new(@"(sau|gồm)\s*(thuế|vat)", Vi)),
        ("quantity", new(@"số\s*lượng|^sl\b", Vi)),
        ("price", new(@"đơn\s*giá", Vi)),
        ("amount", new(@"thành\s*tiền", Vi)),
        // "Giảm giá" / "Chiết khấu" / "CK": an amount, or a percent when written with "%". After "amount" ("Thành tiền sau giảm giá").
        ("discount", new(@"giảm\s*giá|chiết\s*khấu|^ck\b", Vi)),
        ("unit", new(@"đơn\s*vị|^đvt", Vi)),
        ("vat", new(@"^(thuế|vat)", Vi)),
        ("name", new(@"sản\s*phẩm|hạng\s*mục|tên|dịch\s*vụ|hàng\s*h[oó]a|nội\s*dung", Vi)),
    ];

    // "Tổng tiền thuế" is the tax and "Tổng tiền trước thuế" / "Tổng tiền hàng" the amount before it; "Tổng" only starts a total
    // when it stands alone or with a money word, so an item called "Tổng đài" stays an item.
    private static readonly Regex VatRow = new(@"^\s*(tổng\s*)?(cộng\s*)?((số\s*)?tiền\s*)?(thuế|vat)", Vi),
        TotalRow =
            new(
                @"^\P{L}*((số\s*tiền|thành\s*tiền|giá\s*trị|cộng)\s+)?tổng(\P{L}*$|\s*[^\p{L}\s]|\s+(cộng|số|tiền|giá|thành\s*tiền|thanh\s*toán|phải|chi\s*phí|kinh\s*phí|phí|hợp\s*đồng|trước|sau|chưa|đã|gồm|bao\s*gồm)(?!\p{L}))",
                Vi
            ),
        PreTax = new(@"(trước|chưa(\s*(bao\s*)?gồm|\s*có|\s*tính)?|không\s*(bao\s*)?gồm)\s*(thuế|vat)", Vi),
        GoodsTotal = new(@"tổng\s*(cộng\s*)?(số\s*)?tiền\s*hàng", Vi),
        AfterTax = new(@"(sau|gồm|có)\s*(thuế|vat)", Vi),
        SubtotalRow = new(@"^\s*(cộng|tạm\s*tính)", Vi),
        DiscountRow = new(@"^\s*(tổng\s*)?(giảm\s*giá|chiết\s*khấu)", Vi),
        WordsRow = new(@"bằng\s*chữ", Vi),
        WordsLine = new(@"^[^\d]{4,}đồng(\s*chẵn)?\.?$", Vi),
        Percent = new(@"(\d+(?:[.,]\d+)?)\s*%", Vi);

    private enum SummaryKind
    {
        None,
        Words,
        Discount,
        Vat,
        Subtotal,
        Total,
    }

    /// <summary>What a summary row's label names. As summaryKind in word-items-table.ts.</summary>
    private static SummaryKind KindOf(string label) =>
        WordsRow.IsMatch(label) ? SummaryKind.Words
        : DiscountRow.IsMatch(label) ? SummaryKind.Discount
        : VatRow.IsMatch(label) ? SummaryKind.Vat
        : TotalRow.IsMatch(label)
            ? PreTax.IsMatch(label) || (GoodsTotal.IsMatch(label) && !AfterTax.IsMatch(label)) ? SummaryKind.Subtotal
                : SummaryKind.Total
        : SubtotalRow.IsMatch(label) ? SummaryKind.Subtotal
        : SummaryKind.None;

    /// <summary>The cell a summary row is named by: its first one with text ("" | "Tổng cộng" under an STT column).</summary>
    private static TableCell? LabelCell(TableRow row) =>
        row.Elements<TableCell>().FirstOrDefault(c => CellText(c).Length > 0) ?? row.Elements<TableCell>().FirstOrDefault();

    private static string Label(TableRow row) => LabelCell(row) is { } cell ? CellText(cell) : "";

    private static string CellText(TableCell cell) =>
        string.Join("\n", cell.Elements<Paragraph>().Select(p => string.Concat(TextNodes(p).Select(t => t.Text)))).Trim();

    /// <summary>The cell of the row covering grid column <paramref name="position"/>.</summary>
    private static TableCell? CellAt(TableRow row, int position)
    {
        TableCell? found = null;
        var at = 0;
        foreach (var cell in row.Elements<TableCell>())
        {
            if (at <= position)
                found = cell;
            at += Span(cell);
        }
        return found;
    }

    /// <summary>One paragraph with one run, keeping the formatting of the cell's first paragraph and run.</summary>
    private static void SetCellText(TableCell cell, string text)
    {
        var paragraphs = cell.Elements<Paragraph>().ToList();
        if (paragraphs.Count == 0)
            paragraphs.Add(cell.AppendChild(new Paragraph()));
        foreach (var extra in paragraphs.Skip(1))
            extra.Remove();
        var paragraph = paragraphs[0];
        var format = paragraph.Descendants<RunProperties>().FirstOrDefault()?.CloneNode(true);
        foreach (var run in paragraph.Descendants<Run>().ToList())
            run.Remove();
        var newRun = new Run();
        if (format is not null)
            newRun.Append(format);
        newRun.Append(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
        paragraph.Append(newRun);
    }

    /// <summary>Reads "8.000.000", "16,000,000", "02", "1,5" or "10%"; null when the text is not an amount.</summary>
    internal static decimal? ParseAmount(string text)
    {
        var value = Regex.Replace(text, @"vn[đd]|₫|đ|%|\s", "", Vi);
        if (value.Length == 0)
            return null;
        value =
            Regex.IsMatch(value, @"^\d{1,3}(\.\d{3})+(,\d+)?$") ? value.Replace(".", "").Replace(",", ".")
            : Regex.IsMatch(value, @"^\d{1,3}(,\d{3})+(\.\d+)?$") ? value.Replace(",", "")
            : value.Replace(",", ".");
        return decimal.TryParse(
            value,
            System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture,
            out var n
        )
            ? n
            : null;
    }

    private static readonly Regex VatExempt = new(@"^(/|-|–|kct|không\s*chịu\s*thuế)$", Vi);

    /// <summary>A line's own VAT: "/" (or "KCT", "-") is not taxed, so 0, not the contract's rate; null when the cell is empty or unreadable.</summary>
    internal static decimal? ParseVat(string text) => VatExempt.IsMatch(text.Trim()) ? 0 : ParseAmount(text);

    /// <summary>A line's discount: "10%" is a percent, "500.000" an amount; empty or unreadable is none. Checked by InternalDraftPolicy.Prepare.</summary>
    internal static (decimal Percent, decimal Amount) ParseDiscount(string text) =>
        ParseAmount(text) is not { } value ? (0, 0)
        : text.Contains('%') ? (Math.Round(value, 2), 0)
        : (0, Math.Round(value, 2));

    private sealed record ItemsTable(Dictionary<string, int> Columns, List<TableRow> ItemRows, List<TableRow> SummaryRows)
    {
        public string Read(TableRow row, string kind) =>
            Columns.TryGetValue(kind, out var at) && CellAt(row, at) is { } cell ? CellText(cell) : "";

        public TableCell? AmountCell(TableRow row) => Columns.TryGetValue("amount", out var at) ? CellAt(row, at) : null;

        public decimal? Rate =>
            SummaryRows
                .Select(Label)
                .Where(t => KindOf(t) == SummaryKind.Vat)
                .Select(t => Percent.Match(t))
                .Where(m => m.Success)
                .Select(m => ParseAmount(m.Groups[1].Value))
                .FirstOrDefault();
    }

    private static ItemsTable? FindItemsTable(WordprocessingDocument doc)
    {
        var table = doc
            .MainDocumentPart?.Document?.Body?.Descendants<Table>()
            .FirstOrDefault(t => t.Elements<TableRow>().Any(IsItemsHeader));
        if (table is null)
            return null;
        var rows = table.Elements<TableRow>().ToList();
        var header = rows.First(IsItemsHeader);
        var columns = new Dictionary<string, int>();
        var starts = new List<int>();
        var start = 0;
        foreach (var cell in header.Elements<TableCell>())
        {
            var text = CellText(cell);
            var kind = ItemColumns.FirstOrDefault(c => !columns.ContainsKey(c.Kind) && c.Pattern.IsMatch(text)).Kind;
            if (kind is not null)
                columns[kind] = start;
            starts.Add(start);
            start += Span(cell);
        }
        // Without a named column the items are named by the first column no other kind took ("STT | Mô tả | …").
        if (!columns.ContainsKey("name"))
            columns["name"] = starts.FirstOrDefault(s => !columns.ContainsValue(s));
        var below = rows.SkipWhile(r => r != header).Skip(1).ToList();
        var itemRows = below.TakeWhile(r => KindOf(Label(r)) == SummaryKind.None).ToList();
        return new(columns, itemRows, below.Skip(itemRows.Count).ToList());
    }

    /// <summary>A {{KEY}} field, as <see cref="Fill"/> replaces it.</summary>
    internal static readonly Regex PlaceholderPattern = new(@"\{\{[A-Z][A-Z0-9_]*\}\}", RegexOptions.Compiled);

    /// <summary>Whether the file has an items table that <see cref="ReadItemsTable"/> and <see cref="FillItemsTotals"/> work.</summary>
    public static bool HasItemsTable(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, false);
        using var doc = WordprocessingDocument.Open(stream, false);
        return FindItemsTable(doc) is not null;
    }

    private static bool IsItemsHeader(TableRow row)
    {
        var texts = row.Elements<TableCell>().Select(CellText).ToList();
        return texts.Any(t => Regex.IsMatch(t, @"số\s*lượng", Vi)) && texts.Any(t => Regex.IsMatch(t, @"đơn\s*giá", Vi));
    }

    /// <summary>One instalment's or the unpaid part's total, not the contract's.</summary>
    private static readonly Regex PartialTotal = new(@"đợt|lần|còn\s*lại|đã\s*(thanh\s*toán|trả)|tạm\s*ứng", Vi);

    /// <summary>
    /// The amount typed in a table's total row ("Tổng cộng", "Tổng tiền", "Tổng", "Tổng thành tiền"…): the last cell of that row
    /// holding a number. The last total row of the first table that has one, as the total after tax closes a table; an amount
    /// before tax only when no table has another. Under 1.000 it is a count ("Tổng | 30"), not a contract's value.
    /// For a Word whose price table is not an items table (no "Số lượng" / "Đơn giá" columns, e.g. a maintenance fee table).
    /// </summary>
    public static decimal? ReadTableTotal(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, false);
        using var doc = WordprocessingDocument.Open(stream, false);
        decimal? beforeTax = null;
        foreach (var table in doc.MainDocumentPart?.Document.Body?.Descendants<Table>() ?? [])
        {
            decimal? total = null;
            foreach (var row in table.Elements<TableRow>())
            {
                var label = Label(row);
                var kind = KindOf(label);
                if (!TotalRow.IsMatch(label) || kind is not (SummaryKind.Total or SummaryKind.Subtotal) || PartialTotal.IsMatch(label))
                    continue;
                var amount = row.Elements<TableCell>()
                    .Where(c => c != LabelCell(row))
                    .Select(c => ParseAmount(CellText(c)))
                    .LastOrDefault(a => a is >= 1000);
                if (amount is null)
                    continue;
                if (kind == SummaryKind.Total)
                    total = amount;
                else
                    beforeTax ??= amount;
            }
            if (total is { } found)
                return Math.Round(found, 2);
        }
        return beforeTax is { } net ? Math.Round(net, 2) : null;
    }

    /// <summary>
    /// The items written in the contract's items table: each row under the header with a name is an item ("02" → 2, a
    /// missing or unreadable quantity → 1), and the "Thuế VAT (x%)" row sets the rate. null when the file has no items table.
    /// </summary>
    public static (List<DraftItem> Items, decimal VatPercent)? ReadItemsTable(byte[] bytes, decimal defaultVat)
    {
        using var stream = new MemoryStream(bytes, false);
        using var doc = WordprocessingDocument.Open(stream, false);
        if (FindItemsTable(doc) is not { } table)
            return null;
        var hasVat = table.Columns.ContainsKey("vat");
        var items = table
            .ItemRows.Select(row => (row, name: table.Read(row, "name")))
            .Where(r => r.name.Length > 0)
            .Select(r =>
            {
                var quantity = Math.Clamp(Math.Round(ParseAmount(table.Read(r.row, "quantity")) ?? 1), 1, 1_000_000);
                var price = Math.Round(ParseAmount(table.Read(r.row, "price")) ?? 0, 2);
                var vatText = hasVat ? table.Read(r.row, "vat") : "";
                var vat = hasVat
                    ? ParseVat(vatText) is { } rate
                        ? Math.Min(Math.Round(rate, 2), 100)
                        : (decimal?)null
                    : null;
                var unit = table.Read(r.row, "unit");
                var (discountPercent, discountAmount) = ParseDiscount(table.Read(r.row, "discount"));
                return new DraftItem(
                    null,
                    r.name.Length > 500 ? r.name[..500] : r.name,
                    quantity,
                    price,
                    discountPercent,
                    discountAmount,
                    unit.Length == 0 ? null
                        : unit.Length > 50 ? unit[..50]
                        : unit,
                    vat,
                    VatExempt.IsMatch(vatText.Trim()) ? true : null
                );
            })
            .ToList();
        return (items, table.Rate is { } found ? Math.Min(Math.Round(found, 2), 100) : defaultVat);
    }

    /// <summary>
    /// Writes the computed cells of the items table: each priced row's amount, then the subtotal, VAT, total and the total in
    /// words. Every other cell (names, "Diễn giải"…) and every row stays as written. <paramref name="content"/> holds the items
    /// read by <see cref="ReadItemsTable"/> with its totals computed.
    /// </summary>
    public static byte[] FillItemsTotals(byte[] bytes, DraftContent content)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
        string Money(decimal amount) => amount.ToString("#,0.##", culture);
        using var stream = new MemoryStream();
        stream.Write(bytes);
        stream.Position = 0;
        using (var doc = WordprocessingDocument.Open(stream, true))
        {
            if (FindItemsTable(doc) is not { } table)
                return bytes;
            var number = 0;
            foreach (var row in table.ItemRows)
            {
                if (table.Read(row, "name").Length == 0)
                    continue;
                number++;
                if (table.Columns.TryGetValue("no", out var noAt) && CellAt(row, noAt) is { } noCell && noAt != table.Columns["name"])
                    SetCellText(noCell, number.ToString(System.Globalization.CultureInfo.InvariantCulture));
                // A row without a price keeps its own words ("Miễn phí").
                if (ParseAmount(table.Read(row, "price")) is not { } price)
                    continue;
                var quantity = Math.Clamp(Math.Round(ParseAmount(table.Read(row, "quantity")) ?? 1), 1, 1_000_000);
                if (table.AmountCell(row) is { } cell)
                    SetCellText(cell, Money(InternalDraftPolicy.Round(quantity * Math.Round(price, 2))));
                // The items were read from these named rows in this order, so item n is the n-th named row.
                if (
                    table.Columns.TryGetValue("amountAfterVat", out var afterAt)
                    && CellAt(row, afterAt) is { } afterCell
                    && number <= content.Items.Count
                )
                {
                    var (line, reduction, vat) = InternalDraftPolicy.LineAmounts(content.Items[number - 1], content.VatPercent);
                    SetCellText(afterCell, Money(line - reduction + vat));
                }
            }
            var totals = content.Totals;
            var words = ContractManagement.Domains.Services.Contract.VietnameseMoneyTextFormatter.Format(totals.Total, "VND");
            foreach (var row in table.SummaryRows)
            {
                var cells = row.Elements<TableCell>().ToList();
                var labelCell = LabelCell(row)!;
                var label = CellText(labelCell);
                var kind = KindOf(label);
                var amountCell = table.AmountCell(row) ?? cells[^1];
                // With an "after VAT" column the total (which includes VAT) and its words go under it, not under "Thành tiền".
                var afterVatCell =
                    table.Columns.TryGetValue("amountAfterVat", out var afterAt)
                    && CellAt(row, afterAt) is { } found
                    && found != labelCell
                    && found != amountCell
                        ? found
                        : null;
                if (kind == SummaryKind.Words && cells.Count == 1)
                    SetCellText(
                        cells[0],
                        (Regex.Match(label, @"^.*?bằng\s*chữ", Vi) is { Success: true } m ? m.Value : "Bằng chữ") + ": " + words
                    );
                else if (kind == SummaryKind.Words || cells.Any(c => WordsLine.IsMatch(CellText(c))))
                    SetCellText(afterVatCell ?? amountCell, words);
                else if (amountCell == labelCell)
                    continue;
                else if (kind == SummaryKind.Discount)
                    SetCellText(amountCell, Money(totals.Discount));
                else if (kind == SummaryKind.Vat)
                    SetCellText(amountCell, Money(totals.Vat));
                else if (kind == SummaryKind.Total && afterVatCell is not null)
                {
                    SetCellText(afterVatCell, Money(totals.Total));
                    SetCellText(amountCell, "");
                }
                else if (kind == SummaryKind.Total)
                    SetCellText(amountCell, Money(totals.Total));
                else if (kind == SummaryKind.Subtotal)
                    SetCellText(amountCell, Money(totals.Subtotal - totals.Discount));
            }
            // The total written in the text follows the table too, also where an older draft had "0 VND" filled in for good.
            if (totals.Total > 0)
                foreach (var (_, paragraph) in Paragraphs(doc).Where(p => !p.Paragraph.Ancestors<TableCell>().Any()))
                {
                    var text = string.Concat(TextNodes(paragraph).Select(t => t.Text));
                    if (TotalSentence.IsMatch(text))
                        Replace(
                            paragraph,
                            text,
                            WordsSentence.Replace(
                                TotalSentence.Replace(text, m => m.Groups[1].Value + Money(totals.Total), 1),
                                m => m.Groups[1].Value + words + m.Groups[3].Value,
                                1
                            )
                        );
                }
        }
        return stream.ToArray();
    }

    // "Tổng giá trị hợp đồng (đã gồm VAT): 14.000.000 VND (Bằng chữ: …)", as totalSentence / wordsSentence in word-items-table.ts.
    // Without a colon only "là" may stand between: "8% tổng giá trị hợp đồng nhưng không quá 50.000.000 đồng" is a penalty cap.
    private static readonly Regex TotalSentence = new(
        @"(tổng\s+giá\s+trị(?:\s+của)?\s+hợp\s+đồng(?![^:：\d]*(?:trước|chưa))(?:[^:：\d.;]*[:：]|\s*(?:\([^)]*\)\s*)?(?:là)?)\s*)(\d[\d.,]*)(?=\s*(?:đ|vn[đd]|₫))",
        Vi
    );
    private static readonly Regex WordsSentence = new(@"((?:số\s+tiền\s+)?bằng\s+chữ\s*[:：]\s*)([^)\n]*?)(\s*\.\/\.|\.)?(?=\)|\n|$)", Vi);

    // "Số: …" or "Số hợp đồng: …" in the heading, before the legal bases or the first article.
    private static readonly Regex NumberLine = new(
        @"^(\s*Số(?:\s+hợp\s+đồng)?\s*[:：]\s*)(.*?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );
    private static readonly Regex HeadingEnd = new(
        @"^\s*(căn\s+cứ|điều\s+\d|chúng\s+tôi\s+gồm|hôm\s+nay)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled
    );

    /// <summary>Replaces the value of the first contract number line of the heading; false when the heading has none.</summary>
    internal static bool StampContractNumber(IEnumerable<Paragraph> paragraphs, string number)
    {
        foreach (var paragraph in paragraphs.Take(60))
        {
            var text = string.Concat(TextNodes(paragraph).Select(t => t.Text));
            if (HeadingEnd.IsMatch(text))
                return false;
            var match = NumberLine.Match(text);
            if (!match.Success)
                continue;
            Replace(paragraph, text, match.Groups[1].Value + number);
            return true;
        }
        return false;
    }

    public Task<byte[]> Pdf(byte[] bytes, CancellationToken ct) => converter.Convert(bytes, "docx", "pdf", ct);
}
