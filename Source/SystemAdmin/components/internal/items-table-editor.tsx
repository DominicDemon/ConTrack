"use client";
import { useState } from "react";
import { Plus, Trash2 } from "lucide-react";
import { estimateTotals, money, type DraftContent, type DraftItem, type ProductOption } from "@/services/internal-api";
import type { DocumentRule } from "../../../Shared/document-rules";
import { internalStyles as ui } from "./internal-theme";
import s from "./word-clause-table.module.css";

const blank = (): DraftItem => ({ productId: null, name: "", quantity: 1, unitPrice: 0, discountPercent: 0, discountAmount: 0 });
const lineAmount = (item: DraftItem) => {
  const line = item.quantity * item.unitPrice;
  return line - (item.discountPercent > 0 ? line * item.discountPercent / 100 : item.discountAmount);
};

/** A money cell: shows "8.000.000", keeps only digits while typing. */
function Money({ value, label, onChange, disabled }: { value: number; label: string; onChange: (value: number) => void; disabled?: boolean }) {
  return <input className={s.input} inputMode="numeric" aria-label={label} disabled={disabled} value={value ? money(value) : ""} placeholder="0"
    onChange={e => onChange(Number(e.target.value.replace(/\D/g, "").slice(0, 13)) || 0)}/>;
}

/** A row's VAT rate: shows the rate in use, may be emptied while typing, and becomes 0 when left empty. */
function Vat({ value, label, onChange, disabled }: { value: number; label: string; onChange: (value: number) => void; disabled?: boolean }) {
  const [text, setText] = useState<string | null>(null);
  return <input className={s.input} inputMode="numeric" aria-label={label} disabled={disabled} value={text ?? String(value)}
    onFocus={() => setText(String(value))} onBlur={() => { if (!text) onChange(0); setText(null); }}
    onChange={e => { const digits = e.target.value.replace(/\D/g, "").slice(0, 3); setText(digits); onChange(Math.min(100, Number(digits) || 0)); }}/>;
}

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
  const insert = (at: number, item: DraftItem = blank()) => change(c => { const items = [...c.items]; items.splice(at, 0, { ...item, vatPercent: item.vatPercent ?? c.vatPercent }); return { ...c, items }; });
  const columns = prices ? 7 : 4;
  return <div id="contract-items" tabIndex={-1} className="mb-4 grid gap-2">
    <strong className="text-sm">{rule.itemsLabel}</strong>
    <div className={s.grid} style={{ "--columns": columns } as React.CSSProperties}>
      <table>
        <tbody><tr>
          <td>Sản phẩm / dịch vụ</td><td>Đơn vị</td><td>Số lượng</td>
          {prices && <><td>Đơn giá (VNĐ)</td><td>VAT (%)</td><td>Thành tiền (VNĐ)</td></>}
          {!readOnly && <td className="w-9"/>}
        </tr>
          {content.items.map((item, index) => <tr key={index}>
            <td><textarea className={s.input} rows={1} maxLength={500} aria-label={`Hàng ${index + 1}: sản phẩm`} disabled={readOnly} value={item.name} onChange={e => edit(index, { name: e.target.value })}/></td>
            <td><input className={s.input} maxLength={50} aria-label={`Hàng ${index + 1}: đơn vị`} placeholder="bộ, tháng…" disabled={readOnly} value={item.unit ?? ""} onChange={e => edit(index, { unit: e.target.value })}/></td>
            <td><input className={s.input} inputMode="numeric" aria-label={`Hàng ${index + 1}: số lượng`} disabled={readOnly} value={item.quantity || ""} placeholder="1"
              onChange={e => edit(index, { quantity: Number(e.target.value.replace(/\D/g, "").slice(0, 7)) || 0 })} onBlur={() => { if (item.quantity < 1) edit(index, { quantity: 1 }); }}/></td>
            {prices && <>
              <td><Money label={`Hàng ${index + 1}: đơn giá`} disabled={readOnly} value={item.unitPrice} onChange={unitPrice => edit(index, { unitPrice })}/></td>
              <td><Vat label={`Hàng ${index + 1}: VAT (%)`} disabled={readOnly} value={item.vatPercent ?? content.vatPercent} onChange={vatPercent => edit(index, { vatPercent })}/></td>
              <td className="text-right tabular-nums"><span className={s.text}>{money(lineAmount(item))}</span></td>
            </>}
            {!readOnly && <td className="align-middle"><div className="grid gap-1">
              <button type="button" className={s.addRow} title="Thêm hàng dưới" aria-label={`Thêm hàng dưới hàng ${index + 1}`} onClick={() => insert(index + 1)}><Plus size={14}/></button>
              <button type="button" className={s.addRow} title="Xóa hàng" aria-label={`Xóa hàng ${index + 1}`} onClick={() => change(c => ({ ...c, items: c.items.filter((_, i) => i !== index) }))}><Trash2 size={14}/></button>
            </div></td>}
          </tr>)}
          {!content.items.length && <tr><td colSpan={columns}>
            {readOnly ? <span className={s.text}>Chưa có hạng mục.</span>
              : <button type="button" className={ui.secondaryButton} onClick={() => insert(0)}><Plus size={14}/> Thêm hàng đầu tiên</button>}
          </td></tr>}
          {prices && <>
            {totals.discount > 0 && <tr><td colSpan={5}>Giảm giá</td><td className="text-right tabular-nums">-{money(totals.discount)}</td>{!readOnly && <td/>}</tr>}
            <tr><td colSpan={5}>Thuế VAT (theo cột VAT của từng hàng)</td>
              <td className="text-right tabular-nums">{money(totals.vat)}</td>{!readOnly && <td/>}</tr>
            <tr className="font-semibold"><td colSpan={5}>Tổng cộng</td><td className="text-right tabular-nums">{money(totals.total)}</td>{!readOnly && <td/>}</tr>
          </>}
        </tbody>
      </table>
    </div>
    {!readOnly && products.length > 0 && <select className={ui.field} aria-label="Thêm sản phẩm từ danh mục" value="" onChange={e => {
      const p = products.find(p => p.id === e.target.value);
      if (p) insert(content.items.length, { productId: p.id, name: p.name, unit: p.unit ?? undefined, quantity: 1, unitPrice: p.price, discountPercent: 0, discountAmount: 0 });
    }}><option value="">Thêm sản phẩm từ danh mục…</option>{products.map(p => <option value={p.id} key={p.id}>{p.name} — {money(p.price)} ₫</option>)}</select>}
  </div>;
}
