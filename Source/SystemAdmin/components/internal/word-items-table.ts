import { money, type DraftItem } from "@/services/internal-api";
import type { DocumentBlock } from "./word-document-layout";

/** A row added under a row of a Word table: a copy of that row with these cell texts (one per cell of the row). */
export type AddedRow = { id: string; afterBlockId: string; cells: string[]; order: number };

type Column = "name" | "unit" | "quantity" | "price" | "vat" | "amount";
type Row = { anchor: string; cells: DocumentBlock[][] };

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
};

const headers: [Column, RegExp][] = [
  ["quantity", /số\s*lượng|^sl\b/iu],
  ["price", /đơn\s*giá/iu],
  ["amount", /thành\s*tiền/iu],
  ["unit", /đơn\s*vị|^đvt/iu],
  ["vat", /^(thuế|vat)/iu],
  ["name", /sản\s*phẩm|hạng\s*mục|tên|dịch\s*vụ|hàng\s*h[oó]a|nội\s*dung/iu],
];
const isVatRow = (text: string) => /^\s*(thuế|vat)/iu.test(text);
const isTotalRow = (text: string) => /tổng/iu.test(text);
const isSubtotalRow = (text: string) => /^\s*(cộng|tạm\s*tính)/iu.test(text);

/** Reads "8.000.000", "16,000,000", "02", "1,5" or "10%". */
export function parseAmount(text: string): number | null {
  const value = text.replace(/vn[đd]|₫|đ|%|\s/giu, "");
  if (!value) return null;
  const normalized = /^\d{1,3}(\.\d{3})+(,\d+)?$/.test(value) ? value.replace(/\./g, "").replace(",", ".")
    : /^\d{1,3}(,\d{3})+(\.\d+)?$/.test(value) ? value.replace(/,/g, "") : value.replace(",", ".");
  const n = Number(normalized);
  return Number.isFinite(n) && n >= 0 ? n : null;
}

const round = (n: number) => Math.round((n + Number.EPSILON) * 100) / 100;

const DIGITS = ["không", "một", "hai", "ba", "bốn", "năm", "sáu", "bảy", "tám", "chín"];
/** Reads 0–999; `full` keeps "không trăm" and "linh" inside a bigger number (1.005 → một nghìn không trăm linh năm). */
function hundreds(n: number, full: boolean): string {
  const h = Math.floor(n / 100), t = Math.floor(n / 10) % 10, u = n % 10, words: string[] = [];
  if (h || full) words.push(DIGITS[h], "trăm");
  if (t > 1) words.push(DIGITS[t], "mươi");
  else if (t === 1) words.push("mười");
  else if (u && (h || full)) words.push("linh");
  if (u) words.push(t > 1 && u === 1 ? "mốt" : t >= 1 && u === 5 ? "lăm" : t > 1 && u === 4 ? "tư" : DIGITS[u]);
  return words.join(" ");
}
/** An amount in Vietnamese words, as written in contracts: 14.000.000 → "Mười bốn triệu đồng". */
export function vietnameseMoneyWords(amount: number): string {
  let n = Math.floor(Math.abs(amount));
  if (n === 0) return "Không đồng";
  const units = ["", "nghìn", "triệu", "tỷ", "nghìn tỷ", "triệu tỷ"];
  const groups: number[] = [];
  while (n > 0) { groups.push(n % 1000); n = Math.floor(n / 1000); }
  const parts: string[] = [];
  for (let i = groups.length - 1; i >= 0; i--) {
    if (!groups[i]) continue;
    parts.push(hundreds(groups[i], parts.length > 0), units[i] ?? "");
  }
  const text = parts.filter(Boolean).join(" ").replace(/\s+/g, " ").trim();
  return text.charAt(0).toUpperCase() + text.slice(1) + " đồng";
}

/** "Tổng giá trị hợp đồng: 14.000.000 VNĐ (Số tiền bằng chữ: …)" written in the content, refreshed from the items total. */
const totalSentence = /(tổng\s+giá\s+trị(?:\s+của)?\s+hợp\s+đồng[^:：\d]*[:：]?\s*)(\d[\d.,]*)/iu;
const wordsSentence = /((?:số\s+tiền\s+)?bằng\s+chữ\s*[:：]\s*)([^)\n]*?)(\s*\.\/\.|\.)?(?=\)|\n|$)/iu;
function totalText(text: string, total: number) {
  if (!totalSentence.test(text)) return null;
  const next = text.replace(totalSentence, (_, label: string) => label + money(total))
    .replace(wordsSentence, (_, label: string, _words: string, tail?: string) => label + vietnameseMoneyWords(total) + (tail ?? ""));
  return next === text ? null : next;
}
const cellText = (cell: DocumentBlock[] | undefined) => (cell ?? []).map(b => b.text).join("\n").trim();

/** The grid position each cell of a row starts at (a merged cell spans several positions). */
function positions(cells: { colSpan?: number }[]) {
  let at = 0;
  return cells.map(c => { const start = at; at += c.colSpan ?? 1; return start; });
}
function cellAt(row: Row, position: number) {
  const starts = positions(row.cells.map(c => c[0]));
  let index = -1;
  starts.forEach((start, i) => { if (start <= position) index = i; });
  return index < 0 ? undefined : index;
}

function tableRows(blocks: DocumentBlock[]): Row[] {
  const rowIds = [...new Set(blocks.map(b => b.row!))];
  return rowIds.map(rowId => {
    const rowBlocks = blocks.filter(b => b.row === rowId);
    const cellIds = [...new Set(rowBlocks.map(b => b.cell!))];
    return { anchor: rowBlocks[0].id, cells: cellIds.map(cellId => rowBlocks.filter(b => b.cell === cellId)) };
  });
}

