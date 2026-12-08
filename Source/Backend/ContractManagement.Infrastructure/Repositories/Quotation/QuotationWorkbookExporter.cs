using System.Globalization;
using ContractManagement.Domains.DTOs.Requests.Quotation;
using ContractManagement.Domains.DTOs.Responses.Quotation;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace ContractManagement.Domains.Services.Quotation;

/// <summary>Creates a customer-ready quotation worksheet from the persisted version snapshot.</summary>
internal static class QuotationWorkbookExporter
{
    private const uint TitleStyle = 1;
    private const uint MetadataLabelStyle = 2;
    private const uint MetadataValueStyle = 3;
    private const uint SectionStyle = 4;
    private const uint ColumnHeaderStyle = 5;
    private const uint TextCellStyle = 6;
    private const uint CenterCellStyle = 7;
    private const uint AmountCellStyle = 8;
    private const uint PercentCellStyle = 9;
    private const uint SummaryLabelStyle = 10;
    private const uint SummaryAmountStyle = 11;
    private const uint TermsTitleStyle = 12;
    private const uint TermsTextStyle = 13;

    public static byte[] Export(QuotationWorkflowResponse quotation)
    {
        IReadOnlyList<QuotationSectionRequest> sections = quotation.Sections.Count > 0 ? quotation.Sections :
            [new("legacy", "Chi tiết báo giá", (quotation.Columns.Count > 0 ? quotation.Columns :
                [new("product", "Sản phẩm - Mã"), new("description", "Diễn giải"), new("unit", "ĐVT"), new("quantity", "SL"), new("unitPrice", "Đơn giá"), new("lineTotal", "Thành tiền")]).ToList())];
        var widestColumns = sections.OrderByDescending(section => section.Columns.Count).First().Columns;
        var tableColumnCount = widestColumns.Count;
        var lastTableColumn = ColumnName(tableColumnCount);
        var metadataWidth = sections.Max(section => section.Columns.Sum(column => ColumnWidth(column.Key)));
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook, true))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            var stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();
            stylesPart.Stylesheet = CreateStylesheet(quotation.CurrencyCode);
            stylesPart.Stylesheet.Save();

            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            var sheetData = new SheetData();
            var worksheet = new Worksheet(
                new SheetProperties(new PageSetupProperties { FitToPage = true }),
                new SheetViews(new SheetView
                {
                    WorkbookViewId = 0,
                    ShowGridLines = false,
                    Pane = new Pane { TopLeftCell = "A9", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen }
                }),
                new SheetFormatProperties { DefaultRowHeight = 20 },
                CreateColumns(sections),
                sheetData);
            worksheetPart.Worksheet = worksheet;

            var merges = new MergeCells();
            AddRow(sheetData, 1, 34, [TextCell("BÁO GIÁ", TitleStyle)]);
            Merge(merges, $"A1:{lastTableColumn}1");
            AddMetadataRow(sheetData, merges, 2, "Số báo giá", quotation.Number, tableColumnCount, metadataWidth);
            AddMetadataRow(sheetData, merges, 3, "Khách hàng", quotation.CustomerName ?? quotation.CustomerId.ToString(CultureInfo.InvariantCulture), tableColumnCount, metadataWidth);
            AddMetadataRow(sheetData, merges, 4, "Tên báo giá", quotation.Title, tableColumnCount, metadataWidth, "Tiền tệ", quotation.CurrencyCode);
            AddMetadataRow(sheetData, merges, 5, "Ngày phát hành", quotation.IssueDate.ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("vi-VN")), tableColumnCount, metadataWidth,
                "Hiệu lực đến", quotation.ExpirationDate.ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("vi-VN")));
            if (!string.IsNullOrWhiteSpace(quotation.Description))
            {
                AddMetadataRow(sheetData, merges, 6, "Phạm vi / ghi chú", quotation.Description, tableColumnCount, metadataWidth);
                AddRow(sheetData, 7, 8, []);
            }
            else AddRow(sheetData, 6, 8, []);

            var rowNumber = 8;
            foreach (var section in sections)
            {
                var columns = section.Columns;
                AddRow(sheetData, rowNumber, 23, [TextCell(section.Title, SectionStyle)]);
                Merge(merges, $"A{rowNumber}:{ColumnName(columns.Count)}{rowNumber}");
                rowNumber++;
                AddRow(sheetData, rowNumber, 34, columns.Select(column => TextCell(column.Label, ColumnHeaderStyle)));
                rowNumber++;
                foreach (var item in quotation.Items.Where(item => item.SectionKey == section.Key))
                {
                    var displayValues = columns.Select(column => ItemText(item, column.Key)).ToArray();
                    var wrappedLines = columns.Select((column, index) => EstimateWrappedLines(displayValues[index], ColumnWidth(column.Key))).DefaultIfEmpty(1).Max();
                    var row = new Row { RowIndex = (uint)rowNumber, Height = Math.Min(409, Math.Max(30, 16 * wrappedLines + 8)), CustomHeight = true };
                    foreach (var column in columns) row.Append(ItemCell(item, column.Key));
                    sheetData.Append(row);
                    rowNumber++;
                }
                var sectionItems = quotation.Items.Where(item => item.SectionKey == section.Key).ToArray();
                var sectionTotals = QuotationSectionPricing.Calculate(sectionItems);
                AddSummaryRow(sheetData, merges, rowNumber++, "Tạm tính phần", sectionTotals.Subtotal, false, columns.Count);
                AddSummaryRow(sheetData, merges, rowNumber++, "Chiết khấu phân bổ", sectionTotals.Discount, false, columns.Count);
                AddSummaryRow(sheetData, merges, rowNumber++, "Cộng trước thuế", sectionTotals.Subtotal - sectionTotals.Discount, false, columns.Count);
                foreach (var tax in sectionTotals.TaxBreakdown)
                    AddSummaryRow(sheetData, merges, rowNumber++, tax.Rate == 0 ? "VAT không chịu thuế" : $"VAT {tax.Rate:0.##}%", tax.Amount, false, columns.Count);
                AddSummaryRow(sheetData, merges, rowNumber++, "Tổng VAT", sectionTotals.Tax, false, columns.Count);
                AddSummaryRow(sheetData, merges, rowNumber++, "TỔNG PHẦN", sectionTotals.Total, true, columns.Count);
                rowNumber++;
            }
            AddRow(sheetData, rowNumber, 26, [TextCell("TỔNG HỢP BÁO GIÁ", SectionStyle)]);
            Merge(merges, $"A{rowNumber}:{lastTableColumn}{rowNumber}");
            rowNumber++;
            AddSummaryRow(sheetData, merges, rowNumber++, "Tạm tính", quotation.Subtotal, false, widestColumns.Count);
            AddSummaryRow(sheetData, merges, rowNumber++, "Chiết khấu", quotation.DiscountAmount, false, widestColumns.Count);
            AddSummaryRow(sheetData, merges, rowNumber++, "Thuế VAT", quotation.TaxAmount, false, widestColumns.Count);
            AddSummaryRow(sheetData, merges, rowNumber++, "TỔNG CỘNG", quotation.GrandTotal, true, widestColumns.Count);
            rowNumber++;
            if (!string.IsNullOrWhiteSpace(quotation.TermsAndConditions))
            {
                AddRow(sheetData, rowNumber++, 23, [TextCell("ĐIỀU KHOẢN VÀ ĐIỀU KIỆN", TermsTitleStyle)]);
                Merge(merges, $"A{rowNumber - 1}:{lastTableColumn}{rowNumber - 1}");
                var termsHeight = Math.Max(36, Math.Min(120, 18 * (1 + quotation.TermsAndConditions.Length / 90)));
                AddRow(sheetData, rowNumber, termsHeight, [TextCell(quotation.TermsAndConditions, TermsTextStyle)]);
                Merge(merges, $"A{rowNumber}:{lastTableColumn}{rowNumber}");
            }

            worksheet.Append(merges);
            worksheet.Append(new PageMargins { Left = 0.25, Right = 0.25, Top = 0.5, Bottom = 0.5, Header = 0.2, Footer = 0.2 });
            worksheet.Append(new PageSetup { PaperSize = 9, Orientation = OrientationValues.Landscape, FitToWidth = 1, FitToHeight = 0 });
            var sheets = workbookPart.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet { Id = workbookPart.GetIdOfPart(worksheetPart), SheetId = 1, Name = "Báo giá" });
            workbookPart.Workbook.Save();
        }
        return stream.ToArray();
    }

    private static Columns CreateColumns(IReadOnlyList<QuotationSectionRequest> sections)
    {
        var columns = new Columns();
        var count = sections.Max(section => section.Columns.Count);
        for (var index = 0; index < count; index++)
        {
            var width = sections.Where(section => section.Columns.Count > index)
                .Select(section => ColumnWidth(section.Columns[index].Key)).DefaultIfEmpty(12).Max();
            columns.Append(new Column { Min = (uint)index + 1, Max = (uint)index + 1, Width = width, CustomWidth = true });
        }
        return columns;
    }

    private static double ColumnWidth(string key) => key switch
    {
        "product" => 30, "description" => 38, "specifications" => 42, "origin" => 18,
        "unit" => 12, "quantity" => 10, "unitPrice" or "lineTotal" or "discountAmount" => 18,
        "taxRate" => 12, _ => 32
    };

    private static int EstimateWrappedLines(string value, double width)
    {
        if (string.IsNullOrEmpty(value)) return 1;
        var charsPerLine = Math.Max(8, (int)(width * 1.35));
        return value.Split('\n').Sum(line => Math.Max(1, (int)Math.Ceiling(line.Length / (double)charsPerLine)));
    }

    private static string ItemText(QuotationWorkflowItemResponse item, string key) => key switch
    {
        "product" => string.Join("\n", new[] { item.ProductCode, item.Name }.Where(x => !string.IsNullOrWhiteSpace(x))),
        "description" => item.Description ?? string.Empty,
        "unit" => item.Unit ?? string.Empty,
        "quantity" => item.Quantity.ToString(CultureInfo.InvariantCulture),
        "unitPrice" => item.UnitPrice.ToString(CultureInfo.InvariantCulture),
        "lineTotal" => (item.Quantity * item.UnitPrice).ToString(CultureInfo.InvariantCulture),
        "discountAmount" => item.DiscountAmount.ToString(CultureInfo.InvariantCulture),
        "taxRate" => item.TaxRate == 0 ? "Không chịu thuế" : $"{item.TaxRate:0.##}%",
        _ => item.ColumnValues.TryGetValue(key, out var value) ? value : string.Empty
    };

    private static void AddMetadataRow(SheetData data, MergeCells merges, int rowIndex, string label, string value, int columnCount, double availableWidth,
        string? secondLabel = null, string? secondValue = null)
    {
        var secondLabelColumn = Math.Max(3, columnCount / 2 + 1);
        var firstValueWidth = Math.Max(8, availableWidth * (secondLabel is null ? columnCount - 1d : secondLabelColumn - 2d) / columnCount);
        var secondValueWidth = Math.Max(8, availableWidth * (columnCount - secondLabelColumn) / columnCount);
        var wrappedLines = Math.Max(EstimateWrappedLines(value, firstValueWidth), secondValue is null ? 1 : EstimateWrappedLines(secondValue, secondValueWidth));
        var rowHeight = Math.Min(240, Math.Max(23, 16 * wrappedLines + 8));
        var row = new Row { RowIndex = (uint)rowIndex, Height = rowHeight, CustomHeight = true };
        row.Append(TextCell(label, MetadataLabelStyle, 1, rowIndex));
        row.Append(TextCell(value, MetadataValueStyle, 2, rowIndex));
        if (secondLabel is not null && secondValue is not null)
        {
            row.Append(TextCell(secondLabel, MetadataLabelStyle, secondLabelColumn, rowIndex));
            row.Append(TextCell(secondValue, MetadataValueStyle, secondLabelColumn + 1, rowIndex));
            MergeIfNeeded(merges, 2, secondLabelColumn - 1, rowIndex);
            MergeIfNeeded(merges, secondLabelColumn + 1, columnCount, rowIndex);
        }
        else MergeIfNeeded(merges, 2, columnCount, rowIndex);
        data.Append(row);
    }

    private static void MergeIfNeeded(MergeCells merges, int firstColumn, int lastColumn, int rowIndex)
    {
        if (lastColumn > firstColumn) Merge(merges, $"{ColumnName(firstColumn)}{rowIndex}:{ColumnName(lastColumn)}{rowIndex}");
    }

    private static void AddSummaryRow(SheetData data, MergeCells merges, int rowIndex, string label, decimal value, bool grandTotal, int columnCount)
    {
        var row = new Row { RowIndex = (uint)rowIndex, Height = grandTotal ? 27 : 22, CustomHeight = true };
        row.Append(TextCell(label, grandTotal ? SummaryLabelStyle : MetadataLabelStyle, 1, rowIndex));
        row.Append(NumberCell(value, grandTotal ? SummaryAmountStyle : AmountCellStyle, columnCount, rowIndex));
        data.Append(row);
        Merge(merges, $"A{rowIndex}:{ColumnName(columnCount - 1)}{rowIndex}");
    }

    private static Cell ItemCell(QuotationWorkflowItemResponse item, string key) => key switch
    {
        "product" => TextCell(string.Join("\n", new[] { item.ProductCode, item.Name }.Where(x => !string.IsNullOrWhiteSpace(x))), TextCellStyle),
        "description" => TextCell(item.Description ?? string.Empty, TextCellStyle),
        "unit" => TextCell(item.Unit ?? string.Empty, CenterCellStyle),
        "quantity" => NumberCell(item.Quantity, CenterCellStyle),
        "unitPrice" => NumberCell(item.UnitPrice, AmountCellStyle),
        "lineTotal" => NumberCell(item.Quantity * item.UnitPrice, AmountCellStyle),
        "discountAmount" => NumberCell(item.DiscountAmount, AmountCellStyle),
        "taxRate" => TextCell(item.TaxRate == 0 ? "Không chịu thuế" : $"{item.TaxRate:0.##}%", TextCellStyle),
        _ => TextCell(item.ColumnValues.TryGetValue(key, out var value) ? value : string.Empty, TextCellStyle)
    };

    private static void AddRow(SheetData data, int rowIndex, double height, IEnumerable<Cell> cells)
    {
        var row = new Row { RowIndex = (uint)rowIndex, Height = height, CustomHeight = true };
        row.Append(cells);
        data.Append(row);
    }

    private static Cell TextCell(string value, uint style, int column = 0, int row = 0) => new()
    {
        CellReference = column == 0 ? null : $"{ColumnName(column)}{row}",
        DataType = CellValues.InlineString,
        StyleIndex = style,
        InlineString = new InlineString(new Text(value) { Space = SpaceProcessingModeValues.Preserve })
    };

    private static Cell NumberCell(decimal value, uint style, int column = 0, int row = 0) => new()
    {
        CellReference = column == 0 ? null : $"{ColumnName(column)}{row}",
        DataType = CellValues.Number,
        StyleIndex = style,
        CellValue = new CellValue(value.ToString(CultureInfo.InvariantCulture))
    };

    private static string ColumnName(int column)
    {
        var name = string.Empty;
        while (column > 0)
        {
            column--;
            name = (char)('A' + column % 26) + name;
            column /= 26;
        }
        return name;
    }

    private static void Merge(MergeCells merges, string reference) => merges.Append(new MergeCell { Reference = reference });

    private static Stylesheet CreateStylesheet(string currencyCode)
    {
        var isVnd = currencyCode.Equals("VND", StringComparison.OrdinalIgnoreCase);
        var numberFormat = isVnd ? "#,##0;[Red]-#,##0" : $"#,##0.00 \"{currencyCode}\";[Red]-#,##0.00 \"{currencyCode}\"";
        var fonts = new Fonts(
            new Font(new FontSize { Val = 10 }, new Color { Rgb = "FF17252B" }, new FontName { Val = "Arial" }),
            new Font(new Bold(), new FontSize { Val = 18 }, new Color { Rgb = "FF0B5968" }, new FontName { Val = "Arial" }),
            new Font(new Bold(), new FontSize { Val = 10 }, new Color { Rgb = "FFFFFFFF" }, new FontName { Val = "Arial" }),
            new Font(new Bold(), new FontSize { Val = 10 }, new Color { Rgb = "FF17252B" }, new FontName { Val = "Arial" }),
            new Font(new Bold(), new FontSize { Val = 13 }, new Color { Rgb = "FF0B5968" }, new FontName { Val = "Arial" }));
        var fills = new Fills(
            new Fill(new PatternFill { PatternType = PatternValues.None }),
            new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
            new Fill(new PatternFill(new ForegroundColor { Rgb = "FF087F98" }) { PatternType = PatternValues.Solid }),
            new Fill(new PatternFill(new ForegroundColor { Rgb = "FFE4F1F3" }) { PatternType = PatternValues.Solid }));
        var thin = new Border(
            new LeftBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FF66777D" } },
            new RightBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FF66777D" } },
            new TopBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FF66777D" } },
            new BottomBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FF66777D" } },
            new DiagonalBorder());
        var summaryBorder = new Border(
            new LeftBorder(), new RightBorder(),
            new TopBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FF0B5968" } },
            new BottomBorder { Style = BorderStyleValues.Thin, Color = new Color { Rgb = "FF0B5968" } },
            new DiagonalBorder());
        var numberFormats = new NumberingFormats(
            new NumberingFormat { NumberFormatId = 164, FormatCode = numberFormat },
            new NumberingFormat { NumberFormatId = 165, FormatCode = "0.##\\%" });
        var cellFormats = new CellFormats(
            new CellFormat(),
            new CellFormat { FontId = 1, ApplyFont = true, Alignment = new Alignment { Horizontal = HorizontalAlignmentValues.Center, Vertical = VerticalAlignmentValues.Center } },
            new CellFormat { FontId = 3, ApplyFont = true, Alignment = new Alignment { Vertical = VerticalAlignmentValues.Center } },
            new CellFormat { Alignment = new Alignment { Vertical = VerticalAlignmentValues.Center, WrapText = true } },
            new CellFormat { FontId = 4, FillId = 3, ApplyFont = true, ApplyFill = true, Alignment = new Alignment { Vertical = VerticalAlignmentValues.Center } },
            new CellFormat { FontId = 2, FillId = 2, BorderId = 1, ApplyFont = true, ApplyFill = true, ApplyBorder = true, Alignment = new Alignment { Horizontal = HorizontalAlignmentValues.Center, Vertical = VerticalAlignmentValues.Center, WrapText = true } },
            new CellFormat { BorderId = 1, ApplyBorder = true, Alignment = new Alignment { Vertical = VerticalAlignmentValues.Top, WrapText = true } },
            new CellFormat { BorderId = 1, ApplyBorder = true, Alignment = new Alignment { Horizontal = HorizontalAlignmentValues.Center, Vertical = VerticalAlignmentValues.Center, WrapText = true } },
            new CellFormat { NumberFormatId = 164, BorderId = 1, ApplyNumberFormat = true, ApplyBorder = true, Alignment = new Alignment { Horizontal = HorizontalAlignmentValues.Right, Vertical = VerticalAlignmentValues.Center } },
            new CellFormat { NumberFormatId = 165, BorderId = 1, ApplyNumberFormat = true, ApplyBorder = true, Alignment = new Alignment { Horizontal = HorizontalAlignmentValues.Right, Vertical = VerticalAlignmentValues.Center } },
            new CellFormat { FontId = 3, BorderId = 2, ApplyFont = true, ApplyBorder = true, Alignment = new Alignment { Horizontal = HorizontalAlignmentValues.Right, Vertical = VerticalAlignmentValues.Center } },
            new CellFormat { FontId = 3, NumberFormatId = 164, BorderId = 2, ApplyFont = true, ApplyNumberFormat = true, ApplyBorder = true, Alignment = new Alignment { Horizontal = HorizontalAlignmentValues.Right, Vertical = VerticalAlignmentValues.Center } },
            new CellFormat { FontId = 3, FillId = 3, ApplyFont = true, ApplyFill = true, Alignment = new Alignment { Vertical = VerticalAlignmentValues.Center } },
            new CellFormat { BorderId = 1, ApplyBorder = true, Alignment = new Alignment { Vertical = VerticalAlignmentValues.Top, WrapText = true } });
        return new Stylesheet(numberFormats, fonts, fills, new Borders(new Border(), thin, summaryBorder), cellFormats);
    }
}
