"use client";
import { useState } from "react";
import { Plus, Trash2, X } from "lucide-react";
import { estimateTotals, money, type DraftContent, type DraftItem, type ProductOption } from "@/services/internal-api";
import type { DocumentRule } from "../../../Shared/document-rules";
import { lineAmounts, vatText } from "../../../Shared/draft-money";
import { vietnameseMoneyWords } from "../../../Shared/money-words";
import { cleanNumberText } from "../../../Shared/number-text";
import { internalStyles as ui } from "./internal-theme";
import s from "./word-clause-table.module.css";

const blank = (): DraftItem => ({ productId: null, name: "", quantity: 1, unitPrice: 0, discountPercent: 0, discountAmount: 0 });

/** A money cell: shows "8.000.000", keeps only digits while typing. */
function Money({ value, label, onChange, disabled }: { value: number; label: string; onChange: (value: number) => void; disabled?: boolean }) {
  return <input className={s.input} inputMode="numeric" aria-label={label} disabled={disabled} value={value ? money(value) : ""} placeholder="0"
    onChange={e => onChange(Number(e.target.value.replace(/\D/g, "").slice(0, 13)) || 0)}/>;
}

/**
 * A VAT rate: shows the rate in use, may be emptied while typing, and becomes 0 when left empty. A row's rate may also be
 * "/" (or "-"): the row is not taxed, which is kept apart from a 0% rate and printed "/".
 */
function Vat({ value, exempt, label, onChange, disabled, allowExempt }: {
  value: number; exempt?: boolean; label: string; onChange: (value: number, exempt: boolean) => void; disabled?: boolean; allowExempt?: boolean;
}) {
  const [text, setText] = useState<string | null>(null);
  const shown = exempt ? "/" : String(value);
  return <input className={s.input} inputMode={allowExempt ? "text" : "numeric"} aria-label={label} disabled={disabled} value={text ?? shown}
    title={allowExempt ? "Nhập % hoặc \"/\" nếu không chịu thuế" : undefined}
    onFocus={e => { setText(shown); e.target.select(); }} onBlur={() => { if (!text) onChange(0, false); setText(null); }}
    onChange={e => {
      if (allowExempt && /^\s*[/\-–]/.test(e.target.value)) { setText("/"); onChange(0, true); return; }
      const digits = cleanNumberText(e.target.value).slice(0, 3);
      setText(digits); onChange(Math.min(100, Number(digits) || 0), false);
    }}/>;
}

/** A row's discount: "10%" is a percent of the row, a plain number an amount ("500.000"), never more than the row. */
function Discount({ item, label, onChange, disabled }: {
  item: DraftItem; label: string; onChange: (patch: Pick<DraftItem, "discountPercent" | "discountAmount">) => void; disabled?: boolean;
}) {
  const [text, setText] = useState<string | null>(null);
  const shown = item.discountPercent > 0 ? `${item.discountPercent}%` : item.discountAmount ? money(item.discountAmount) : "";
  const line = item.quantity * item.unitPrice;
  return <input className={s.input} inputMode="decimal" aria-label={label} disabled={disabled} value={text ?? shown} placeholder="0"
    title="Nhập số tiền, hoặc % (ví dụ 10%)"
    onFocus={e => { setText(shown); e.target.select(); }} onBlur={() => setText(null)}
    onChange={e => {
      if (e.target.value.includes("%")) {
        const number = cleanNumberText(e.target.value.replace(/\./g, ","), { decimals: 2 });
        const percent = Math.min(100, Number(number) || 0);
        setText(`${percent === 100 ? 100 : number}%`); onChange({ discountPercent: percent, discountAmount: 0 });
      } else {
        const amount = Math.min(line, Number(e.target.value.replace(/\D/g, "").slice(0, 13)) || 0);
        setText(amount ? money(amount) : ""); onChange({ discountPercent: 0, discountAmount: amount });
      }
    }}/>;
}

type Column = "unit" | "discount" | "vat" | "afterVat";

/**
 * The contract's items as a table inside its content, like the items table of a Word contract: one row per item, "+" under
 * any row, the amount of each row, VAT and the total worked out from the rows. Used when the content has no items table of its own.
 */
