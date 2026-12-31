import { money, type DraftItem } from "@/services/internal-api";
import type { DocumentBlock, InsertedColumn, TableLayout } from "./word-document-layout";
import { vietnameseMoneyWords } from "../../../Shared/money-words";

/** A row added under a row of a Word table: a copy of that row with these cell texts (one per cell of the row). */
export type AddedRow = {
  id: string;
  afterBlockId: string;
  cells: string[];
  order: number;
  /** The row under the items table's total that shows it in words (under the amount). */
  words?: boolean;
};

type Column = "no" | "name" | "unit" | "quantity" | "price" | "vat" | "amount" | "amountAfterVat" | "discount";
/** `key`: the row index, as the texts of added columns are kept. */
type Row = { anchor: string; key: string; cells: DocumentBlock[][] };

/** What the contract's items table says, and the values the table must show (amounts, VAT, total). */
export type ItemsTable = {
  tableId: number;
  items: DraftItem[];
  vatPercent: number;
  /** Text to put in an original cell (its first paragraph), by block id. */
  cellText: Map<string, string>;
  /** Cell texts to put in an added row, by row id. */
  addedRowText: Map<string, string[]>;
  /** Rows under which "+" adds an item: the header and item rows, not the VAT and total rows. */
  itemAnchors: Set<string>;
  /** The total row, while the table has no "Bằng chữ" row: "+" under it adds one. */
  wordsAnchor: string | null;
};

const headers: [Column, RegExp][] = [
  // "STT" / "TT": the row number, filled 1, 2, 3…; never read into an item.
  ["no", /^(stt|tt|số\s*tt)\.?$/iu],
  // "Thành tiền sau VAT" / "Tổng tiền (gồm VAT)": before "amount", which "Thành tiền" would also match.
  ["amountAfterVat", /(sau|gồm)\s*(thuế|vat)/iu],
  ["quantity", /số\s*lượng|^sl\b/iu],
  ["price", /đơn\s*giá/iu],
  ["amount", /thành\s*tiền/iu],
  // "Giảm giá" / "Chiết khấu" / "CK": an amount, or a percent when written with "%". After "amount" ("Thành tiền sau giảm giá").
  ["discount", /giảm\s*giá|chiết\s*khấu|^ck\b/iu],
  ["unit", /đơn\s*vị|^đvt/iu],
  ["vat", /^(thuế|vat)/iu],
  ["name", /sản\s*phẩm|hạng\s*mục|tên|dịch\s*vụ|hàng\s*h[oó]a|nội\s*dung/iu],
];
// "Tổng" only starts a total when it stands alone or with a money word: an item called "Tổng đài" stays an item.
const totalLabel =
  /^\P{L}*((số\s*tiền|thành\s*tiền|giá\s*trị|cộng)\s+)?tổng(\P{L}*$|\s*[^\p{L}\s]|\s+(cộng|số|tiền|giá|thành\s*tiền|thanh\s*toán|phải|chi\s*phí|kinh\s*phí|phí|hợp\s*đồng|trước|sau|chưa|đã|gồm|bao\s*gồm)(?!\p{L}))/iu;
const beforeTax = /(trước|chưa(\s*(bao\s*)?gồm|\s*có|\s*tính)?|không\s*(bao\s*)?gồm)\s*(thuế|vat)/iu;
/** What a summary row's label names; null for an item. As InternalWordDocument.KindOf. */
export function summaryKind(text: string): "words" | "discount" | "vat" | "subtotal" | "total" | null {
  if (isWordsRow(text)) return "words";
  if (/^\s*(tổng\s*)?(giảm\s*giá|chiết\s*khấu)/iu.test(text)) return "discount";
  if (/^\s*(tổng\s*)?(cộng\s*)?((số\s*)?tiền\s*)?(thuế|vat)/iu.test(text)) return "vat";
  if (totalLabel.test(text))
    return beforeTax.test(text) ||
      (/tổng\s*(cộng\s*)?(số\s*)?tiền\s*hàng/iu.test(text) && !/(sau|gồm|có)\s*(thuế|vat)/iu.test(text))
      ? "subtotal"
      : "total";
  return /^\s*(cộng|tạm\s*tính)/iu.test(text) ? "subtotal" : null;
}

