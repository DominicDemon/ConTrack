"use client";
import { Fragment, useRef, useState, type ReactNode } from "react";
import { Plus, RotateCcw, X } from "lucide-react";
import { dragColumn, dragRow, resizeUi } from "./table-resize";

export type WordTextFormat = { start: number; end: number; bold?: boolean; size?: number };
export type DocumentBlock = {
  added?: boolean;
  formatting?: WordTextFormat[];
  align?: "left" | "center" | "right" | "justify" | null;
  pageBreak?: boolean;
  dropImages?: boolean;
  id: string;
  bodyUnit?: string | null;
  clauseTitle?: boolean;
  location: string;
  text: string;
  tableId?: number | null;
  row?: number | null;
  cell?: number | null;
  colSpan?: number;
  verticalMerge?: string | null;
  heading?: boolean;
  images?: { mime: string; base64: string }[];
};

/**
 * A column added in the editor after grid column `after` of the Word file (-1: before the first), with its text in each row:
 * by row index for a row of the file, by id for a row added to it. `width` is relative, like the table's widths.
 */
export type InsertedColumn = { id: string; after: number; texts: Record<string, string>; width?: number };

/**
 * What the editor changed in a table of the Word file: rows (by row index) and grid columns removed, the width of every grid
 * column in percent (removed ones ignored), row heights in screen pixels and columns added. Removing every row or every column
 * removes the table. Written into the Word file when it is saved.
 */
export type TableLayout = {
  tableId: number;
  deletedRows: number[];
  deletedColumns: number[];
  widths?: number[];
  heights?: Record<number, number>;
  inserted?: InsertedColumn[];
};
export type TableLayouts = { get: (tableId: number) => TableLayout | undefined; set: (layout: TableLayout) => void };

type Cell = { id: number; blocks: DocumentBlock[]; start: number; span: number };
function rowCells(rowBlocks: DocumentBlock[]): Cell[] {
  let at = 0;
  return [...new Set(rowBlocks.map((b) => b.cell!))].map((id) => {
    const blocks = rowBlocks.filter((b) => b.cell === id),
      span = blocks[0].colSpan ?? 1,
      start = at;
    at += span;
    return { id, blocks, start, span };
  });
}
/** How many of a cell's grid columns are still shown. */
const shownSpan = (cell: { start: number; span: number }, deleted: number[]) =>
  Array.from({ length: cell.span }, (_, i) => cell.start + i).filter((c) => !deleted.includes(c)).length;

/** Added columns in the order they print: by place, then in the order they were added there. */
const placed = (inserted: InsertedColumn[]) =>
  inserted
    .map((c, i) => ({ c, i }))
    .sort((a, b) => a.c.after - b.c.after || a.i - b.i)
    .map((x) => x.c);
/** Where an added column goes: after this many of the columns kept. */
const boundary = (column: InsertedColumn, kept: number[]) => kept.filter((c) => c <= column.after).length;

type Slot = { cell: Cell; index: number; span: number } | { column: InsertedColumn };
/**
 * A row's cells as they will print (the server puts them in the same way): the cells kept, widened by added columns that fall
 * inside them (a merged cell), and a cell of each added column after the last cell before it.
 */
function rowSlots(cells: Cell[], kept: number[], deleted: number[], inserted: InsertedColumn[]): Slot[] {
  const shown = cells
    .map((cell, index) => ({
      cell,
      index,
      start: kept.filter((c) => c < cell.start).length,
      span: shownSpan(cell, deleted),
    }))
    .filter((c) => c.span > 0);
  const wider = new Map<number, number>(),
    after = new Map<number, InsertedColumn[]>();
  for (const column of placed(inserted)) {
    const b = boundary(column, kept);
    const across = shown.find((c) => c.start < b && b < c.start + c.span);
    if (across) {
      wider.set(across.index, (wider.get(across.index) ?? 0) + 1);
      continue;
    }
    const key = shown.filter((c) => c.start + c.span <= b).at(-1)?.index ?? -1;
    after.set(key, [...(after.get(key) ?? []), column]);
  }
  const slots: Slot[] = (after.get(-1) ?? []).map((column) => ({ column }));
  for (const c of shown) {
    slots.push({ cell: c.cell, index: c.index, span: c.span + (wider.get(c.index) ?? 0) });
    slots.push(...(after.get(c.index) ?? []).map((column) => ({ column })));
  }
  return slots;
}

