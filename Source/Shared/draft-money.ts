import type { DraftContent, DraftItem } from "../SystemAdmin/services/internal-api";

export const roundMoney = (n: number) => Math.round((n + Number.EPSILON) * 100) / 100;

/** The VAT rate a line is taxed at: 0 when it is not taxed ("/"), its own rate, else the contract's. As InternalDraftPolicy.VatRate. */
export const vatRate = (item: DraftItem, contractVat: number) =>
  item.vatExempt ? 0 : (item.vatPercent ?? contractVat);

/** A line's VAT as printed: "/" when it is not taxed, else its rate ("8%"). */
export const vatText = (item: DraftItem, contractVat: number) =>
  item.vatExempt ? "/" : `${vatRate(item, contractVat)}%`;

/** One line's money, as InternalDraftPolicy.LineAmounts: the discount comes off quantity × price, VAT is on what remains. */
export function lineAmounts(item: DraftItem, contractVat: number) {
  const line = roundMoney(item.quantity * item.unitPrice);
  const reduction = item.discountPercent > 0 ? roundMoney((line * item.discountPercent) / 100) : item.discountAmount;
  const vat = roundMoney(((line - reduction) * vatRate(item, contractVat)) / 100);
  return { line, reduction, vat, afterVat: roundMoney(line - reduction + vat) };
}

export function draftTotals(content: Pick<DraftContent, "items" | "vatPercent">) {
  let subtotal = 0,
    discount = 0,
    vat = 0;
  for (const item of content.items) {
    const a = lineAmounts(item, content.vatPercent);
    subtotal += a.line;
    discount += a.reduction;
    vat += a.vat;
  }
  return {
    subtotal: roundMoney(subtotal),
    discount: roundMoney(discount),
    vat: roundMoney(vat),
    total: roundMoney(subtotal - discount + vat),
  };
}