/** A line's discount: "10%" is a percent, "500.000" an amount; empty or unreadable is none. */
export function parseDiscount(text: string): { discountPercent: number; discountAmount: number } {
  const value = parseAmount(text);
  if (value == null) return { discountPercent: 0, discountAmount: 0 };
  return text.includes("%")
    ? { discountPercent: round(value), discountAmount: 0 }
    : { discountPercent: 0, discountAmount: round(value) };
}

/** Reads "8.000.000", "16,000,000", "02", "1,5" or "10%". */
export function parseAmount(text: string): number | null {
  const value = text.replace(/vn[đd]|₫|đ|%|\s/giu, "");
  if (!value) return null;
  const normalized = /^\d{1,3}(\.\d{3})+(,\d+)?$/.test(value)
    ? value.replace(/\./g, "").replace(",", ".")
    : /^\d{1,3}(,\d{3})+(\.\d+)?$/.test(value)
      ? value.replace(/,/g, "")
      : value.replace(",", ".");
  const n = Number(normalized);
  return Number.isFinite(n) && n >= 0 ? n : null;
}

/** A line's own VAT: "/" (or "KCT", "-") is not taxed, so 0, not the contract's rate; null when empty or unreadable. */
export function parseVat(text: string): number | null {
  return isVatExempt(text) ? 0 : parseAmount(text);
}
/** "/", "-" or "KCT": the line is not taxed. */
export const isVatExempt = (text: string) => /^(\/|-|–|kct|không\s*chịu\s*thuế)$/iu.test(text.trim());

const isWordsRow = (text: string) => /bằng\s*chữ/iu.test(text);
/** A cell holding only an amount in words: "Mười sáu triệu đồng", "… đồng chẵn". */
const isWordsLine = (text: string) => /^[^\d]{4,}đồng(\s*chẵn)?\.?$/iu.test(text.trim());
/** "Bằng chữ: …" keeps its label and takes the words of the total. */
const wordsText = (text: string, total: number) =>
  (text.match(/^.*?bằng\s*chữ/iu)?.[0] ?? "Bằng chữ") + ": " + vietnameseMoneyWords(total);

const round = (n: number) => Math.round((n + Number.EPSILON) * 100) / 100;

export { vietnameseMoneyWords };

/** "Tổng giá trị hợp đồng: 14.000.000 VNĐ (Số tiền bằng chữ: …)" written in the content, refreshed from the items total. */
// Without a colon only "là" may stand between: "8% tổng giá trị hợp đồng nhưng không quá 50.000.000 đồng" is a penalty cap.
const totalSentence =
  /(tổng\s+giá\s+trị(?:\s+của)?\s+hợp\s+đồng(?![^:：\d]*(?:trước|chưa))(?:[^:：\d.;]*[:：]|\s*(?:\([^)]*\)\s*)?(?:là)?)\s*)(\d[\d.,]*)(?=\s*(?:đ|vn[đd]|₫))/iu;
const wordsSentence = /((?:số\s+tiền\s+)?bằng\s+chữ\s*[:：]\s*)([^)\n]*?)(\s*\.\/\.|\.)?(?=\)|\n|$)/iu;
function totalText(text: string, total: number) {
  if (total <= 0 || !totalSentence.test(text)) return null;
  const next = text
    .replace(totalSentence, (_, label: string) => label + money(total))
    .replace(
      wordsSentence,
      (_, label: string, _words: string, tail?: string) => label + vietnameseMoneyWords(total) + (tail ?? ""),
    );
  return next === text ? null : next;
}
const cellText = (cell: DocumentBlock[] | undefined) =>
  (cell ?? [])
    .map((b) => b.text)
    .join("\n")
    .trim();
/** The cell a summary row is named by: its first one with text ("" | "Tổng cộng" under an STT column). */
const labelIndex = (row: Row) =>
  Math.max(
    0,
    row.cells.findIndex((c) => cellText(c)),
  );