/**
 * The blocks still in the document once rows and columns are removed, with the spans of cells that lost a column, so readers
 * (the items table) see the table as it will print.
 */
export function visibleBlocks(blocks: DocumentBlock[], layouts: TableLayout[]) {
  const byTable = new Map(layouts.map((l) => [l.tableId, l]));
  const result: DocumentBlock[] = [];
  const spans = new Map<string, number>();
  for (const [tableId, layout] of byTable) {
    const table = blocks.filter((b) => b.tableId === tableId);
    for (const row of new Set(table.map((b) => b.row!)))
      for (const cell of rowCells(table.filter((b) => b.row === row)))
        for (const b of cell.blocks)
          spans.set(b.id, row != null && layout.deletedRows.includes(row) ? 0 : shownSpan(cell, layout.deletedColumns));
  }
  for (const b of blocks) {
    const span = spans.get(b.id);
    if (span === undefined) result.push(b);
    else if (span > 0) result.push(span === (b.colSpan ?? 1) ? b : { ...b, colSpan: span });
  }
  return result;
}

/**
 * Lays out the cells of a row added under a table row: `cell(index, colSpan)` draws its own cells (one per cell of the row it
 * copies), the cells of added columns are drawn here. `key` is the added row's id.
 */
export type AddedRowCells = (key: string, cell: (index: number, colSpan: number) => ReactNode) => ReactNode[];

/**
 * `rowTail`: an extra last cell on each table row (e.g. a "+" button); `afterRow`: rows shown under a table row (rows added
 * to it). `layouts`: lets the user remove rows and columns, add columns and drag column widths and row heights.
 * `inputClass`: the look of the text boxes in added columns.
 */
export default function WordDocumentLayout({
  blocks,
  renderBlock,
  afterBlock,
  rowTail,
  afterRow,
  layouts,
  inputClass,
}: {
  blocks: DocumentBlock[];
  renderBlock?: (block: DocumentBlock) => ReactNode;
  afterBlock?: (block: DocumentBlock) => ReactNode;
  rowTail?: (rowBlocks: DocumentBlock[]) => ReactNode;
  afterRow?: (rowBlocks: DocumentBlock[], cells: AddedRowCells) => ReactNode;
  layouts?: TableLayouts;
  inputClass?: string;
}) {
  const render =
    renderBlock ??
    ((block: DocumentBlock) => (
      <p className="whitespace-pre-wrap min-h-5">
        {block.text.replace(/\{\{[A-Z][A-Z0-9_]*\}\}/g, "________________")}
      </p>
    ));
  const rendered = new Set<number>();
  return (
    <div className="space-y-3">
      {blocks.map((block) => {
        if (block.tableId == null)
          return (
            <div key={block.id}>
              {render(block)}
              {afterBlock?.(block)}
            </div>
          );
        if (rendered.has(block.tableId)) return null;
        rendered.add(block.tableId);
        const tableBlocks = blocks.filter((b) => b.tableId === block.tableId);
        return (
          <LayoutTable
            key={"table-" + block.tableId}
            tableId={block.tableId}
            blocks={tableBlocks}
            render={render}
            afterBlock={afterBlock}
            rowTail={rowTail}
            afterRow={afterRow}
            layouts={layouts}
            inputClass={inputClass}
          />
        );
      })}
    </div>
  );
}

type Column = { key: string; original?: number; inserted?: InsertedColumn };
const MAX_COLUMNS = 20;

