using System.Globalization;
using System.Text.RegularExpressions;
using ContractManagement.Application.Features.Internal;
using ContractManagement.Domain.Internal;

namespace ContractManagement.Infrastructure.Persistence.Master;

public sealed record WordDraftDetails(
    string Name,
    Dictionary<string, string> Fields,
    DateOnly? EffectiveDate,
    DateOnly? ExpireDate,
    decimal? TotalAmount,
    List<DraftItem> Items,
    List<string> Notes
)
{
    /// <summary>The payment schedule the text writes out ("Đợt 1: 40% … sau khi ký"); empty when there is none or it is unclear.</summary>
    public List<DraftMilestone> Milestones { get; init; } = [];

    /// <summary>PERCENT or AMOUNT, as the instalments are written; null without instalments.</summary>
    public string? PaymentMode { get; init; }
}

public static class InternalWordDetails
{
    public static WordDraftDetails Extract(byte[] document, string fallbackName)
    {
        var blocks = InternalWordDocument.Blocks(document).Where(b => b.Location.StartsWith("Nội dung")).ToList();
        var lines = blocks.SelectMany(b => b.Text.Split('\n')).Select(Clean).Where(t => t.Length > 0).ToList();
        var fields = new Dictionary<string, string>();
        var names = new List<string>();
        var titleIndex = lines.FindIndex(t => Regex.IsMatch(t, @"^HỢP ĐỒNG(?:\s|$)"));
        if (titleIndex >= 0)
            foreach (var line in lines.Skip(titleIndex).Take(5))
            {
                if (line != line.ToUpperInvariant() || line.StartsWith("SỐ") || line.Length > 160)
                    break;
                names.Add(line);
            }
        var name = names.Count > 0 ? string.Join(" ", names) : fallbackName;
        var notes = new List<string>();
        foreach (var hit in PartyHits(blocks, notes))
            Put(hit.Key, hit.Value);
        var all = string.Join("\n", lines);
        var totals = Regex
            .Matches(
                all,
                @"(?:Tổng giá trị hợp đồng|Tổng giá trị của hợp đồng|Tổng cộng)\s*[:：]?\s*([\d][\d., ]*)",
                RegexOptions.IgnoreCase
            )
            .Select(m => Amount(m.Groups[1].Value))
            .Where(n => n.HasValue)
            .Select(n => n!.Value)
            .Distinct()
            .ToList();
        decimal? total = totals.Count == 1 ? totals[0] : null;
        DateOnly? effective = DateAfter(@"(?:Ngày hiệu lực|Có hiệu lực từ ngày)\s*[:：]?\s*");
        if (effective is null && Regex.IsMatch(all, @"hiệu lực (?:kể )?từ ngày ký", RegexOptions.IgnoreCase))
            effective = DateAfter(@"Hôm nay,?\s*ngày\s*");
        var expiry = DateAfter(@"(?:Ngày hết hạn|Có hiệu lực đến ngày)\s*[:：]?\s*");
        var items = new List<DraftItem>();
        foreach (var table in blocks.Where(b => b.TableId != null).GroupBy(b => b.TableId))
        {
            var rows = table
                .GroupBy(b => b.Row)
                .Select(row => row.GroupBy(b => b.Cell).Select(cell => Clean(string.Join(" ", cell.Select(b => b.Text)))).ToList())
                .ToList();
            var headers = rows.FindIndex(row =>
                row.Any(c => c.Contains("Đơn giá", StringComparison.OrdinalIgnoreCase))
                && row.Any(c => c.Contains("Số lượng", StringComparison.OrdinalIgnoreCase))
            );
            if (headers < 0)
                continue;
            var heading = rows[headers];
            int qty = heading.FindIndex(c => c.Contains("Số lượng", StringComparison.OrdinalIgnoreCase)),
                price = heading.FindIndex(c => c.Contains("Đơn giá", StringComparison.OrdinalIgnoreCase));
            foreach (var row in rows.Skip(headers + 1))
            {
                if (row.Count != heading.Count || row.Any(c => Regex.IsMatch(c, @"Tổng|Thuế|VAT", RegexOptions.IgnoreCase)))
                    continue;
                if (
                    decimal.TryParse(row[qty], NumberStyles.Number, CultureInfo.InvariantCulture, out var quantity)
                    && quantity > 0
                    && quantity <= 1000000
                    && Amount(row[price]) is { } unit
                    && unit <= 1000000000000
                )
                    items.Add(new(null, row[0], quantity, unit, 0, 0));
            }
        }
        if (total is null || items.Sum(i => i.Quantity * i.UnitPrice) != total)
        {
            items.Clear();
            notes.Add("Chưa đối chiếu được hạng mục với tổng tiền; cần rà soát phần giá trị.");
        }
        if (effective is null)
            notes.Add("Chưa xác định rõ ngày hiệu lực trong tài liệu.");
        if (expiry is null)
            notes.Add("Chưa xác định rõ ngày hết hạn trong tài liệu.");
        var (milestones, mode) = PaymentSchedule(blocks, InternalWordDocument.Blocks(document), notes);
        return new(name, fields, effective, expiry, total, items, notes) { Milestones = milestones, PaymentMode = mode };

        void Put(string key, string value)
        {
            if (key.Length > 0 && value.Length is > 0 and <= 4000 && !value.Contains("{{"))
                fields.TryAdd(key, value);
        }
        DateOnly? DateAfter(string prefix)
        {
            var matches = Regex.Matches(
                all,
                prefix + @"(\d{1,2})(?:\s*tháng\s*|/)(\d{1,2})(?:\s*năm\s*|/)(\d{4})",
                RegexOptions.IgnoreCase
            );
            var dates = matches
                .Select(m =>
                    DateOnly.TryParseExact(
                        $"{m.Groups[1].Value.PadLeft(2, '0')}/{m.Groups[2].Value.PadLeft(2, '0')}/{m.Groups[3].Value}",
                        "dd/MM/yyyy",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var d
                    )
                        ? (DateOnly?)d
                        : null
                )
                .Where(d => d.HasValue)
                .Distinct()
                .ToList();
            return dates.Count == 1 ? dates[0] : null;
        }
    }