const rowKind = (row: Row) => summaryKind(cellText(row.cells[labelIndex(row)]));

/** The grid position each cell of a row starts at (a merged cell spans several positions). */
function positions(cells: { colSpan?: number }[]) {
  let at = 0;
  return cells.map((c) => {
    const start = at;
    at += c.colSpan ?? 1;
    return start;
  });
}
function cellAt(row: Row, position: number) {
  const starts = positions(row.cells.map((c) => c[0]));
  let index = -1;
  starts.forEach((start, i) => {
    if (start <= position) index = i;
  });
  return index < 0 ? undefined : index;
}

function tableRows(blocks: DocumentBlock[]): Row[] {
  const rowIds = [...new Set(blocks.map((b) => b.row!))];
  return rowIds.map((rowId) => {
    const rowBlocks = blocks.filter((b) => b.row === rowId);
    const cellIds = [...new Set(rowBlocks.map((b) => b.cell!))];
    return {
      anchor: rowBlocks[0].id,
      key: String(rowId),
      cells: cellIds.map((cellId) => rowBlocks.filter((b) => b.cell === cellId)),
    };
  });
}

/**
 * Finds the contract's items table (a header with "Số lượng" and "Đơn giá") in the Word content and works it like the old
 * items box: each row under the header is an item, the "Thuế VAT (x%)" row sets the rate, and the amount column, the VAT
 * row and the total row are filled from the items.
 */