function LayoutTable({
  tableId,
  blocks,
  render,
  afterBlock,
  rowTail,
  afterRow,
  layouts,
  inputClass,
}: {
  tableId: number;
  blocks: DocumentBlock[];
  render: (block: DocumentBlock) => ReactNode;
  afterBlock?: (block: DocumentBlock) => ReactNode;
  rowTail?: (rowBlocks: DocumentBlock[]) => ReactNode;
  afterRow?: (rowBlocks: DocumentBlock[], cells: AddedRowCells) => ReactNode;
  layouts?: TableLayouts;
  inputClass?: string;
}) {
  const layout = layouts?.get(tableId) ?? { tableId, deletedRows: [], deletedColumns: [] };
  const [liveWidths, setLiveWidths] = useState<number[] | null>(null);
  const [liveHeight, setLiveHeight] = useState<{ row: number; px: number } | null>(null);
  const heads = useRef<(HTMLTableCellElement | null)[]>([]);
  const trs = useRef(new Map<number, HTMLTableRowElement | null>());

  const inserted = layout.inserted ?? [];
  const rowIds = [...new Set(blocks.map((b) => b.row!))];
  const shownRows = rowIds.filter((r) => !layout.deletedRows.includes(r));
  const cellsByRow = new Map(rowIds.map((r) => [r, rowCells(blocks.filter((b) => b.row === r))]));
  const columns = Math.max(1, ...[...cellsByRow.values()].map((cells) => cells.reduce((n, c) => n + c.span, 0)));
  const kept = Array.from({ length: columns }, (_, i) => i).filter((c) => !layout.deletedColumns.includes(c));
  const editable = !!layouts;
  const set = (patch: Partial<TableLayout>) => layouts?.set({ ...layout, ...patch });
  const afterBlocks = blocks.map((b) => <div key={"after-" + b.id}>{afterBlock?.(b)}</div>);

  // Every row or every column removed: the table is removed from the Word file.
  if (editable && (!shownRows.length || !kept.length))
    return (
      <div>
        <div className="flex flex-wrap items-center justify-between gap-2 rounded-md border border-dashed px-3 py-2 text-sm text-muted-foreground">
          <span>Đã xóa bảng này khỏi hợp đồng.</span>
          <button
            type="button"
            className="inline-flex items-center gap-1 rounded px-2 py-1 text-primary hover:bg-primary/10"
            onClick={() => set({ deletedRows: [], deletedColumns: [] })}
          >
            <RotateCcw size={14} /> Khôi phục bảng
          </button>
        </div>
        {afterBlocks}
      </div>
    );

  // The columns as they print: kept columns of the file with the added ones in their places.
  const order = placed(inserted);
  const shown: Column[] = [];
  for (let k = 0; k <= kept.length; k++) {
    for (const c of order) if (boundary(c, kept) === k) shown.push({ key: "i" + c.id, inserted: c });
    if (k < kept.length) shown.push({ key: "c" + kept[k], original: kept[k] });
  }
  // Shown widths in percent: as dragged, else shared equally (a column without a width takes the average).
  const weights = shown.map((c) => (c.inserted ? c.inserted.width : layout.widths?.[c.original!]));
  const known = weights.filter((w): w is number => !!w && w > 0);
  const average = known.length ? known.reduce((a, b) => a + b, 0) / known.length : 1;
  const filled = weights.map((w) => (w && w > 0 ? w : average)),
    sum = filled.reduce((a, b) => a + b, 0) || 1;
  const percent = liveWidths ?? filled.map((w) => (w / sum) * 100);
  const tail = !!rowTail || editable;
  const deletedAny = layout.deletedRows.length > 0 || layout.deletedColumns.length > 0;

  /** Adds an empty column right after this one. */
  const addColumn = (column: Column) => {
    const list = [...inserted],
      added: InsertedColumn = { id: crypto.randomUUID(), after: column.inserted?.after ?? column.original!, texts: {} };
    const at = column.inserted ? list.indexOf(column.inserted) + 1 : list.findIndex((c) => c.after === column.original);
    if (at < 0) list.push(added);
    else list.splice(at, 0, added);
    set({ inserted: list });
  };
  const removeColumn = (column: Column) =>
    column.inserted
      ? set({ inserted: inserted.filter((c) => c !== column.inserted) })
      : set({ deletedColumns: [...layout.deletedColumns, column.original!] });
  const setText = (column: InsertedColumn, key: string, text: string) =>
    set({ inserted: inserted.map((c) => (c.id === column.id ? { ...c, texts: { ...c.texts, [key]: text } } : c)) });
  const insertedCell = (column: InsertedColumn, key: string, label: string) => (
    <td key={"i" + column.id} className="px-2 py-1 align-top">
      {editable ? (
        <textarea
          className={inputClass ?? "block w-full resize-y rounded border bg-transparent px-1.5 py-1 text-sm"}
          rows={1}
          aria-label={label}
          value={column.texts[key] ?? ""}
          onChange={(e) => setText(column, key, e.target.value)}
        />
      ) : (
        <span className="whitespace-pre-wrap">{column.texts[key]}</span>
      )}
    </td>
  );
  const columnName = (column: InsertedColumn) => `cột thêm ${order.indexOf(column) + 1}`;

  /** Whether a "continue" cell carries on a merge from the nearest shown row above (else it starts its own cell). */
  const merges = (row: number, cellId: number) => {
    const above = shownRows[shownRows.indexOf(row) - 1];
    const cell = above == null ? undefined : cellsByRow.get(above)?.find((c) => c.id === cellId)?.blocks[0];
    return cell?.verticalMerge === "restart" || cell?.verticalMerge === "continue";
  };

  return (
    <div className="overflow-x-auto">
      <table className="w-full border-collapse table-fixed">
        <colgroup>
          {percent.map((w, i) => (
            <col key={shown[i]?.key ?? i} style={{ width: w + "%" }} />
          ))}
          {tail && <col style={{ width: "2.6rem" }} />}
        </colgroup>
        {editable && (
          <thead>
            <tr aria-label="Cột của bảng">
              {shown.map((column, i) => (
                <th
                  key={column.key}
                  ref={(el) => {
                    heads.current[i] = el;
                  }}
                  className="relative h-6 p-0 text-center font-normal"
                >
                  <span className="inline-flex items-center">
                    <button
                      type="button"
                      className={resizeUi.add}
                      disabled={shown.length >= MAX_COLUMNS}
                      title="Thêm cột bên phải"
                      aria-label={`Thêm cột sau cột ${i + 1}`}
                      onClick={() => addColumn(column)}
                    >
                      <Plus size={12} />
                    </button>
                    <button
                      type="button"
                      className={resizeUi.remove}
                      title="Xóa cột"
                      aria-label={`Xóa cột ${i + 1}`}
                      onClick={() => removeColumn(column)}
                    >
                      <X size={12} />
                    </button>
                  </span>
                  {i < shown.length - 1 && (
                    <span
                      role="separator"
                      aria-orientation="vertical"
                      aria-label={`Kéo để đổi độ rộng cột ${i + 1}`}
                      title="Kéo để đổi độ rộng cột"
                      className={resizeUi.columnHandle}
                      onPointerDown={(e) =>
                        dragColumn(
                          e,
                          shown.map((_, j) => heads.current[j]),
                          i,
                          setLiveWidths,
                          (next) => {
                            setLiveWidths(null);
                            const widths = Array.from({ length: columns }, (_, c) => layout.widths?.[c] ?? 0);
                            let list = inserted;
                            shown.forEach((c, j) => {
                              if (c.inserted)
                                list = list.map((x) => (x.id === c.inserted!.id ? { ...x, width: next[j] } : x));
                              else widths[c.original!] = next[j];
                            });
                            set({ widths, inserted: list });
                          },
                        )
                      }
                    />
                  )}
                </th>
              ))}
              {tail && (
                <th className="p-0 text-center">
                  {editable && deletedAny && (
                    <button
                      type="button"
                      className={resizeUi.add}
                      title="Hiện lại hàng, cột đã xóa"
                      aria-label="Hiện lại hàng, cột đã xóa"
                      onClick={() => set({ deletedRows: [], deletedColumns: [] })}
                    >
                      <RotateCcw size={12} />
                    </button>
                  )}
                </th>
              )}
            </tr>
          </thead>
        )}
        <tbody>
          {rowIds.map((rowId) => {
            const cells = cellsByRow.get(rowId)!;
            const rowBlocks = blocks.filter((b) => b.row === rowId);
            const slots = rowSlots(cells, kept, layout.deletedColumns, inserted);
            // Rows added under this one copy its cells; the added columns get a cell in them too.
            const addedCells: AddedRowCells = (key, cell) =>
              slots.map((slot) =>
                "column" in slot ? (
                  insertedCell(slot.column, key, `Hàng mới, ${columnName(slot.column)}`)
                ) : (
                  <Fragment key={slot.index}>{cell(slot.index, slot.span)}</Fragment>
                ),
              );
            if (layout.deletedRows.includes(rowId))
              return <Fragment key={rowId}>{afterRow?.(rowBlocks, addedCells)}</Fragment>;
            const height = liveHeight?.row === rowId ? liveHeight.px : layout.heights?.[rowId];
            const number = shownRows.indexOf(rowId) + 1;
            return (
              <Fragment key={rowId}>
                <tr
                  ref={(el) => {
                    trs.current.set(rowId, el);
                  }}
                  style={height ? { height } : undefined}
                >
                  {slots.map((slot) => {
                    if ("column" in slot)
                      return insertedCell(slot.column, String(rowId), `Hàng ${number}, ${columnName(slot.column)}`);
                    const { cell, span } = slot,
                      first = cell.blocks[0];
                    if (first.verticalMerge === "continue" && merges(rowId, cell.id)) return null;
                    let rowSpan = 1;
                    for (const next of shownRows.slice(shownRows.indexOf(rowId) + 1)) {
                      if (
                        !cellsByRow.get(next)?.some((c) => c.id === cell.id && c.blocks[0].verticalMerge === "continue")
                      )
                        break;
                      rowSpan++;
                    }
                    if (first.verticalMerge !== "restart" && first.verticalMerge !== "continue") rowSpan = 1;
                    return (
                      <td key={cell.id} colSpan={span} rowSpan={rowSpan} className="px-2 py-1 align-top break-words">
                        {cell.blocks.map((b) => (
                          <div key={b.id}>{render(b)}</div>
                        ))}
                      </td>
                    );
                  })}
                  {tail && (
                    <td className="relative align-middle">
                      <div className="flex flex-col items-center gap-1">
                        {rowTail?.(rowBlocks)}
                        {editable && (
                          <button
                            type="button"
                            className={resizeUi.remove}
                            title="Xóa hàng"
                            aria-label={`Xóa hàng ${number}`}
                            onClick={() => set({ deletedRows: [...layout.deletedRows, rowId] })}
                          >
                            <X size={12} />
                          </button>
                        )}
                      </div>
                      {editable && (
                        <span
                          role="separator"
                          aria-orientation="horizontal"
                          aria-label={`Kéo để đổi chiều cao hàng ${number}`}
                          title="Kéo để đổi chiều cao hàng"
                          className={resizeUi.rowHandle}
                          onPointerDown={(e) =>
                            dragRow(
                              e,
                              trs.current.get(rowId) ?? null,
                              (px) => setLiveHeight({ row: rowId, px }),
                              (px) => {
                                setLiveHeight(null);
                                set({ heights: { ...layout.heights, [rowId]: px } });
                              },
                            )
                          }
                        />
                      )}
                    </td>
                  )}
                </tr>
                {afterRow?.(rowBlocks, addedCells)}
              </Fragment>
            );
          })}
        </tbody>
      </table>
      {afterBlocks}
    </div>
  );
}