/**
 * Finds the contract's items table (a header with "Số lượng" and "Đơn giá") in the Word content and works it like the old
 * items box: each row under the header is an item, the "Thuế VAT (x%)" row sets the rate, and the amount column, the VAT
 * row and the total row are filled from the items.
 */
export function readItemsTable(blocks: DocumentBlock[], added: AddedRow[], defaultVat: number): ItemsTable | null {
  const tableIds = [...new Set(blocks.filter(b => b.tableId != null).map(b => b.tableId!))];
  for (const tableId of tableIds) {
    const rows = tableRows(blocks.filter(b => b.tableId === tableId));
    const headerIndex = rows.findIndex(r => r.cells.some(c => /số\s*lượng/iu.test(cellText(c))) && r.cells.some(c => /đơn\s*giá/iu.test(cellText(c))));
    if (headerIndex < 0) continue;
    const header = rows[headerIndex];
    const starts = positions(header.cells.map(c => c[0]));
    const columns: Partial<Record<Column, number>> = {};
    header.cells.forEach((cell, i) => {
      const text = cellText(cell);
      const kind = headers.find(([key, pattern]) => columns[key] === undefined && pattern.test(text))?.[0];
      if (kind) columns[kind] = starts[i];
    });
    columns.name ??= starts[0];
    const below = rows.slice(headerIndex + 1);
    const firstSummary = below.findIndex(r => isVatRow(cellText(r.cells[0])) || isTotalRow(cellText(r.cells[0])) || isSubtotalRow(cellText(r.cells[0])));
    const itemRows = firstSummary < 0 ? below : below.slice(0, firstSummary);
    const summaryRows = firstSummary < 0 ? [] : below.slice(firstSummary);
    const vatRow = summaryRows.find(r => isVatRow(cellText(r.cells[0])));
    const rate = vatRow ? parseAmount(cellText(vatRow.cells[0]).match(/(\d+(?:[.,]\d+)?)\s*%/u)?.[1] ?? "") ?? defaultVat : defaultVat;

    // An item row read the same way whether it came from the Word file or was added with "+".
    type Line = { read: (column: Column) => string; amount: (text: string) => void; amountText: string };
    const lines: Line[] = [];
    const cellText_ = new Map<string, string>();
    const addedText = new Map<string, string[]>();
    const original = (row: Row): Line => {
      const at = (column: Column) => columns[column] === undefined ? undefined : cellAt(row, columns[column]!);
      const amountCell = at("amount");
      return { read: c => { const i = at(c); return i === undefined ? "" : cellText(row.cells[i]); },
        amountText: amountCell === undefined ? "" : cellText(row.cells[amountCell]),
        amount: text => { if (amountCell !== undefined && row.cells[amountCell][0]) cellText_.set(row.cells[amountCell][0].id, text); } };
    };
    const fromAdded = (row: Row, addedRow: AddedRow): Line => {
      const at = (column: Column) => columns[column] === undefined ? undefined : cellAt(row, columns[column]!);
      const amountCell = at("amount");
      return { read: c => { const i = at(c); return i === undefined ? "" : (addedRow.cells[i] ?? "").trim(); },
        amountText: amountCell === undefined ? "" : addedRow.cells[amountCell] ?? "",
        amount: text => { if (amountCell === undefined) return; const cells = [...(addedText.get(addedRow.id) ?? addedRow.cells)]; cells[amountCell] = text; addedText.set(addedRow.id, cells); } };
    };
    const after = (anchor: string) => added.filter(a => a.afterBlockId === anchor).sort((a, b) => a.order - b.order);
    // Rows added under the header come first, then each item row followed by the rows added under it.
    const source = header;
    for (const a of after(header.anchor)) lines.push(fromAdded(source, a));
    for (const row of itemRows) {
      lines.push(original(row));
      for (const a of after(row.anchor)) lines.push(fromAdded(row, a));
    }

    const items: DraftItem[] = [];
    let subtotal = 0, vat = 0;
    for (const line of lines) {
      const name = line.read("name");
      if (!name) continue;
      const quantityText = line.read("quantity"), priceText = line.read("price");
      const quantity = Math.max(1, Math.round(parseAmount(quantityText) ?? 1));
      const price = parseAmount(priceText);
      const ownVat = columns.vat === undefined ? null : parseAmount(line.read("vat"));
      const unit = line.read("unit");
      const amount = round(quantity * (price ?? 0));
      subtotal += amount;
      vat += round(amount * (ownVat ?? rate) / 100);
      items.push({ productId: null, name: name.slice(0, 500), quantity, unitPrice: price ?? 0, discountPercent: 0, discountAmount: 0,
        ...(unit ? { unit: unit.slice(0, 50) } : {}), ...(ownVat != null ? { vatPercent: ownVat } : {}) });
      // A row without a price keeps its own words ("Miễn phí"); a priced row shows its amount.
      if (price != null) line.amount(money(amount));
    }
    subtotal = round(subtotal); vat = round(vat);
    for (const row of summaryRows) {
      const label = cellText(row.cells[0]);
      const value = isVatRow(label) ? vat : isTotalRow(label) ? subtotal + vat : isSubtotalRow(label) ? subtotal : null;
      if (value != null) original(row).amount(money(value));
    }
    // The total written in the text ("Tổng giá trị hợp đồng: … VNĐ (Số tiền bằng chữ: …)") follows the table too.
    for (const block of blocks) {
      if (block.tableId != null) continue;
      const next = totalText(block.text, subtotal + vat);
      if (next) cellText_.set(block.id, next);
    }
    return { tableId, items, vatPercent: rate, cellText: cellText_, addedRowText: addedText,
      itemAnchors: new Set([header.anchor, ...itemRows.map(r => r.anchor)]) };
  }
  return null;
}