    // "Đợt 1: …", "Lần thứ hai - …", "Giai đoạn 3. …": the instalments of a payment clause, one paragraph each.
    private static readonly Regex Instalment = new(
        @"^[\-–•+*]?\s*(?:Đợt|Lần|Giai\s+đoạn)\s+(?:thứ\s+)?(\d{1,2}|nhất|một|hai|ba|bốn|tư|năm|sáu)\s*[:：.\-–]\s*(.+)$",
        RegexOptions.IgnoreCase
    );
    private static readonly string[] Ordinals = ["", "nhất", "hai", "ba", "bốn", "năm", "sáu"];

    /// <summary>
    /// The first run of numbered instalments (Đợt 1, Đợt 2…) in the text, as the draft's payment schedule: the share
    /// ("40%") or amount ("5.000.000 đồng") of each, when it falls due (after signing, or after handover when the text
    /// speaks of acceptance or handover) and the clause it belongs to. Nothing is guessed: unclear instalments are left
    /// to be typed, with a note.
    /// </summary>
    private static (List<DraftMilestone> Milestones, string? Mode) PaymentSchedule(
        List<WordBlock> blocks,
        List<WordBlock> all,
        List<string> notes
    )
    {
        // A Word template's terms are its sections (InternalWordTemplates.Sections): the instalments belong to the section
        // holding them ("Điều 8. Giá trị hợp đồng và thanh toán"), whose key starts with its first paragraph.
        var sectionKeys = InternalWordTemplates.Sections(all).Select(t => t.Key).ToHashSet();
        string SectionOf(string blockId)
        {
            var current = "";
            foreach (var block in all)
            {
                if (sectionKeys.Contains("WORD_" + block.Id))
                    current = "WORD_" + block.Id;
                if (block.Id == blockId)
                    return current;
            }
            return "";
        }
        var found = new List<(int Index, string Text)>();
        for (var i = 0; i < blocks.Count; i++)
        {
            var match = Instalment.Match(Clean(blocks[i].Text));
            if (!match.Success)
            {
                if (found.Count > 0 && i - found[^1].Index > 2)
                    break;
                continue;
            }
            var token = match.Groups[1].Value.ToLowerInvariant();
            var number =
                int.TryParse(token, out var n) ? n
                : token == "một" ? 1
                : token == "tư" ? 4
                : Array.IndexOf(Ordinals, token);
            // Only a run counted from 1: "đào tạo 2 đợt" or a lone "Lần 3" elsewhere is not a schedule.
            if (number != found.Count + 1)
            {
                if (found.Count > 0)
                    break;
                continue;
            }
            found.Add((i, match.Groups[2].Value.Trim()));
        }
        if (found.Count == 0)
            return ([], null);
        var percents = found.Select(f => Regex.Match(f.Text, @"(\d{1,3}(?:[.,]\d{1,2})?)\s*%")).ToList();
        var amounts = found
            .Select(f => Regex.Match(f.Text, @"(\d{1,3}(?:[.,]\d{3})+|\d{4,})\s*(?:đồng|VNĐ|VND|đ\b)", RegexOptions.IgnoreCase))
            .ToList();
        string mode;
        if (percents.All(m => m.Success))
            mode = "PERCENT";
        else if (amounts.All(m => m.Success) && percents.All(m => !m.Success))
            mode = "AMOUNT";
        else
        {
            notes.Add("Văn bản có lịch thanh toán nhưng chưa đọc được tỷ lệ/số tiền của từng đợt; hãy nhập ở Lịch thanh toán.");
            return ([], null);
        }
        var milestones = found
            .Select(
                (f, i) =>
                {
                    var percent =
                        mode == "PERCENT" ? decimal.Parse(percents[i].Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture) : 0;
                    var amount = mode == "AMOUNT" ? Amount(amounts[i].Groups[1].Value) ?? 0 : 0;
                    // Acceptance and handover come after signing, so a line naming both falls due after handover.
                    var anchor = Regex.IsMatch(f.Text, @"nghiệm\s*thu|bàn\s*giao|hoàn\s*thành", RegexOptions.IgnoreCase)
                        ? "HANDOVER"
                        : "SIGNED";
                    var days = Regex.Match(
                        f.Text,
                        @"(?:trong\s*(?:vòng|thời\s*hạn)\s*|sau\s*)(\d{1,3})\s*ngày|(\d{1,3})\s*ngày\s*(?:làm\s*việc\s*)?kể\s*từ",
                        RegexOptions.IgnoreCase
                    );
                    var offset = days.Success ? int.Parse(days.Groups[1].Success ? days.Groups[1].Value : days.Groups[2].Value) : 0;
                    // The share is already in its own box: the condition is what follows it ("sau khi nghiệm thu …"), else the whole line.
                    var share = mode == "PERCENT" ? percents[i] : amounts[i];
                    var after = Regex.Match(
                        f.Text[(share.Index + share.Length)..],
                        @"\b(?:sau|trước|ngay|khi|trong|kể\s*từ|chậm\s*nhất)\b.*$",
                        RegexOptions.IgnoreCase
                    );
                    var condition = after.Success ? char.ToUpper(after.Value[0]) + after.Value[1..] : f.Text;
                    if (condition.Length > 2000)
                        condition = condition[..2000];
                    return new DraftMilestone(
                        "word-" + (i + 1),
                        "Đợt " + (i + 1),
                        SectionOf(blocks[f.Index].Id),
                        percent,
                        amount,
                        anchor,
                        offset,
                        null,
                        condition
                    );
                }
            )
            .ToList();
        if (found.Any(f => Regex.IsMatch(f.Text, @"ngày\s*làm\s*việc", RegexOptions.IgnoreCase)))
            notes.Add("Lịch thanh toán ghi “ngày làm việc”: hệ thống tính theo ngày lịch, hãy kiểm tra số ngày.");
        if (mode == "PERCENT" && milestones.Sum(m => m.Percent) is var sum && sum != 100)
            notes.Add($"Các đợt thanh toán trong văn bản cộng {sum:0.##}%, cần kiểm tra.");
        return (milestones, mode);
    }

