import type { DraftContent } from "../SystemAdmin/services/internal-api";
import { vietnameseMoneyWords } from "./money-words";
import { draftTotals, lineAmounts, roundMoney, vatText } from "./draft-money";

const money = (n: number) => new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 2 }).format(n);
export function renderContract(content: DraftContent) {
  const round = roundMoney;
  // Each line is taxed at its own rate, as the server works it out.
  const totals = draftTotals(content);
  let allocated = 0;
  const rows = content.milestones ?? [];
  const milestones = rows.map((m, i) => {
    let amount = content.paymentMode === "AMOUNT" ? m.amount : round((totals.total * m.percent) / 100);
    if (
      content.paymentMode !== "AMOUNT" &&
      rows.reduce((sum, r) => sum + r.percent, 0) === 100 &&
      i === rows.length - 1
    )
      amount = round(totals.total - allocated);
    allocated = round(allocated + amount);
    const due =
      m.anchor === "DATE"
        ? m.dueDate || "Chưa chọn ngày"
        : `${m.offsetDays} ngày lịch sau ${m.anchor === "SIGNED" ? "ngày ký đủ" : "ngày bàn giao"}`;
    return { ...m, amount, due };
  });
  const fields: Record<string, string> = {
    ...content.fields,
    CONTRACT_NAME: content.name,
    EFFECTIVE_DATE: content.effectiveDate ?? "",
    EXPIRE_DATE: content.expireDate ?? "",
    CONTRACT_NUMBER: content.contractNumber ?? "",
    PAYMENT_METHOD: paymentMethodLabel(content.paymentMethod),
    SUBTOTAL: money(totals.subtotal),
    DISCOUNT: money(totals.discount),
    VAT: money(totals.vat),
    TOTAL_AMOUNT: money(totals.total),
    TOTAL_AMOUNT_WORDS: vietnameseMoneyWords(totals.total),
    CONTRACT_TOTAL_AMOUNT: money(totals.total),
    CONTRACT_CURRENCY: "VND",
    ITEM_LIST: content.items
      .map((item, i) =>
        `${i + 1}. ${item.name}: ${item.quantity} ${item.unit ?? ""} × ${money(item.unitPrice)} VND, ${item.vatExempt ? "không chịu thuế" : "VAT " + vatText(item, content.vatPercent)}, thành tiền ${money(lineAmounts(item, content.vatPercent).afterVat)} VND`.replace(
          "  ",
          " ",
        ),
      )
      .join("; "),
    PAYMENT_SCHEDULE: milestones
      .map((m) => `${m.title}: ${money(m.amount)} VND — ${m.due}${m.condition ? "; " + m.condition : ""}`)
      .join("\n"),
  };
  const resolve = (text: string) =>
    text.replace(/\{\{([^{}]*)\}\}/g, (_, key: string) => fields[key]?.trim() || `[Chưa điền: ${key}]`);
  const fill = (text: string) => ((content.formatVersion ?? 1) < 2 ? text : resolve(text));
  return {
    totals,
    milestones,
    terms: content.terms.map((t) => ({
      ...t,
      title: fill(t.title),
      content: fill(t.content),
      titleEn: t.titleEn ? fill(t.titleEn) : "",
      contentEn: t.contentEn ? fill(t.contentEn) : "",
    })),
  };
}

export function paymentMethodLabel(method: DraftContent["paymentMethod"]): string {
  switch (method) {
    case "BANK_TRANSFER":
      return "Chuyển khoản";
    case "CASH":
      return "Tiền mặt";
    case "CASH_OR_TRANSFER":
      return "Tiền mặt hoặc chuyển khoản";
    default:
      return "";
  }
}