export function readItemsTable(
  blocks: DocumentBlock[],
  added: AddedRow[],
  defaultVat: number,
  layouts: TableLayout[] = [],
): ItemsTable | null {
  const tableIds = [...new Set(blocks.filter((b) => b.tableId != null).map((b) => b.tableId!))];
  for (const tableId of tableIds) {
    const rows = tableRows(blocks.filter((b) => b.tableId === tableId));
    const headerIndex = rows.findIndex(
      (r) =>
        r.cells.some((c) => /số\s*lượng/iu.test(cellText(c))) && r.cells.some((c) => /đơn\s*giá/iu.test(cellText(c))),
    );
    if (headerIndex < 0) continue;
    const header = rows[headerIndex];
    const starts = positions(header.cells.map((c) => c[0]));
    const columns: Partial<Record<Column, number>> = {};
    // Columns added in the editor ("VAT" next to "Đơn giá") are read from their own texts.
    const addedColumns: Partial<Record<Column, InsertedColumn>> = {};
    const kindOf = (text: string) =>
      headers.find(
        ([key, pattern]) => columns[key] === undefined && addedColumns[key] === undefined && pattern.test(text),
      )?.[0];
    header.cells.forEach((cell, i) => {
      const kind = kindOf(cellText(cell));
      if (kind) columns[kind] = starts[i];
    });
    for (const column of layouts.find((l) => l.tableId === tableId)?.inserted ?? []) {
      const kind = kindOf((column.texts[header.key] ?? "").trim());
      if (kind) addedColumns[kind] = column;
    }
    // Without a named column the items are named by the first column no other kind took ("STT | Mô tả | …").
    if (columns.name === undefined && !addedColumns.name)
      columns.name = starts.find((s) => !Object.values(columns).includes(s)) ?? starts[0];
    const below = rows.slice(headerIndex + 1);
    const firstSummary = below.findIndex((r) => rowKind(r) !== null);
    const itemRows = firstSummary < 0 ? below : below.slice(0, firstSummary);
    const summaryRows = firstSummary < 0 ? [] : below.slice(firstSummary);
    const vatRow = summaryRows.find((r) => rowKind(r) === "vat");
    const rate = vatRow
      ? (parseAmount(cellText(vatRow.cells[labelIndex(vatRow)]).match(/(\d+(?:[.,]\d+)?)\s*%/u)?.[1] ?? "") ??
        defaultVat)
      : defaultVat;

    // An item row read the same way whether it came from the Word file or was added with "+".
    type Line = {
      read: (column: Column) => string;
      amount: (text: string) => void;
      amountText: string;
      no: (text: string) => void;
      afterVat: (text: string) => void;
    };
    const fromColumn = (column: Column, key: string) =>
      addedColumns[column] ? (addedColumns[column]!.texts[key] ?? "").trim() : undefined;
    const lines: Line[] = [];
    const cellText_ = new Map<string, string>();
    const addedText = new Map<string, string[]>();
    const original = (row: Row): Line => {
      const at = (column: Column) => (columns[column] === undefined ? undefined : cellAt(row, columns[column]!));
      const amountCell = at("amount"),
        noCell = numberCell(at),
        afterVatCell = at("amountAfterVat");
      const write = (cell: number | undefined, text: string) => {
        if (cell !== undefined && row.cells[cell]?.[0]) cellText_.set(row.cells[cell][0].id, text);
      };
      return {
        read: (c) => {
          const own = fromColumn(c, row.key);
          if (own !== undefined) return own;
          const i = at(c);
          return i === undefined ? "" : cellText(row.cells[i]);
        },
        amountText: amountCell === undefined ? "" : cellText(row.cells[amountCell]),
        amount: (text) => write(amountCell, text),
        no: (text) => write(noCell, text),
        afterVat: (text) => write(afterVatCell, text),
      };
    };
    const fromAdded = (row: Row, addedRow: AddedRow): Line => {
      const at = (column: Column) => (columns[column] === undefined ? undefined : cellAt(row, columns[column]!));
      const amountCell = at("amount"),
        noCell = numberCell(at),
        afterVatCell = at("amountAfterVat");
      const write = (cell: number | undefined, text: string) => {
        if (cell === undefined) return;
        const cells = [...(addedText.get(addedRow.id) ?? addedRow.cells)];
        cells[cell] = text;
        addedText.set(addedRow.id, cells);
      };
      return {
        read: (c) => {
          const own = fromColumn(c, addedRow.id);
          if (own !== undefined) return own;
          const i = at(c);
          return i === undefined ? "" : (addedRow.cells[i] ?? "").trim();
        },
        amountText: amountCell === undefined ? "" : (addedRow.cells[amountCell] ?? ""),
        amount: (text) => write(amountCell, text),
        no: (text) => write(noCell, text),
        afterVat: (text) => write(afterVatCell, text),
      };
    };
    // The "STT" cell of a row, unless it is also the cell the item's name is read from.
    function numberCell(at: (column: Column) => number | undefined) {
      const cell = at("no");
      return cell === undefined || cell === at("name") ? undefined : cell;
    }
    const after = (anchor: string) => added.filter((a) => a.afterBlockId === anchor).sort((a, b) => a.order - b.order);
    // Rows added under the header come first, then each item row followed by the rows added under it.
    const source = header;
    for (const a of after(header.anchor)) lines.push(fromAdded(source, a));
    for (const row of itemRows) {
      lines.push(original(row));
      for (const a of after(row.anchor)) lines.push(fromAdded(row, a));
    }

    const items: DraftItem[] = [];
    let subtotal = 0,
      discount = 0,
      vat = 0,
      number = 0;
    for (const line of lines) {
      const name = line.read("name");
      if (!name) continue;
      line.no(String(++number));
      const quantityText = line.read("quantity"),
        priceText = line.read("price");
      const quantity = Math.max(1, Math.round(parseAmount(quantityText) ?? 1));
      const price = parseAmount(priceText);
      const vatCell = columns.vat === undefined && !addedColumns.vat ? "" : line.read("vat");
      const ownVat = columns.vat === undefined && !addedColumns.vat ? null : parseVat(vatCell);
      const unit = line.read("unit");
      const amount = round(quantity * (price ?? 0));
      // As InternalDraftPolicy.LineAmounts: the discount comes off the line, VAT is on what remains.
      const lineDiscount = parseDiscount(line.read("discount"));
      const reduction =
        lineDiscount.discountPercent > 0
          ? round((amount * lineDiscount.discountPercent) / 100)
          : lineDiscount.discountAmount;
      const lineVat = round(((amount - reduction) * (ownVat ?? rate)) / 100);
      subtotal += amount;
      discount += reduction;
      vat += lineVat;
      items.push({
        productId: null,
        name: name.slice(0, 500),
        quantity,
        unitPrice: price ?? 0,
        ...lineDiscount,
        ...(unit ? { unit: unit.slice(0, 50) } : {}),
        ...(ownVat != null ? { vatPercent: ownVat } : {}),
        ...(isVatExempt(vatCell) ? { vatExempt: true } : {}),
      });
      // A row without a price keeps its own words ("Miễn phí"); a priced row shows its amount, before and after its VAT.
      if (price != null) {
        line.amount(money(amount));
        line.afterVat(money(round(amount - reduction + lineVat)));
      }
    }
    subtotal = round(subtotal);
    discount = round(discount);
    vat = round(vat);
    const total = round(subtotal - discount + vat);
    let words = false;
    const inWords = vietnameseMoneyWords(total);
    // The cell under the amounts ("Thành tiền"), else the row's last cell.
    const amountAt = (row: Row) => (columns.amount === undefined ? undefined : cellAt(row, columns.amount));
    // With an "after VAT" column the total (which includes VAT) and its words go under it, as in FillItemsTotals.
    const afterVatAt = (row: Row) => {
      const at = columns.amountAfterVat === undefined ? undefined : cellAt(row, columns.amountAfterVat);
      return at === undefined || at === labelIndex(row) || at === amountAt(row) ? undefined : at;
    };
    const wordsCell = (row: Row) => afterVatAt(row) ?? amountAt(row) ?? row.cells.length - 1;
    for (const row of summaryRows) {
      const kind = rowKind(row);
      if (kind === "words" && row.cells.length === 1) {
        // One cell "Bằng chữ: …": the words after its label.
        words = true;
        if (row.cells[0][0]) cellText_.set(row.cells[0][0].id, wordsText(row.cells[0][0].text, total));
      } else if (kind === "words" || row.cells.some((c) => isWordsLine(cellText(c)))) {
        // The total in words, under the total amount.
        words = true;
        const cell = row.cells[wordsCell(row)];
        if (cell?.[0]) cellText_.set(cell[0].id, inWords);
      } else if (amountAt(row) !== labelIndex(row)) {
        // As FillItemsTotals: "Cộng" and "Tổng tiền trước thuế" are after the discount.
        const value =
          kind === "discount"
            ? discount
            : kind === "vat"
              ? vat
              : kind === "total"
                ? total
                : kind === "subtotal"
                  ? round(subtotal - discount)
                  : null;
        if (kind === "total" && afterVatAt(row) !== undefined) {
          const line = original(row);
          line.afterVat(money(total));
          line.amount("");
        } else if (value != null) original(row).amount(money(value));
      }
      // A row with the total in words added under a summary row.
      for (const a of after(row.anchor)) {
        if (!a.words && !isWordsRow(a.cells[0] ?? "") && !a.cells.some(isWordsLine)) continue;
        words = true;
        const cells = [...(addedText.get(a.id) ?? a.cells)];
        if (isWordsRow(cells[0] ?? "")) cells[0] = wordsText(cells[0], total);
        else cells[wordsCell(row)] = inWords;
        addedText.set(a.id, cells);
      }
    }
    // The total written in the text ("Tổng giá trị hợp đồng: … VNĐ (Số tiền bằng chữ: …)") follows the table too.
    for (const block of blocks) {
      if (block.tableId != null) continue;
      const next = totalText(block.text, total);
      if (next) cellText_.set(block.id, next);
    }
    return {
      tableId,
      items,
      vatPercent: rate,
      cellText: cellText_,
      addedRowText: addedText,
      itemAnchors: new Set([header.anchor, ...itemRows.map((r) => r.anchor)]),
      wordsAnchor: words ? null : (summaryRows.filter((r) => rowKind(r) === "total").at(-1)?.anchor ?? null),
    };
  }
  return null;
}