    /// <summary>
    /// Bên A written into the Word itself, wherever its party block names a line ("Bên A:", Địa chỉ, Điện thoại, Fax, Mã số thuế,
    /// Đại diện, Chức vụ, Tài khoản số, Tại ngân hàng, Email): the draft's value replaces the template's sample text, so a
    /// template needs no {{…}} for them; a line holding its placeholder gets the same value Fill would give. A line read
    /// unclearly is left as it is (the same lines Extract skips). With clearMissing, a line the draft has no value for is emptied instead of
    /// keeping another company's sample; otherwise it keeps it. Bên B is never touched.
    /// With previous (the values the document was last filled with) what was typed by hand stays: only a value that changed since is
    /// written, and only a line still holding the previous value, a placeholder or the template's sample is emptied.
    /// </summary>
    public static byte[] FillParty(
        byte[] document,
        IReadOnlyDictionary<string, string> values,
        bool clearMissing,
        IReadOnlyDictionary<string, string>? previous = null,
        IReadOnlySet<(string Key, string Value)>? samples = null
    )
    {
        var blocks = InternalWordDocument.Blocks(document);
        var texts = blocks.ToDictionary(b => b.Id, b => b.Text);
        var changed = false;
        var drop = new HashSet<string>();
        // Bên A's representative and title read in bold, as contracts write them.
        var bold = new Dictionary<string, List<WordTextFormat>>();
        static bool strong(PartyHit hit) => hit.Key is "CUSTOMER_CONTACT_NAME" or "CUSTOMER_CONTACT_TITLE";
        foreach (var hit in PartyHits(blocks.Where(b => b.Location.StartsWith("Nội dung")).ToList(), []))
        {
            if (!hit.Key.StartsWith("CUSTOMER_", StringComparison.Ordinal))
                continue;
            var value = values.TryGetValue(hit.Key, out var given) ? Clean(given) : "";
            if (value.Length == 0 && !clearMissing)
                continue;
            if (previous is not null)
            {
                var before = Clean(previous.GetValueOrDefault(hit.Key) ?? "");
                var written = Clean(hit.Value);
                if (
                    value.Length > 0
                        ? value == before
                        : written.Length == 0
                            || (written != before && !written.Contains("{{") && samples?.Contains((hit.Key, written)) != true)
                )
                    continue;
            }
            // The chosen customer has nothing for this line (no fax, no bank…): the line leaves the contract. "Bên A:" itself stays.
            if (value.Length == 0 && hit.Key != "CUSTOMER_COMPANY")
            {
                drop.Add(hit.Label.Id);
                foreach (var cell in hit.ValueBlocks.Where(b => b.TableId != null))
                    drop.Add(cell.Id);
                continue;
            }
            if (hit.ValueBlocks.Count > 0)
            {
                texts[hit.ValueBlocks[0].Id] = value;
                foreach (var rest in hit.ValueBlocks.Skip(1))
                    texts[rest.Id] = "";
                if (strong(hit))
                    bold[hit.ValueBlocks[0].Id] = [new(0, value.Length, Bold: true)];
            }
            else
            {
                var colon = hit.Label.Text.IndexOfAny([':', '：']);
                if (colon < 0)
                    continue;
                texts[hit.Label.Id] = hit.Label.Text[..(colon + 1)] + (value.Length > 0 ? " " + value : "");
                if (strong(hit))
                    bold[hit.Label.Id] = [new(colon + 2, texts[hit.Label.Id].Length, Bold: true)];
            }
            changed = true;
        }
        var edited = changed
            ? InternalWordDocument.Edit(
                document,
                blocks.Select(b => b with { Text = texts[b.Id], Formatting = bold.GetValueOrDefault(b.Id) }).ToList()
            )
            : document;
        return InternalWordDocument.DropLines(edited, drop); // the ids are paragraph positions, unchanged by Edit
    }

