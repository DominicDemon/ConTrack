using ContractManagement.Infrastructure.Persistence.Master;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace ContractManagement.Tests.Infrastructure;

public class InternalWordDetailsTests
{
    private static byte[] Sample(string name = "Công ty thử", string total = "16.000.000")
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(
                new Body(
                    new[]
                    {
                        "HỢP ĐỒNG",
                        "CUNG CẤP PHẦN MỀM",
                        "Số: 123",
                        "Bên A: " + name,
                        "Địa chỉ",
                        "Địa chỉ A",
                        "Mã số thuế",
                        "0101234567",
                        "Bên B: Công ty cung cấp",
                        "Địa chỉ: Địa chỉ B",
                        "Điều 1: Phạm vi",
                        "Bộ luật có hiệu lực ngày 01/01/2006",
                        "Tổng giá trị hợp đồng: " + total + " VNĐ",
                    }.Select(t => new Paragraph(new Run(new Text(t))))
                )
            );
        }
        return stream.ToArray();
    }

    [Fact]
    public void ReadsEditedDocumentPartiesAndExplicitTotalWithoutGuessingDates()
    {
        var result = InternalWordDetails.Extract(Sample(), "file");
        Assert.Equal("HỢP ĐỒNG CUNG CẤP PHẦN MỀM", result.Name);
        Assert.Equal("Công ty thử", result.Fields["CUSTOMER_COMPANY"]);
        Assert.Equal("Địa chỉ A", result.Fields["CUSTOMER_ADDRESS"]);
        Assert.Equal("Địa chỉ B", result.Fields["PROVIDER_ADDRESS"]);
        Assert.Equal(16000000m, result.TotalAmount);
        Assert.Null(result.EffectiveDate);
        Assert.Null(result.ExpireDate);
        var changed = InternalWordDetails.Extract(Sample("Khách đã sửa", "25.000.000"), "file");
        Assert.Equal("Khách đã sửa", changed.Fields["CUSTOMER_COMPANY"]);
        Assert.Equal(25000000m, changed.TotalAmount);
    }

    [Fact]
    public void DoesNotInventAmountsOrInterpretPlaceholdersAsPartyValues()
    {
        var result = InternalWordDetails.Extract(Sample("{{CUSTOMER_COMPANY}}", "chưa thỏa thuận"), "file");
        Assert.False(result.Fields.ContainsKey("CUSTOMER_COMPANY"));
        Assert.Null(result.TotalAmount);
        Assert.Empty(result.Items);
        Assert.Empty(result.Milestones);
        Assert.Null(result.PaymentMode);
    }

    private static Table PartyTable(params string[][] rows) =>
        new(rows.Select(cells => new TableRow(cells.Select(c => new TableCell(new Paragraph(new Run(new Text(c))))))));

    [Fact]
    public void FillsBenAsTableWithTheDraftsValuesAndLeavesBenBAlone()
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
            doc.AddMainDocumentPart().Document = new Document(
                new Body(
                    new Paragraph(new Run(new Text("HỢP ĐỒNG"))),
                    new Paragraph(new Run(new Text("Bên A: CÔNG TY MẪU"))),
                    PartyTable(
                        ["Địa chỉ", "Số 2, ngõ 200, Vĩnh Hưng"],
                        ["Điện thoại", "(+84-4) 3 557-3636", "Fax:", "(+84-4) 3 569-0588"],
                        ["Mã số thuế", "0105801335"],
                        ["Đại diện", "Ông Nguyễn Thành Ý"],
                        ["Chức vụ", "Giám đốc"],
                        ["Tài khoản số", "131986829"],
                        ["Tại ngân hàng", "Ngân hàng TMCP Á Châu"]
                    ),
                    new Paragraph(new Run(new Text("Bên B: CÔNG TY DTC"))),
                    PartyTable(["Đại diện", "Ông Trần Bên B"])
                )
            );
        var values = new Dictionary<string, string>
        {
            ["CUSTOMER_COMPANY"] = "CÔNG TY BA SAO",
            ["CUSTOMER_ADDRESS"] = "Hà Nội",
            ["CUSTOMER_CONTACT_PHONE"] = "0815317158",
            ["CUSTOMER_TAX_CODE"] = "0815317159",
            ["CUSTOMER_CONTACT_NAME"] = "Nguyễn Việt Hoàng",
            ["CUSTOMER_CONTACT_TITLE"] = "Trưởng phòng",
            ["CUSTOMER_BANK_ACCOUNT_NUMBER"] = "999",
            ["CUSTOMER_BANK_NAME"] = "VCB",
        };

        var filled = InternalWordDocument
            .Blocks(InternalWordDetails.FillParty(stream.ToArray(), values, clearMissing: true))
            .Select(b => b.Text)
            .ToList();
        Assert.Contains("Bên A: CÔNG TY BA SAO", filled);
        foreach (
            var value in new[] { "Hà Nội", "0815317158", "0815317159", "Nguyễn Việt Hoàng", "Trưởng phòng", "999", "VCB", "Ông Trần Bên B" }
        )
            Assert.Contains(value, filled);
        // No fax in the draft: the other company's fax goes, and so does its label; the phone beside it stays.
        Assert.DoesNotContain("(+84-4) 3 569-0588", filled);
        Assert.DoesNotContain("Fax:", filled);
        Assert.Contains("Điện thoại", filled);
        Assert.DoesNotContain(filled, t => t.Contains("Nguyễn Thành Ý") || t.Contains("Á Châu"));

        // The representative and the title read in bold, whatever the template's cell had.
        using (var read = new MemoryStream(InternalWordDetails.FillParty(stream.ToArray(), values, clearMissing: true)))
        using (var result = WordprocessingDocument.Open(read, false))
            foreach (var strong in new[] { "Nguyễn Việt Hoàng", "Trưởng phòng" })
                Assert.NotNull(
                    result.MainDocumentPart!.Document!.Body!.Descendants<Run>().Single(r => r.InnerText == strong).RunProperties?.Bold
                );

        // Without a customer yet, a line the draft has no value for keeps the template's text.
        var kept = InternalWordDocument
            .Blocks(InternalWordDetails.FillParty(stream.ToArray(), values, clearMissing: false))
            .Select(b => b.Text);
        Assert.Contains("(+84-4) 3 569-0588", kept);
    }

    [Fact]
    public void RefillingAnEditedWordWritesOnlyWhatChangedAndKeepsWhatWasTyped()
    {
        static byte[] Doc(params string[] lines)
        {
            using var stream = new MemoryStream();
            using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
                doc.AddMainDocumentPart().Document = new Document(new Body(lines.Select(l => new Paragraph(new Run(new Text(l))))));
            return stream.ToArray();
        }
        var source = Doc(
            "Hiệu lực từ {{EFFECTIVE_DATE}}",
            "Hết hạn {{EXPIRE_DATE}}",
            "Bên A: {{CUSTOMER_COMPANY}}",
            "Địa chỉ: {{CUSTOMER_ADDRESS}}",
            "Fax: 024 111",
            "Email: mau@x.vn",
            "Chức vụ: {{CUSTOMER_CONTACT_TITLE}}",
            "Bên B: DTC",
            "Địa chỉ: Hà Nội",
            "Điều 1: Phạm vi"
        );
        // Edited by hand: the address, the fax and a new clause line; the bank line was never there.
        var edited = Doc(
            "Hiệu lực từ 01/01/2026",
            "Hết hạn {{EXPIRE_DATE}}",
            "Bên A: CÔNG TY CŨ",
            "Địa chỉ: Gõ tay",
            "Fax: 0999",
            "Email: mau@x.vn",
            "Chức vụ: Giám đốc",
            "Bên B: DTC",
            "Địa chỉ: Hà Nội",
            "Điều 1: Phạm vi",
            "Điều khoản tự gõ"
        );
        var before = new Dictionary<string, string>
        {
            ["EFFECTIVE_DATE"] = "01/01/2026",
            ["CUSTOMER_COMPANY"] = "CÔNG TY CŨ",
            ["CUSTOMER_ADDRESS"] = "Hà Nội",
            ["CUSTOMER_CONTACT_TITLE"] = "Giám đốc",
        };
        var now = new Dictionary<string, string>
        {
            ["EFFECTIVE_DATE"] = "02/02/2026",
            ["EXPIRE_DATE"] = "03/03/2027",
            ["CUSTOMER_COMPANY"] = "CÔNG TY MỚI",
            ["CUSTOMER_ADDRESS"] = "Hà Nội",
            ["CUSTOMER_CONTACT_TITLE"] = "",
            ["CUSTOMER_BANK_NAME"] = "VCB",
        };

        var (bytes, unfilled) = InternalWordDetails.Refill(edited, source, before, now, clearMissing: true, template: true);

        // The template's sample email and the previous customer's title go; the typed lines stay.
        Assert.Equal(
            [
                "Hiệu lực từ 02/02/2026",
                "Hết hạn 03/03/2027",
                "Bên A: CÔNG TY MỚI",
                "Địa chỉ: Gõ tay",
                "Fax: 0999",
                "Bên B: DTC",
                "Địa chỉ: Hà Nội",
                "Điều 1: Phạm vi",
                "Điều khoản tự gõ",
            ],
            InternalWordDocument.Blocks(bytes).Select(b => b.Text)
        );
        Assert.Equal(["CUSTOMER_BANK_NAME"], unfilled);
    }

    [Fact]
    public void AValueTypedIntoAnEmptyCellTakesTheFontOfTheTextBesideIt()
    {
        // The template's value cell is empty (no run): the typed value must not fall back to the document default font.
        RunProperties Times() => new(new RunFonts { Ascii = "Times New Roman", HighAnsi = "Times New Roman" }, new FontSize { Val = "26" });
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
            doc.AddMainDocumentPart().Document = new Document(
                new Body(
                    new Paragraph(new Run(Times(), new Text("Bên A:"))),
                    new Table(
                        new TableRow(new TableCell(new Paragraph(new Run(Times(), new Text("Địa chỉ")))), new TableCell(new Paragraph()))
                    )
                )
            );
        var filled = InternalWordDetails.FillParty(
            stream.ToArray(),
            new Dictionary<string, string> { ["CUSTOMER_ADDRESS"] = "Hà Nội" },
            clearMissing: false
        );
        using var read = new MemoryStream(filled);
        using var result = WordprocessingDocument.Open(read, false);
        var run = result.MainDocumentPart!.Document!.Body!.Descendants<Run>().Single(r => r.InnerText == "Hà Nội");
        Assert.Equal("Times New Roman", run.RunProperties?.RunFonts?.Ascii?.Value);
        Assert.Equal("26", run.RunProperties?.FontSize?.Val?.Value);
    }

    [Fact]
    public void AnEmptyFaxAtTheEndOfItsRowLeavesTheContract()
    {
        // As some templates write it: Điện thoại | number | "Fax: number" in one last cell; the page has already emptied the number.
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
            doc.AddMainDocumentPart().Document = new Document(
                new Body(
                    new Paragraph(new Run(new Text("Bên A: CÔNG TY BA SAO"))),
                    new Table(
                        new TableRow(
                            new TableCell(new Paragraph(new Run(new Text("Điện thoại")))),
                            new TableCell(new Paragraph(new Run(new Text("0815317159")))),
                            new TableCell(new Paragraph(new Run(new Text("Fax:"))))
                        )
                    )
                )
            );
        var values = new Dictionary<string, string> { ["CUSTOMER_CONTACT_PHONE"] = "0815317159" };
        var cleared = InternalWordDocument
            .Blocks(InternalWordDetails.FillParty(stream.ToArray(), values, clearMissing: true))
            .Select(b => b.Text)
            .ToList();
        Assert.DoesNotContain("Fax:", cleared);
        Assert.Contains("0815317159", cleared);
        values["CUSTOMER_FAX"] = "024 3569 0588";
        var kept = InternalWordDocument
            .Blocks(InternalWordDetails.FillParty(stream.ToArray(), values, clearMissing: true))
            .Select(b => b.Text)
            .ToList();
        Assert.Contains("Fax: 024 3569 0588", kept);
    }

    private static byte[] Text(params string[] lines)
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
            doc.AddMainDocumentPart().Document = new Document(new Body(lines.Select(t => new Paragraph(new Run(new Text(t))))));
        return stream.ToArray();
    }

    [Fact]
    public void ReadsThePaymentScheduleWrittenInTheText()
    {
        // As the BASAO contract writes it.
        var document = Text(
            "HỢP ĐỒNG",
            "Điều 8. Giá trị hợp đồng và thanh toán",
            "8.4 Bảo hành: 12 tháng.",
            "8.5 Thanh toán: Thời gian thanh toán được chia làm 02 đợt",
            "Đợt 1: 40% giá trị phần mềm sau khi ký hợp đồng (trước khi triển khai).",
            "Đợt 2: Thanh toán 60% giá trị phần mềm còn lại sau khi nghiệm thu phần mềm và Bên B xuất hóa đơn cho Bên A.",
            "Điều 9. Điều khoản chung"
        );
        var result = InternalWordDetails.Extract(document, "file");

        Assert.Equal("PERCENT", result.PaymentMode);
        Assert.Equal([40m, 60m], result.Milestones.Select(m => m.Percent));
        Assert.Equal(["SIGNED", "HANDOVER"], result.Milestones.Select(m => m.Anchor));
        Assert.Equal(["Đợt 1", "Đợt 2"], result.Milestones.Select(m => m.Title));
        // The share has its own box: only what follows it is the condition.
        Assert.Equal(
            ["Sau khi ký hợp đồng (trước khi triển khai).", "Sau khi nghiệm thu phần mềm và Bên B xuất hóa đơn cho Bên A."],
            result.Milestones.Select(m => m.Condition)
        );
        // Both belong to the template's term (section) "Điều 8…", as the draft's terms are made on activation.
        var terms = InternalWordTemplates.Sections(InternalWordDocument.Blocks(document));
        var article = terms.Single(t => t.Title.StartsWith("Điều 8")).Key;
        Assert.All(result.Milestones, m => Assert.Equal(article, m.TermKey));
        Assert.DoesNotContain(result.Notes, n => n.Contains("thanh toán"));
    }

    [Fact]
    public void ReadsInstalmentsWrittenAsAmountsWithTheirDays()
    {
        var result = InternalWordDetails.Extract(
            Text(
                "Điều 4. Thanh toán",
                "- Lần 1: 5.000.000 đồng trong vòng 7 ngày kể từ ngày ký.",
                "- Lần 2: 11.000.000 VNĐ trong vòng 15 ngày làm việc sau khi bàn giao."
            ),
            "file"
        );

        Assert.Equal("AMOUNT", result.PaymentMode);
        Assert.Equal([5_000_000m, 11_000_000m], result.Milestones.Select(m => m.Amount));
        Assert.Equal([7, 15], result.Milestones.Select(m => m.OffsetDays));
        Assert.Equal(["SIGNED", "HANDOVER"], result.Milestones.Select(m => m.Anchor));
        Assert.Contains(result.Notes, n => n.Contains("ngày làm việc"));
    }

    [Fact]
    public void LeavesUnclearInstalmentsToBeTyped()
    {
        var mixed = InternalWordDetails.Extract(
            Text("Thanh toán", "Đợt 1: 30% sau khi ký.", "Đợt 2: 5.000.000 đồng sau nghiệm thu."),
            "file"
        );
        Assert.Empty(mixed.Milestones);
        Assert.Contains(mixed.Notes, n => n.Contains("chưa đọc được"));

        var short_ = InternalWordDetails.Extract(Text("Thanh toán", "Đợt 1: 40% sau khi ký.", "Đợt 2: 50% sau nghiệm thu."), "file");
        Assert.Equal(2, short_.Milestones.Count);
        Assert.Contains(short_.Notes, n => n.Contains("cộng 90%"));
    }

    [Fact]
    public void DoesNotTakeOtherCountsForASchedule()
    {
        var result = InternalWordDetails.Extract(
            Text("Bên B đào tạo 2 đợt cho nhân viên.", "Lần 3: kiểm tra định kỳ 10% thiết bị."),
            "file"
        );
        Assert.Empty(result.Milestones);
    }
}
