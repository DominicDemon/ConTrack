using ContractManagement.Domain.Internal;

namespace ContractManagement.Application.Features.Internal;

public sealed record WordBlock(
    string Id,
    string Location,
    string Text,
    int? TableId = null,
    int? Row = null,
    int? Cell = null,
    int ColSpan = 1,
    string? VerticalMerge = null,
    List<WordImagePreview>? Images = null,
    bool Heading = false,
    string? BodyUnit = null,
    bool ClauseTitle = false,
    List<WordTextFormat>? Formatting = null,
    // Align: left, center, right or justify; null keeps the paragraph's own alignment.
    string? Align = null,
    bool PageBreak = false,
    bool DropImages = false
);

public sealed record WordTextFormat(int Start, int End, bool? Bold = null, int? Size = null);

public sealed record WordImagePreview(string Mime, string Base64);

public sealed record WordExtraction(string Name, string DocumentBase64, List<WordBlock> Blocks, List<DraftField> CoreFields)
{
    public string SourceToken { get; init; } = "";

    /// <summary>How many {{KEY}} fields the file has: none means nothing is filled in when a contract is written from it.</summary>
    public int PlaceholderCount { get; init; }

    /// <summary>The file has an items table (a header with "Số lượng" and "Đơn giá") whose amounts and totals are computed.</summary>
    public bool HasItemsTable { get; init; }
}

public sealed record WordTableCell(string Text, int ColSpan = 1);

/// <param name="ColumnWidths">Relative width of each column (any unit, e.g. percent); null shares the width equally.</param>
/// <param name="RowHeights">Minimum height of each row in twips; 0 or missing leaves the row to its content.</param>
public sealed record WordTable(
    string Id,
    string AfterBlockId,
    bool Borders,
    List<List<WordTableCell>> Rows,
    int Order = 0,
    List<double>? ColumnWidths = null,
    List<int>? RowHeights = null
);

/// <summary>Changes to a table of the Word file (TableId as in WordBlock): rows (by index) and grid columns to remove, the relative
/// width of every grid column (deleted ones ignored), minimum row heights in twips by row index and columns added. Removing every
/// row or every column removes the table.</summary>
public sealed record WordTableLayout(
    int TableId,
    List<int>? DeletedRows = null,
    List<int>? DeletedColumns = null,
    List<double>? ColumnWidths = null,
    Dictionary<int, int>? RowHeights = null,
    List<WordTableColumnInsertion>? InsertedColumns = null
);

/// <summary>A column added after grid column After (-1: before the first). Texts by row: the row index for a row of the Word file,
/// the row's Id for a row added to it. Width is relative, like ColumnWidths. Columns added at the same place keep their order.</summary>
public sealed record WordTableColumnInsertion(int After, Dictionary<string, string>? Texts = null, double? Width = null);

public sealed record WordContent(
    string Id,
    string AfterBlockId,
    string Kind,
    string Title,
    string Text,
    string? ImageBase64 = null,
    decimal WidthCm = 12,
    string Align = "center",
    int Order = 0
);

/// <summary>A row added to a table of the Word file: a copy of the row holding AfterBlockId, keeping its look, with these cell texts.</summary>
public sealed record WordTableRowAddition(string Id, string AfterBlockId, List<string> Cells, int Order = 0);

public sealed record WordBodyEntry(string Id, string? Text = null, bool Heading = false, string? Align = null);

public sealed record WordTemplateInput(
    string FileName,
    string Base64,
    string DocumentBase64,
    string Name,
    int DocumentType,
    List<WordBlock> Blocks,
    List<DraftField> Fields,
    Dictionary<string, string> SampleValues,
    string SourceToken,
    List<WordTable>? Tables = null,
    List<WordContent>? Additions = null,
    bool ManualContent = false,
    List<WordBodyEntry>? BodyOrder = null,
    List<WordTableRowAddition>? Rows = null,
    List<WordTableLayout>? Layouts = null
);

public sealed record WordPreview(string PdfBase64, string PreviewToken);

/// <param name="ParentTemplateId">Attach the new child template (types 2-5) to this contract template.</param>
/// <param name="ReplaceTemplateId">Replace the Word content of this existing template instead of creating one.</param>
public sealed record WordActivation(
    WordTemplateInput Input,
    string PreviewToken,
    long? ParentTemplateId = null,
    long? ReplaceTemplateId = null
);

public sealed record WordDraftPreview(long? DraftId, DraftContent Content, bool Pdf = true);

public sealed record WordEditorPreview(WordTemplateInput Document, DraftContent Content);

/// <summary>A contract draft written in OnlyOffice: the file the editor gives back, and the token of the file it was opened from.</summary>
public sealed record WordOfficePreview(string DocumentBase64, string SourceToken, DraftContent Content);

/// <summary>A draft edited in OnlyOffice that takes the draft's new values without losing the edits.</summary>
/// <param name="Previous">The draft as the file was last filled with.</param>
public sealed record WordOfficeRefill(string DocumentBase64, string SourceToken, DraftContent Content, DraftContent Previous);

/// <param name="Unfilled">Keys of the changed values the text has no line for.</param>
public sealed record WordOfficeRefillResult(
    string DocumentBase64,
    string SourceToken,
    List<DraftItem>? Items,
    decimal VatPercent,
    List<string> Unfilled
);

/// <param name="Items">The items read from the items table of the Word content; null when it has none (the draft keeps its own).</param>
public sealed record WordOfficeDocument(string DocumentBase64, string SourceToken, List<DraftItem>? Items, decimal VatPercent);

public sealed record WordOfficePreviewResult(string PdfBase64, string PreviewToken, List<DraftItem>? Items, decimal VatPercent);

public sealed record WordStoredPreview(bool Pdf = true);

public sealed record WordDraftSave(WordActivation Document, string RowVersion, string VersionRowVersion);