    /// <summary>
    /// Writes the values that changed since the last fill into a document edited by hand, leaving the rest of its text alone.
    /// A line whose placeholder is already filled is found by its text as filled before; one edited since, or one that could
    /// stand for something else, is left. Unfilled: the changed values the document still does not show.
    /// </summary>
    /// <param name="source">The document the placeholders were filled in.</param>
    /// <param name="template">The source is a template (or an old contract), so its Bên A lines are samples, not typed for this draft.</param>
    public static (byte[] Bytes, List<string> Unfilled) Refill(
        byte[] document,
        byte[] source,
        IReadOnlyDictionary<string, string> previous,
        IReadOnlyDictionary<string, string> values,
        bool clearMissing,
        bool template
    )
    {
        var sourceBlocks = InternalWordDocument.Blocks(source);
        var samples = template
            ? PartyHits(sourceBlocks.Where(b => b.Location.StartsWith("Nội dung")).ToList(), [])
                .Select(h => (h.Key, Clean(h.Value)))
                .ToHashSet()
            : null;
        var bytes = FillParty(document, values, clearMissing, previous, samples);

        static string Render(string text, IReadOnlyDictionary<string, string> with) =>
            InternalWordDocument.PlaceholderPattern.Replace(text, m =>
                with.GetValueOrDefault(m.Value[2..^2]) is { } v && !string.IsNullOrWhiteSpace(v) ? v : m.Value
            );
        var lines = sourceBlocks
            .Select(b => (Old: Clean(Render(b.Text, previous)), New: Render(b.Text, values)))
            .Where(l => l.Old.Length > 0)
            .GroupBy(l => l.Old)
            .Where(g => g.Select(l => l.New).Distinct().Count() == 1 && Clean(g.First().New) != g.Key)
            .ToDictionary(g => g.Key, g => g.First().New);
        var blocks = InternalWordDocument.Blocks(bytes);
        if (blocks.Any(b => lines.ContainsKey(Clean(b.Text))))
            bytes = InternalWordDocument.Edit(
                bytes,
                blocks.Select(b => lines.TryGetValue(Clean(b.Text), out var text) ? b with { Text = text } : b).ToList()
            );
        bytes = InternalWordDocument.Fill(bytes, values, preserveUnknown: true);

        var result = string.Join("\n", InternalWordDocument.Blocks(bytes).Select(b => Clean(b.Text)));
        var unfilled = values
            .Where(p =>
                !string.IsNullOrWhiteSpace(p.Value)
                && Clean(p.Value) != Clean(previous.GetValueOrDefault(p.Key) ?? "")
                && (
                    p.Key.StartsWith("CUSTOMER_", StringComparison.Ordinal)
                        && !p.Key.StartsWith("CUSTOMER_LIAISON_", StringComparison.Ordinal)
                    || sourceBlocks.Any(b => b.Text.Contains("{{" + p.Key + "}}"))
                )
                && !result.Contains(Clean(p.Value))
            )
            .Select(p => p.Key)
            .ToList();
        return (bytes, unfilled);
    }

