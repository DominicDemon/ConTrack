using ContractManagement.Domain.Internal;
using ContractManagement.Infrastructure.Persistence.Master;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace ContractManagement.Tests.Infrastructure;

public class WordItemsTableTests
{
    private static TableRow Row(params string[] cells) =>
        new(cells.Select(text => new TableCell(new Paragraph(new Run(new RunProperties(new Bold()), new Text(text))))));

    private static byte[] Contract(params TableRow[] rows)
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            doc.AddMainDocumentPart().Document = new Document(
                new Body(new Paragraph(new Run(new Text("Điều 8. Giá trị hợp đồng"))), new Table(rows))
            );
        }
        return stream.ToArray();
    }

    private static List<List<string>> Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var doc = WordprocessingDocument.Open(stream, false);
        return doc.MainDocumentPart!.Document!.Body!.Descendants<TableRow>()
            .Select(r => r.Elements<TableCell>().Select(c => c.InnerText).ToList())
            .ToList();
    }

    // The table of the screenshot: an item typed in Word, a "Diễn giải" column, a quantity "02" and one that is not a number.
    private static byte[] Screenshot() =>
        Contract(
            Row("Sản phẩm", "Diễn giải", "Số lượng", "Đơn giá (VND)", "Thành tiền (VND)"),
            Row("Phần mềm quản lý căn điện tử", "Phần mềm quản lý căn điện tử trên nền Internet.", "02", "8.000.000", ""),
            Row("Kết nối với phần mềm kế toán", "Đẩy dữ liệu lên Database trung gian", "test", "1.500.000", ""),
            Row("Thuế VAT (8%)", "", "", "", "0"),
            Row("Tổng cộng", "", "", "", "0"),
            Row("Bằng chữ: …")
        );

    [Fact]
    public void Reads_every_named_row_as_an_item_and_the_rate_from_the_VAT_row()
    {
        var (items, vat) = InternalWordDocument.ReadItemsTable(Screenshot(), 10)!.Value;

        Assert.Equal(8, vat);
        Assert.Equal(2, items.Count);
        Assert.Equal(new DraftItem(null, "Phần mềm quản lý căn điện tử", 2, 8_000_000, 0, 0), items[0]);
        Assert.Equal(new DraftItem(null, "Kết nối với phần mềm kế toán", 1, 1_500_000, 0, 0), items[1]);
    }

    [Fact]
    public void Fills_only_the_computed_cells_and_keeps_what_was_typed()
    {
        var content = new DraftContent
        {
            Items =
            [
                new(null, "Phần mềm quản lý căn điện tử", 2, 8_000_000, 0, 0),
                new(null, "Kết nối với phần mềm kế toán", 1, 1_500_000, 0, 0),
            ],
            Totals = new(17_500_000, 0, 1_400_000, 18_900_000),
        };

        var rows = Read(InternalWordDocument.FillItemsTotals(Screenshot(), content));

        Assert.Equal(6, rows.Count);
        Assert.Equal(
            ["Phần mềm quản lý căn điện tử", "Phần mềm quản lý căn điện tử trên nền Internet.", "02", "8.000.000", "16.000.000"],
            rows[1]
        );
        Assert.Equal(["Kết nối với phần mềm kế toán", "Đẩy dữ liệu lên Database trung gian", "test", "1.500.000", "1.500.000"], rows[2]);
        Assert.Equal("1.400.000", rows[3][^1]);
        Assert.Equal("18.900.000", rows[4][^1]);
        Assert.StartsWith("Bằng chữ: Mười tám triệu", rows[5][0]);
    }

    [Fact]
    public void Numbers_the_STT_column_of_named_rows_and_never_reads_it_as_an_item()
    {
        var bytes = Contract(
            Row("STT", "Mô tả", "Số lượng", "Đơn giá", "Thành tiền"),
            Row("", "Phần mềm", "1", "1.000.000", ""),
            Row("7", "", "", "", ""),
            Row("abc", "Đào tạo", "2", "500.000", ""),
            Row("Tổng cộng", "", "", "", "")
        );

        var (items, _) = InternalWordDocument.ReadItemsTable(bytes, 10)!.Value;
        Assert.Equal(["Phần mềm", "Đào tạo"], items.Select(i => i.Name));

        var rows = Read(
            InternalWordDocument.FillItemsTotals(bytes, new DraftContent { Items = items, Totals = new(2_000_000, 0, 200_000, 2_200_000) })
        );
        Assert.Equal("1", rows[1][0]);
        Assert.Equal("7", rows[2][0]);
        Assert.Equal("2", rows[3][0]);
    }

    [Fact]
    public void A_line_with_VAT_slash_is_not_taxed_and_keeps_its_slash()
    {
        var bytes = Contract(
            Row("Hạng mục", "Số lượng", "Đơn giá", "VAT (%)", "Thành tiền"),
            Row("Phần mềm", "1", "1.000.000", "10", ""),
            Row("Đào tạo", "1", "500.000", "/", ""),
            Row("Bảo trì", "1", "300.000", "", ""),
            Row("Thuế VAT (8%)", "", "", "", ""),
            Row("Tổng cộng", "", "", "", "")
        );

        var (items, rate) = InternalWordDocument.ReadItemsTable(bytes, 10)!.Value;
        Assert.Equal([10m, 0m, null], items.Select(i => i.VatPercent));
        Assert.Equal([null, true, null], items.Select(i => i.VatExempt));
        Assert.Equal(["10%", "/", "8%"], items.Select(i => InternalDraftPolicy.VatText(i, 8)));

        var content = new DraftContent
        {
            TemplateId = 1,
            Items = items,
            VatPercent = rate,
        };
        // Đào tạo is not taxed; Bảo trì, with no own VAT, takes the 8% of the VAT row: 100.000 + 0 + 24.000.
        var prepared = InternalDraftPolicy.Prepare(content, new TemplateDefinition(1, "Mẫu", "v1", false, [], []), forPreview: true);
        Assert.Equal(124_000, prepared.Totals.Vat);

        var rows = Read(InternalWordDocument.FillItemsTotals(bytes, prepared));
        Assert.Equal("/", rows[2][3]);
        Assert.Equal("124.000", rows[4][^1]);
    }

    [Fact]
    public void Fills_each_line_amount_after_its_own_VAT()
    {
        var bytes = Contract(
            Row("Hạng mục", "Số lượng", "Đơn giá", "VAT", "Thành tiền", "Thành tiền sau VAT"),
            Row("Phần mềm", "2", "1.000.000", "8%", "", ""),
            Row("Đào tạo", "1", "500.000", "/", "", ""),
            Row("Bảo trì", "1", "300.000", "", "", ""),
            Row("Thuế VAT (10%)", "", "", "", "", ""),
            Row("Tổng cộng", "", "", "", "", "")
        );

        var (items, rate) = InternalWordDocument.ReadItemsTable(bytes, 10)!.Value;
        var prepared = InternalDraftPolicy.Prepare(
            new DraftContent
            {
                TemplateId = 1,
                Items = items,
                VatPercent = rate,
            },
            new TemplateDefinition(1, "Mẫu", "v1", false, [], []),
            forPreview: true
        );
        var rows = Read(InternalWordDocument.FillItemsTotals(bytes, prepared));

        Assert.Equal(["2.000.000", "2.160.000"], rows[1][4..]); // 8% of its own
        Assert.Equal(["500.000", "500.000"], rows[2][4..]); // not taxed
        Assert.Equal(["300.000", "330.000"], rows[3][4..]); // the 10% of the VAT row
        Assert.Equal("190.000", rows[4][4]);
        Assert.Equal(["", "2.990.000"], rows[5][4..]); // the total goes under "after VAT": 2.160.000 + 500.000 + 330.000
    }

    private static byte[] Discounted(string first, string second) =>
        Contract(
            Row("Hạng mục", "Số lượng", "Đơn giá", "Giảm giá", "Thành tiền", "Thành tiền sau VAT"),
            Row("Phần mềm", "1", "10.000.000", first, "", ""),
            Row("Đào tạo", "2", "1.000.000", second, "", ""),
            Row("Cộng", "", "", "", "", ""),
            Row("Chiết khấu", "", "", "", "", ""),
            Row("Thuế VAT (10%)", "", "", "", "", ""),
            Row("Tổng cộng", "", "", "", "", "")
        );

    [Fact]
    public void Reads_a_discount_column_and_taxes_the_discounted_amount()
    {
        var bytes = Discounted("10%", "500.000");
        var (items, rate) = InternalWordDocument.ReadItemsTable(bytes, 10)!.Value;
        Assert.Equal((10m, 0m), (items[0].DiscountPercent, items[0].DiscountAmount));
        Assert.Equal((0m, 500_000m), (items[1].DiscountPercent, items[1].DiscountAmount));

        var prepared = InternalDraftPolicy.Prepare(
            new DraftContent
            {
                TemplateId = 1,
                Items = items,
                VatPercent = rate,
            },
            new TemplateDefinition(1, "Mẫu", "v1", false, [], []),
            forPreview: true
        );
        // 12.000.000 − (1.000.000 + 500.000) = 10.500.000; VAT 10% on it = 1.050.000.
        Assert.Equal(new DraftTotals(12_000_000, 1_500_000, 1_050_000, 11_550_000), prepared.Totals);

        var rows = Read(InternalWordDocument.FillItemsTotals(bytes, prepared));
        Assert.Equal(["10.000.000", "9.900.000"], rows[1][4..]); // (10.000.000 − 1.000.000) + 10%
        Assert.Equal(["2.000.000", "1.650.000"], rows[2][4..]); // (2.000.000 − 500.000) + 10%
        Assert.Equal("10.500.000", rows[3][4]); // Cộng, after the discount
        Assert.Equal("1.500.000", rows[4][4]); // Chiết khấu
        Assert.Equal("1.050.000", rows[5][4]);
        Assert.Equal(["", "11.550.000"], rows[6][4..]);
        Assert.Equal("10%", rows[1][3]); // what was typed stays
    }

    [Fact]
    public void A_discount_larger_than_its_line_is_refused() =>
        Assert.Throws<ArgumentException>(() =>
            InternalDraftPolicy.Prepare(
                new DraftContent
                {
                    TemplateId = 1,
                    Items = InternalWordDocument.ReadItemsTable(Discounted("", "3.000.000"), 10)!.Value.Items,
                    VatPercent = 10,
                },
                new TemplateDefinition(1, "Mẫu", "v1", false, [], []),
                forPreview: true
            )
        );

    [Fact]
    public void A_line_not_taxed_has_no_VAT_whatever_its_rate_and_keeps_the_flag_in_JSON()
    {
        // Typed in the form: not taxed, with a stale 10% left over from before.
        var content = new DraftContent
        {
            TemplateId = 1,
            VatPercent = 8,
            Items = [new(null, "Đào tạo", 1, 500_000, 0, 0, null, 10, true), new(null, "Phần mềm", 1, 1_000_000, 0, 0)],
        };
        var prepared = InternalDraftPolicy.Prepare(content, new TemplateDefinition(1, "Mẫu", "v1", false, [], []), forPreview: true);

        Assert.Equal(80_000, prepared.Totals.Vat);
        Assert.Equal((0m, true), (prepared.Items[0].VatPercent, prepared.Items[0].VatExempt));
        var json = System.Text.Json.JsonSerializer.Serialize(
            prepared.Items,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
        );
        Assert.Contains("\"vatExempt\":true", json);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "vatExempt"));
    }

    [Theory]
    [InlineData("/", 0)]
    [InlineData(" KCT ", 0)]
    [InlineData("Không chịu thuế", 0)]
    [InlineData("8%", 8)]
    public void Reads_a_line_VAT(string text, decimal expected) => Assert.Equal(expected, InternalWordDocument.ParseVat(text));

    [Theory]
    [InlineData("8.000.000", 8_000_000)]
    [InlineData("16,000,000", 16_000_000)]
    [InlineData("1,5", 1.5)]
    [InlineData("10 %", 10)]
    [InlineData("500.000 VNĐ", 500_000)]
    public void Parses_amounts_as_contracts_write_them(string text, decimal expected) =>
        Assert.Equal(expected, InternalWordDocument.ParseAmount(text));

    [Fact]
    public void Reads_the_total_of_a_price_table_that_is_not_an_items_table()
    {
        // A maintenance fee table: no "Số lượng" / "Đơn giá", only the total row the user types.
        var fees = Contract(
            Row("Nội dung", "Hạn bảo trì", "Phí bảo trì hàng năm (VNĐ/Năm)"),
            Row("Phí duy trì phần mềm", "31/12/2027", "12.000.000"),
            Row("Thuế VAT (Thuộc dạng không chịu thuế)", ""),
            Row("Tổng cộng", "12.000.000"),
            Row("Bằng chữ:…./.", "")
        );
        Assert.False(InternalWordDocument.HasItemsTable(fees));
        Assert.Equal(12000000m, InternalWordDocument.ReadTableTotal(fees));
        Assert.Null(InternalWordDocument.ReadTableTotal(Contract(Row("Tổng cộng", ""))));
        // An items table (BASAO) left without priced rows, only its "Tổng cộng" typed: the typed total is read.
        var typedOnly = Contract(
            Row("Sản phẩm", "Diễn giải", "Số lượng", "Đơn giá (VNĐ)", "Thành tiền (VNĐ)"),
            Row("", "", "", "", ""),
            Row("Thuế VAT (0%)", "", "", "", ""),
            Row("Tổng cộng", "", "", "", "2.000.000")
        );
        Assert.Empty(InternalWordDocument.ReadItemsTable(typedOnly, 0)!.Value.Items);
        Assert.Equal(2000000m, InternalWordDocument.ReadTableTotal(typedOnly));
    }

    [Theory]
    [InlineData("Tổng cộng")]
    [InlineData("Tổng tiền")]
    [InlineData("Tổng")]
    [InlineData("TỔNG:")]
    [InlineData("Tổng thành tiền")]
    [InlineData("Tổng tiền (đã gồm VAT)")]
    public void Every_total_label_gives_the_contract_value(string label)
    {
        Assert.Equal(
            12_000_000m,
            InternalWordDocument.ReadTableTotal(Contract(Row("Nội dung", "Phí"), Row("Bảo trì", "12.000.000"), Row(label, "12.000.000")))
        );
        // In an items table the same label takes the computed total, also under an empty STT cell.
        var bytes = Contract(
            Row("STT", "Tên", "Số lượng", "Đơn giá", "Thành tiền"),
            Row("1", "Phần mềm", "2", "1.000.000", ""),
            Row("", label, "", "", "")
        );
        var (items, rate) = InternalWordDocument.ReadItemsTable(bytes, 10)!.Value;
        Assert.Equal("Phần mềm", Assert.Single(items).Name);
        var rows = Read(InternalWordDocument.FillItemsTotals(bytes, Priced(items, rate)));
        Assert.Equal(["", label, "", "", "2.200.000"], rows[2]);
    }

    private static DraftContent Priced(List<DraftItem> items, decimal rate) =>
        InternalDraftPolicy.Prepare(
            new DraftContent
            {
                TemplateId = 1,
                Items = items,
                VatPercent = rate,
            },
            new TemplateDefinition(1, "Mẫu", "v1", false, [], []),
            forPreview: true
        );

    [Fact]
    public void Tells_the_amount_before_tax_and_the_tax_from_the_total_and_keeps_an_item_named_Tong_dai()
    {
        var bytes = Contract(
            Row("Tên hàng", "Số lượng", "Đơn giá", "Thành tiền"),
            Row("Tổng đài ảo", "1", "1.000.000", ""),
            Row("Phần mềm", "1", "2.000.000", ""),
            Row("Tổng tiền trước thuế", "", "", ""),
            Row("Tổng tiền thuế (8%)", "", "", ""),
            Row("Tổng tiền sau thuế", "", "", "")
        );
        var (items, rate) = InternalWordDocument.ReadItemsTable(bytes, 10)!.Value;
        Assert.Equal(["Tổng đài ảo", "Phần mềm"], items.Select(i => i.Name));
        Assert.Equal(8, rate);
        var rows = Read(InternalWordDocument.FillItemsTotals(bytes, Priced(items, rate)));
        Assert.Equal(["3.000.000", "240.000", "3.240.000"], rows.Skip(3).Select(r => r[3]));
    }

    [Fact]
    public void A_table_total_is_the_last_one_after_tax_and_never_a_count_or_an_instalment()
    {
        Assert.Equal(
            11_000_000m,
            InternalWordDocument.ReadTableTotal(
                Contract(
                    Row("Tổng tiền", "10.000.000"),
                    Row("Tổng thuế VAT", "1.000.000"),
                    Row("Tổng cộng", "11.000.000"),
                    Row("Tổng thanh toán đợt 1", "5.000.000")
                )
            )
        );
        Assert.Equal(10_000_000m, InternalWordDocument.ReadTableTotal(Contract(Row("Tổng tiền trước thuế", "10.000.000"))));
        Assert.Null(InternalWordDocument.ReadTableTotal(Contract(Row("Tổng", "30"))));
    }

    [Theory]
    [InlineData("Tổng giá trị hợp đồng (đã gồm VAT): 0 VND.", "Tổng giá trị hợp đồng (đã gồm VAT): 2.200.000 VND.")]
    [InlineData(
        "Tổng giá trị hợp đồng là 14.000.000 đồng (Bằng chữ: Mười bốn triệu đồng)",
        "Tổng giá trị hợp đồng là 2.200.000 đồng (Bằng chữ: Hai triệu hai trăm nghìn đồng chẵn)"
    )]
    [InlineData(
        "Phạt 8% tổng giá trị hợp đồng nhưng không quá 50.000.000 đồng",
        "Phạt 8% tổng giá trị hợp đồng nhưng không quá 50.000.000 đồng"
    )]
    [InlineData("Tổng giá trị hợp đồng (chưa gồm VAT): 2.000.000 VND", "Tổng giá trị hợp đồng (chưa gồm VAT): 2.000.000 VND")]
    [InlineData("Thanh toán 50% tổng giá trị hợp đồng: 30 ngày", "Thanh toán 50% tổng giá trị hợp đồng: 30 ngày")]
    public void The_total_written_in_the_text_follows_the_table(string text, string expected)
    {
        using var stream = new MemoryStream();
        stream.Write(
            Contract(Row("Tên", "Số lượng", "Đơn giá", "Thành tiền"), Row("Phần mềm", "2", "1.000.000", ""), Row("Tổng", "", "", ""))
        );
        using (var doc = WordprocessingDocument.Open(stream, true))
            doc.MainDocumentPart!.Document!.Body!.Append(new Paragraph(new Run(new Text(text))));
        var filled = InternalWordDocument.FillItemsTotals(stream.ToArray(), Priced([new(null, "Phần mềm", 2, 1_000_000, 0, 0)], 10));
        Assert.Equal(expected, InternalWordDocument.Blocks(filled)[^1].Text);
    }

    [Fact]
    public void Tells_whether_a_file_has_an_items_table_and_counts_its_fields()
    {
        Assert.True(InternalWordDocument.HasItemsTable(Screenshot()));
        Assert.False(InternalWordDocument.HasItemsTable(Contract(Row("Bên A", "Bên B"))));
        Assert.Equal(2, InternalWordDocument.PlaceholderPattern.Count("Bên A: {{CUSTOMER_COMPANY}}, ngày {{EFFECTIVE_DATE}}, {{sai}}"));
    }

    // "Bên B: CÔNG TY TNHH …" as LibreOffice writes a converted .doc: the look on the paragraph, the second run with none.
    private static byte[] LibreOfficeParagraph(string application)
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var look = () =>
                new OpenXmlElement[]
                {
                    new RunFonts { Ascii = "Times New Roman", HighAnsi = "Times New Roman" },
                    new Bold(),
                };
            doc.AddMainDocumentPart().Document = new Document(
                new Body(
                    new Paragraph(
                        new ParagraphProperties(new ParagraphMarkRunProperties(look())),
                        new Run(new RunProperties(look()), new Text("Bên B: CÔNG TY TN")),
                        new Run(new RunProperties(), new Text("HH CÔNG NGHỆ DTC"))
                    )
                )
            );
            doc.AddExtendedFilePropertiesPart().Properties = new DocumentFormat.OpenXml.ExtendedProperties.Properties(
                new DocumentFormat.OpenXml.ExtendedProperties.Application(application)
            );
        }
        return stream.ToArray();
    }

    private static List<RunProperties?> RunLooks(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var doc = WordprocessingDocument.Open(stream, false);
        return doc.MainDocumentPart!.Document!.Body!.Descendants<Run>().Select(r => r.RunProperties).ToList();
    }

    [Fact]
    public void A_run_LibreOffice_left_without_a_look_takes_its_paragraphs()
    {
        var looks = RunLooks(InternalWordDocument.RestoreParagraphLook(LibreOfficeParagraph("LibreOffice/26.8.2.2$Windows_X86_64")));

        Assert.Equal("Times New Roman", looks[1]?.RunFonts?.Ascii?.Value);
        Assert.NotNull(looks[1]?.Bold);
    }

    [Fact]
    public void A_run_with_only_bold_takes_the_paragraphs_font_and_size()
    {
        // As in the stored template: "HH CÔNG NGHỆ…" kept its bold but no font or size, so Word showed it in Calibri 11.
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var look = () =>
                new OpenXmlElement[]
                {
                    new RunFonts { Ascii = "Times New Roman", HighAnsi = "Times New Roman" },
                    new Bold(),
                    new FontSize { Val = "24" },
                };
            doc.AddMainDocumentPart().Document = new Document(
                new Body(
                    new Paragraph(
                        new ParagraphProperties(new ParagraphMarkRunProperties(look())),
                        new Run(new RunProperties(look()), new Text("Bên B: CÔNG TY TN")),
                        new Run(new RunProperties(new Bold { Val = true }, new Italic()), new Text("HH CÔNG NGHỆ DTC")),
                        new Run(new RunProperties(new RunStyle { Val = "Strong" }), new Text(" bản)."))
                    )
                )
            );
            doc.AddExtendedFilePropertiesPart().Properties = new DocumentFormat.OpenXml.ExtendedProperties.Properties(
                new DocumentFormat.OpenXml.ExtendedProperties.Application("LibreOffice/26.2.7.3$Windows_X86_64")
            );
        }

        var looks = RunLooks(InternalWordDocument.RestoreParagraphLook(stream.ToArray()));

        Assert.Equal("Times New Roman", looks[1]?.RunFonts?.Ascii?.Value);
        Assert.Equal("24", looks[1]?.FontSize?.Val?.Value);
        Assert.NotNull(looks[1]?.Italic);
        Assert.Equal(["rFonts", "b", "i", "sz"], looks[1]!.ChildElements.Select(e => e.LocalName));
        // A character style gives the run its look: left alone.
        Assert.Null(looks[2]?.RunFonts);
    }

    [Fact]
    public async Task An_uploaded_docx_comes_back_byte_for_byte_so_a_stored_template_keeps_its_hash()
    {
        var docx = LibreOfficeParagraph("LibreOffice/26.8.2.2$Windows_X86_64");
        var normalized = await new InternalWordDocument(null!).Normalize(new("mau.docx", Convert.ToBase64String(docx)), default);

        Assert.Equal(docx, normalized);
    }

    [Fact]
    public void A_file_from_Word_is_left_as_it_is()
    {
        var word = LibreOfficeParagraph("Microsoft Office Word");
        Assert.Same(word, InternalWordDocument.RestoreParagraphLook(word));
    }

    [Fact]
    public void A_file_without_an_items_table_has_no_items_and_is_left_alone()
    {
        var other = Contract(Row("Bên A", "Bên B"));
        Assert.Null(InternalWordDocument.ReadItemsTable(other, 10));
        Assert.Same(other, InternalWordDocument.FillItemsTotals(other, new DraftContent()));
    }
}