export default function ItemsTableEditor({ content, change, rule, products, readOnly }: {
  content: DraftContent; change: (update: (old: DraftContent) => DraftContent) => void; rule: DocumentRule;
  products: ProductOption[]; readOnly?: boolean;
}) {
  const prices = rule.itemPrices;
  const totals = estimateTotals(content);
  const edit = (index: number, patch: Partial<DraftItem>) => change(c => ({ ...c, items: c.items.map((item, i) => i === index ? { ...item, ...patch } : item) }));
  // Every column but the item, quantity, price and amount may be removed and added back. Without the VAT column every row
  // takes the contract's VAT, set in the total row. A draft saved without a column opens without it.
  const [shown, setShown] = useState<Record<Column, boolean>>(() => ({ unit: !content.items.length || content.items.some(i => i.unit != null),
    vat: !content.items.length || content.items.some(i => i.vatPercent != null),
    discount: content.items.some(i => i.discountPercent > 0 || i.discountAmount > 0),
    afterVat: content.items.some(i => i.vatPercent != null) }));
  const insert = (at: number, { unit, vatPercent, vatExempt, ...item }: DraftItem = blank()) => change(c => {
    const items = [...c.items];
    items.splice(at, 0, { ...item, ...(shown.unit && unit != null ? { unit } : {}),
      ...(shown.vat ? { vatPercent: vatPercent ?? c.vatPercent, ...(vatExempt ? { vatExempt } : {}) } : {}) });
    return { ...c, items };
  });
  const unit = shown.unit, vat = prices && shown.vat, discount = prices && shown.discount, afterVat = prices && shown.afterVat;
  const hide = (column: Column) => {
    setShown(old => ({ ...old, [column]: false }));
    // What a removed column held goes with it, so the totals are what the table shows.
    if (column === "afterVat") return;
    change(c => ({ ...c, items: c.items.map(({ unit, vatPercent, vatExempt, ...item }) =>
      column === "unit" ? { ...item, vatPercent, ...(vatExempt ? { vatExempt } : {}) }
        : column === "vat" ? { ...item, ...(unit != null ? { unit } : {}) }
          : { ...item, unit, vatPercent, ...(vatExempt ? { vatExempt } : {}), discountPercent: 0, discountAmount: 0 }) }));
  };
  const labels: [Column, string][] = [["unit", "Đơn vị"], ...(prices ? [["discount", "Giảm giá"], ["vat", "VAT (%)"], ["afterVat", "Thành tiền sau VAT"]] as [Column, string][] : [])];
  const hidden = labels.filter(([key]) => !shown[key]);
  const remove = (column: Column, label: string) => !readOnly && <button type="button" className="ml-1 inline-grid size-5 place-items-center rounded align-middle text-muted-foreground hover:bg-destructive/10 hover:text-destructive"
    title="Xóa cột" aria-label={`Xóa cột ${label}`} onClick={() => hide(column)}><X size={12}/></button>;
  // The VAT row and the row with the total in words may be removed too, and added back.
  const [rows, setRows] = useState({ vat: true, words: true });
  const tail = (label: string, onRemove?: () => void) => !readOnly && <td className="align-middle">{onRemove && <button type="button" className={s.addRow}
    title="Xóa hàng" aria-label={`Xóa hàng ${label}`} onClick={onRemove}><X size={14}/></button>}</td>;
  const rates = [...new Set(content.items.map(i => vatText(i, content.vatPercent)))];
  // Columns before "Thành tiền", which the total rows span.
  const before = 3 + (unit ? 1 : 0) + (discount ? 1 : 0) + (vat ? 1 : 0);
  const columns = prices ? before + 1 + (afterVat ? 1 : 0) + (readOnly ? 0 : 1) : 3 + (unit ? 1 : 0) + (readOnly ? 0 : 1);
  // A total row: its amount under "Thành tiền"; the total, which includes VAT, goes under "Thành tiền sau VAT" when shown.
  const amountCells = (value: React.ReactNode, underAfterVat = false) => {
    const cell = <td className="text-right tabular-nums"><span className={s.text}>{value}</span></td>;
    return !afterVat ? cell : underAfterVat ? <><td/>{cell}</> : <>{cell}<td/></>;
  };
  return <div id="contract-items" tabIndex={-1} className="mb-4 grid gap-2">
    <strong className="text-sm">{rule.itemsLabel}</strong>
    <div className={s.grid} style={{ "--columns": columns } as React.CSSProperties}>
      <table>
        <tbody><tr>
          <td>Sản phẩm / dịch vụ</td>{unit && <td>Đơn vị{remove("unit", "Đơn vị")}</td>}<td>Số lượng</td>
          {prices && <><td>Đơn giá (VNĐ)</td>{discount && <td>Giảm giá{remove("discount", "Giảm giá")}</td>}
            {vat && <td>VAT (%){remove("vat", "VAT (%)")}</td>}<td>Thành tiền (VNĐ)</td>
            {afterVat && <td>Thành tiền sau VAT (VNĐ){remove("afterVat", "Thành tiền sau VAT")}</td>}</>}
          {!readOnly && <td className="w-9"/>}
        </tr>
          {content.items.map((item, index) => {
            const amounts = lineAmounts(item, content.vatPercent);
            return <tr key={index}>
              <td><textarea className={s.input} rows={1} maxLength={500} aria-label={`Hàng ${index + 1}: sản phẩm`} disabled={readOnly} value={item.name} onChange={e => edit(index, { name: e.target.value })}/></td>
              {unit && <td><input className={s.input} maxLength={50} aria-label={`Hàng ${index + 1}: đơn vị`} placeholder="bộ, tháng…" disabled={readOnly} value={item.unit ?? ""} onChange={e => edit(index, { unit: e.target.value })}/></td>}
              <td><input className={s.input} inputMode="numeric" aria-label={`Hàng ${index + 1}: số lượng`} disabled={readOnly} value={item.quantity || ""} placeholder="1"
                onChange={e => edit(index, { quantity: Number(e.target.value.replace(/\D/g, "").slice(0, 7)) || 0 })} onBlur={() => { if (item.quantity < 1) edit(index, { quantity: 1 }); }}/></td>
              {prices && <>
                <td><Money label={`Hàng ${index + 1}: đơn giá`} disabled={readOnly} value={item.unitPrice} onChange={unitPrice => edit(index, { unitPrice })}/></td>
                {discount && <td><Discount label={`Hàng ${index + 1}: giảm giá`} disabled={readOnly} item={item} onChange={patch => edit(index, patch)}/></td>}
                {vat && <td><Vat label={`Hàng ${index + 1}: VAT (%)`} disabled={readOnly} allowExempt value={item.vatPercent ?? content.vatPercent} exempt={!!item.vatExempt}
                  onChange={(vatPercent, exempt) => edit(index, { vatPercent, vatExempt: exempt || undefined })}/></td>}
                <td className="text-right tabular-nums"><span className={s.text}>{money(amounts.line)}</span></td>
                {afterVat && <td className="text-right tabular-nums"><span className={s.text}>{money(amounts.afterVat)}</span></td>}
              </>}
              {!readOnly && <td className="align-middle"><div className="grid gap-1">
                <button type="button" className={s.addRow} title="Thêm hàng dưới" aria-label={`Thêm hàng dưới hàng ${index + 1}`} onClick={() => insert(index + 1)}><Plus size={14}/></button>
                <button type="button" className={s.addRow} title="Xóa hàng" aria-label={`Xóa hàng ${index + 1}`} onClick={() => change(c => ({ ...c, items: c.items.filter((_, i) => i !== index) }))}><Trash2 size={14}/></button>
              </div></td>}
            </tr>;
          })}
          {!content.items.length && <tr><td colSpan={columns}>
            {readOnly ? <span className={s.text}>Chưa có hạng mục.</span>
              : <button type="button" className={ui.secondaryButton} onClick={() => insert(0)}><Plus size={14}/> Thêm hàng đầu tiên</button>}
          </td></tr>}
          {prices && <>
            {/* As in the items table of a Word contract: the VAT row, the total, and under the total its amount in words. */}
            {totals.discount > 0 && <tr><td colSpan={before}><span className={s.text}>Giảm giá</span></td>{amountCells(`-${money(totals.discount)}`)}{tail("Giảm giá")}</tr>}
            {(rows.vat || !vat) && <tr><td colSpan={before}>{vat ? <span className={s.text}>Thuế VAT{rates.length === 1 && rates[0] !== "/" ? ` (${rates[0]})` : ""}</span>
              : <label className="flex items-center gap-1 px-2"><span>Thuế VAT (</span><span className="w-14"><Vat label="Thuế VAT (%)" disabled={readOnly}
                value={content.vatPercent} onChange={vatPercent => change(c => ({ ...c, vatPercent }))}/></span><span>%)</span></label>}</td>
              {amountCells(money(totals.vat))}
              {/* Without the VAT column this row holds the rate, so it stays. */}
              {tail("Thuế VAT", vat ? () => setRows(old => ({ ...old, vat: false })) : undefined)}</tr>}
            <tr className="font-semibold"><td colSpan={before}><span className={s.text}>Tổng cộng</span></td>
              {amountCells(money(totals.total), true)}{tail("Tổng cộng")}</tr>
            {rows.words && <tr><td colSpan={before}/>{amountCells(<em>{vietnameseMoneyWords(totals.total)}</em>, true)}
              {tail("số tiền bằng chữ", () => setRows(old => ({ ...old, words: false })))}</tr>}
          </>}
        </tbody>
      </table>
    </div>
    {!readOnly && (hidden.length > 0 || prices && (!rows.vat && vat || !rows.words)) && <div className="flex flex-wrap gap-2">{hidden.map(([key, label]) =>
      <button key={key} type="button" className={ui.secondaryButton} onClick={() => setShown(old => ({ ...old, [key]: true }))}><Plus size={14}/> Thêm cột {label}</button>)}
      {prices && !rows.vat && vat && <button type="button" className={ui.secondaryButton} onClick={() => setRows(old => ({ ...old, vat: true }))}><Plus size={14}/> Thêm hàng Thuế VAT</button>}
      {prices && !rows.words && <button type="button" className={ui.secondaryButton} onClick={() => setRows(old => ({ ...old, words: true }))}><Plus size={14}/> Thêm dòng số tiền bằng chữ</button>}</div>}
    {!readOnly && products.length > 0 && <select className={ui.field} aria-label="Thêm sản phẩm từ danh mục" value="" onChange={e => {
      const p = products.find(p => p.id === e.target.value);
      if (p) insert(content.items.length, { productId: p.id, name: p.name, unit: p.unit ?? undefined, quantity: 1, unitPrice: p.price, discountPercent: 0, discountAmount: 0 });
    }}><option value="">Thêm sản phẩm từ danh mục…</option>{products.map(p => <option value={p.id} key={p.id}>{p.name} — {money(p.price)} ₫</option>)}</select>}
  </div>;
}