    /// <summary>A Bên A / Bên B line the contract writes out: its field, its value, the label's block and, when the value sits
    /// in the next cell (or the next paragraph), the blocks that hold it.</summary>
    private sealed record PartyHit(string Key, string Value, WordBlock Label, List<WordBlock> ValueBlocks);

    private static List<PartyHit> PartyHits(List<WordBlock> blocks, List<string> notes)
    {
        const string labels =
            @"Địa chỉ|Số điện thoại|Điện thoại|Fax|Đại diện|Người đại diện|Chức vụ|Mã số thuế|Tài khoản số|Số tài khoản|Tại ngân hàng|Ngân hàng|Email";
        var labelPattern = new Regex(@"^(" + labels + @")\s*(?:[:：]\s*(.*))?$", RegexOptions.IgnoreCase);
        var boundary = new Regex(@"^(?:Bên\s*[AB]\s*[:：]|Điều\s*\d|Hai bên|Sau khi|Căn cứ)", RegexOptions.IgnoreCase);
        var party = "";
        var hits = new List<PartyHit>();
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            var text = Clean(block.Text);
            var heading = Regex.Match(text, @"^Bên\s*([AB])\s*[:：]\s*(.*)$", RegexOptions.IgnoreCase);
            var label = labelPattern.Match(text);
            string key,
                value;
            if (heading.Success)
            {
                party = heading.Groups[1].Value.ToUpperInvariant() == "A" ? "CUSTOMER" : "PROVIDER";
                key = party == "CUSTOMER" ? "CUSTOMER_COMPANY" : "PROVIDER_LEGAL_NAME";
                value = heading.Groups[2].Value;
            }
            else
            {
                if (boundary.IsMatch(text))
                    party = "";
                if (party.Length == 0 || !label.Success)
                    continue;
                value = label.Groups[2].Value;
                key = label.Groups[1].Value.ToLowerInvariant() switch
                {
                    "địa chỉ" => party + "_ADDRESS",
                    "mã số thuế" => party + "_TAX_CODE",
                    "đại diện" or "người đại diện" => party == "CUSTOMER" ? "CUSTOMER_CONTACT_NAME" : "PROVIDER_REPRESENTATIVE_NAME",
                    "điện thoại" or "số điện thoại" when party == "CUSTOMER" => "CUSTOMER_CONTACT_PHONE",
                    "fax" when party == "CUSTOMER" => "CUSTOMER_FAX",
                    "chức vụ" when party == "CUSTOMER" => "CUSTOMER_CONTACT_TITLE",
                    "tài khoản số" or "số tài khoản" when party == "CUSTOMER" => "CUSTOMER_BANK_ACCOUNT_NUMBER",
                    "tại ngân hàng" or "ngân hàng" when party == "CUSTOMER" => "CUSTOMER_BANK_NAME",
                    "email" when party == "CUSTOMER" => "CUSTOMER_EMAIL",
                    _ => "",
                };
            }
            if (key.Length == 0)
                continue;
            List<WordBlock> valueBlocks = [];
            if (value.Length == 0)
            {
                var next = blocks.Skip(i + 1);
                var candidates = block.TableId is null
                    ? next.Take(1).Where(b => b.TableId is null)
                    : next.TakeWhile(b => b.TableId == block.TableId && b.Row == block.Row)
                        .SkipWhile(b => b.Cell == block.Cell && Clean(b.Text).Length == 0)
                        .TakeWhile(b => b.Cell == block.Cell + 1);
                valueBlocks = candidates.ToList();
                var parts = valueBlocks.Select(b => Clean(b.Text)).ToList();
                // "Bên A:" followed straight by its table, or a label that ends its row ("Fax:" with the number in the same cell,
                // now emptied): the value goes after the colon.
                if ((heading.Success || block.TableId is not null) && parts.Count == 0)
                {
                    hits.Add(new PartyHit(key, "", block, []));
                    continue;
                }
                if (parts.Count == 0 || parts.Any(t => labelPattern.IsMatch(t) || boundary.IsMatch(t)))
                {
                    notes.Add($"Kiểm tra vị trí điền thông tin sau “{text}”.");
                    continue;
                }
                value = string.Join(" ", parts).Trim();
            }
            if (Regex.IsMatch(value, @"(?:^|\s)(?:Fax|Điện thoại|Chức vụ)\s*[:：]", RegexOptions.IgnoreCase))
            {
                notes.Add($"Kiểm tra dòng chứa nhiều trường “{text}”.");
                continue;
            }
            hits.Add(new PartyHit(key, value, block, valueBlocks));
        }
        return hits;
    }

    private static string Clean(string value) => Regex.Replace(value, @"\s+", " ").Trim();

    private static decimal? Amount(string text)
    {
        text = text.Trim().Replace(" ", "");
        if (!Regex.IsMatch(text, @"^(?:\d+|\d{1,3}(?:[.,]\d{3})+)$"))
            return null;
        return decimal.TryParse(text.Replace(".", "").Replace(",", ""), out var value) && value >= 0 && value <= 9999999999999999.99m
            ? value
            : null;
    }
}
