import type { DraftContent, DraftMilestone } from "../SystemAdmin/services/internal-api";
import { renderContract } from "./contract-renderer";
import { ruleFor, needsMilestones } from "./document-rules";
export type DraftIssue = { code: string; path: string; message: string };
export const roundMoney = (n: number) => Math.round((n + Number.EPSILON) * 100) / 100;
export function paymentSummary(c: DraftContent) {
  const rendered = renderContract(c);
  const allocated = roundMoney(rendered.milestones.reduce((n, m) => n + m.amount, 0));
  const percent = roundMoney((c.milestones ?? []).reduce((n, m) => n + m.percent, 0));
  return {
    total: rendered.totals.total,
    allocated,
    remaining: roundMoney(rendered.totals.total - allocated),
    percent,
    rows: rendered.milestones,
  };
}
export function convertPayments(c: DraftContent, mode: "PERCENT" | "AMOUNT"): DraftMilestone[] {
  const summary = paymentSummary(c);
  if (mode === "AMOUNT") return summary.rows.map(({ due, ...m }) => m);
  let allocated = 0;
  return summary.rows.map((m, i) => {
    const percent = summary.total ? roundMoney((m.amount / summary.total) * 100) : 0;
    const adjusted =
      summary.remaining === 0 && summary.total > 0 && i === summary.rows.length - 1
        ? roundMoney(100 - allocated)
        : percent;
    allocated = roundMoney(allocated + adjusted);
    const { due, ...row } = m;
    return { ...row, percent: adjusted };
  });
}
/** Whether this customer type needs the field: a business its tax code, a person the phone. Same rule as DraftCompletionPolicy.IsRequired. */
export function fieldRequired(f: { key: string; required?: boolean }, partyType?: string | null): boolean {
  if (f.key === "CUSTOMER_TAX_CODE") return partyType === "BUSINESS";
  if (f.key === "CUSTOMER_CONTACT_PHONE") return !!f.required && partyType !== "BUSINESS";
  return !!f.required;
}
export function draftIssues(c: DraftContent): DraftIssue[] {
  const issues: DraftIssue[] = [];
  const add = (code: string, path: string, message: string) => issues.push({ code, path, message });
  const rule = ruleFor(c.templateSnapshot);
  if (!c.name.trim()) add("required", "name", rule.type === 1 ? "Tên hợp đồng" : "Tên văn bản");
  if (rule.expireRequired && !c.expireDate)
    add(
      "required",
      "expireDate",
      rule.type === 1 ? "Vui lòng nhập ngày hết hạn hợp đồng." : `Vui lòng nhập ${rule.expireLabel.toLowerCase()}.`,
    );
  else if (rule.expireShown && c.expireDate && c.effectiveDate && c.expireDate < c.effectiveDate)
    add("invalid_date", "expireDate", `${rule.expireLabel} phải sau hoặc bằng ${rule.effectiveLabel.toLowerCase()}.`);
  if (rule.effectiveRequired && !c.effectiveDate) add("required", "effectiveDate", rule.effectiveLabel);
  if (rule.parentMilestone && c.parentMilestoneRequired && !c.parentMilestoneKey)
    add("required", "parentMilestoneKey", "Đợt thanh toán của hợp đồng");
  if (!c.customerId) add("required", "partyType", "Chọn khách hàng");
  if (!c.partyType) add("required", "partyType", "Chọn cá nhân hoặc doanh nghiệp");
  if (c.partyType === "BUSINESS" && !c.customerBusinessId)
    add("required", "customerBusinessId", "Chọn pháp nhân khách hàng");
  if (c.partyType === "BUSINESS" && !c.fields.CUSTOMER_TAX_CODE?.trim())
    add("required", "fields.CUSTOMER_TAX_CODE", "Mã số thuế pháp nhân");
  for (const f of c.templateSnapshot?.fields ?? []) {
    const value = c.fields[f.key]?.trim();
    // The tax code has its own check above.
    if (
      f.key !== "CUSTOMER_TAX_CODE" &&
      fieldRequired(f, c.partyType) &&
      !value &&
      !(c.templateSnapshot?.wordStorageKey && f.key.startsWith("PROVIDER_"))
    )
      add("required", "fields." + f.key, f.label);
    if (
      value &&
      f.dataType === "NUMBER" &&
      (!Number.isFinite(Number(value)) ||
        (f.min != null && Number(value) < f.min) ||
        (f.max != null && Number(value) > f.max))
    )
      add("invalid_number", "fields." + f.key, `${f.label}: số không hợp lệ`);
    if (value && f.dataType === "SELECT" && !f.options?.includes(value))
      add("invalid_choice", "fields." + f.key, `${f.label}: chọn giá trị trong danh sách`);
  }
  // A Word contract's items are the rows of the value table in its own text: say so, there is no other place to type them.
  // Items come only from the price table in the Word text: asked for when the Word has one (or it is not known yet).
  if (rule.itemsRequired && !c.items.length && c.templateSnapshot?.wordStorageKey && c.wordItemsTable !== false)
    add(
      "required",
      "items",
      c.templateSnapshot?.wordStorageKey && (c.templateSnapshot.documentType ?? 1) === 1
        ? WORD_ITEMS_MISSING
        : rule.itemsLabel,
    );
  if (rule.amountRequired && c.items.length && renderContract(c).totals.total <= 0)
    add("required", "items", "Số tiền phải lớn hơn 0");
  c.items.forEach((m, i) => {
    if (!m.name.trim() || m.quantity <= 0 || m.unitPrice < 0)
      add("invalid_item", `items.${i}`, `Hạng mục ${i + 1}: tên, số lượng hoặc đơn giá không hợp lệ`);
  });
  if (!c.terms.length || c.terms.some((t) => !t.title.trim() || (t.editable !== false && !t.content.trim())))
    add("required", "terms", "Nội dung điều khoản");
  if (c.languageMode === "VI_EN" && !c.nameEn?.trim()) add("required", "nameEn", "Tên hợp đồng tiếng Anh");
  if (
    c.languageMode === "VI_EN" &&
    c.terms.some((t) => t.editable !== false && (!t.titleEn?.trim() || !t.contentEn?.trim()))
  )
    add("required", "terms", "Điều khoản tiếng Anh");
  // A handover record, receipt or payment request has no schedule of its own.
  if (!rule.milestones) return issues;
  const rows = c.milestones ?? [],
    summary = paymentSummary(c);
  if (!rows.length && needsMilestones(rule, c.items.length)) add("required", "milestones", "Lịch thanh toán");
  rows.forEach((m, i) => {
    if (!m.title.trim()) add("required", `milestones.${i}.title`, `Đợt ${i + 1}: tên đợt`);
    // No term is chosen per instalment any more: the server gives a row without one the payment term, else the first (DraftCompletionPolicy).
    if (!c.terms.length) add("invalid_term", `milestones.${i}.termKey`, `Đợt ${i + 1}: nội dung hợp đồng`);
    if (m.anchor === "DATE" && !m.dueDate) add("required", `milestones.${i}.dueDate`, `Đợt ${i + 1}: ngày đến hạn`);
    if (m.percent < 0 || m.percent > 100 || m.amount < 0 || m.offsetDays < 0 || !Number.isInteger(m.offsetDays))
      add("invalid_payment", `milestones.${i}`, `Đợt ${i + 1}: dữ liệu không hợp lệ`);
  });
  if (rows.length && (summary.remaining !== 0 || (c.paymentMode !== "AMOUNT" && summary.percent !== 100)))
    add("payment_total", "milestones", "Lịch thanh toán phải đủ tổng sau VAT");
  return issues;
}
export const WORD_ITEMS_MISSING = "Bảng giá trị hợp đồng trong văn bản Word chưa có dòng nào";
export const DEFAULT_PROVIDER_FIELDS: Record<string, string> = {
  PROVIDER_LEGAL_NAME: "CÔNG TY TNHH CÔNG NGHỆ ỨNG DỤNG VÀ TRUYỀN THÔNG DTC",
  PROVIDER_REPRESENTATIVE_NAME: "Nguyễn Thành Ý",
  PROVIDER_REPRESENTATIVE_TITLE: "Giám đốc",
  PROVIDER_ADDRESS: "Số 2, ngách 6, ngõ 200, đường Vĩnh Hưng, P. Vĩnh Hưng, quận Hoàng Mai, Hà Nội.",
  PROVIDER_PHONE: "(+84-4) 3 557-3636",
  PROVIDER_FAX: "(+84-4) 3 569-0588",
  PROVIDER_TAX_CODE: "0105801335",
  PROVIDER_BANK_NAME: "Ngân hàng TMCP Á Châu – PGD Thanh Xuân, Hà Nội.",
  PROVIDER_BANK_ACCOUNT_NUMBER: "131986829",
};

export const requiredPartyFields = [
  { key: "CUSTOMER_CONTACT_NAME", label: "Người đại diện khách hàng", required: true },
  { key: "CUSTOMER_COMPANY", label: "Tên bên khách hàng", required: true },
  { key: "CUSTOMER_CONTACT_PHONE", label: "SĐT khách hàng", required: true },
  { key: "CUSTOMER_ADDRESS", label: "Địa chỉ khách hàng", required: true },
  { key: "PROVIDER_LEGAL_NAME", label: "Tên pháp lý công ty", required: true },
  { key: "PROVIDER_REPRESENTATIVE_NAME", label: "Người đại diện công ty", required: true },
  { key: "PROVIDER_ADDRESS", label: "Địa chỉ công ty", required: true },
  { key: "PROVIDER_TAX_CODE", label: "Mã số thuế công ty", required: true },
  { key: "PROVIDER_PHONE", label: "Điện thoại công ty", required: false },
  { key: "PROVIDER_FAX", label: "Fax công ty", required: false },
  { key: "PROVIDER_REPRESENTATIVE_TITLE", label: "Chức vụ đại diện công ty", required: false },
  { key: "PROVIDER_BANK_ACCOUNT_NUMBER", label: "Tài khoản số công ty", required: false },
  { key: "PROVIDER_BANK_NAME", label: "Ngân hàng công ty", required: false },
];
export function sendIssues(c: DraftContent): DraftIssue[] {
  const issues = draftIssues(c);
  // The template's own required flags decide, party fields included; a party field the template lacks keeps its default.
  const own = c.templateSnapshot?.fields ?? [];
  for (const f of [...own, ...requiredPartyFields.filter((p) => !own.some((x) => x.key === p.key))]) {
    // Word templates carry Bên B in the file itself.
    if (c.templateSnapshot?.wordStorageKey && f.key.startsWith("PROVIDER_")) continue;
    const value = c.fields[f.key]?.trim() || (f.key.startsWith("PROVIDER_") ? DEFAULT_PROVIDER_FIELDS[f.key] : "");
    if (fieldRequired(f, c.partyType) && !value && !issues.some((i) => i.path === "fields." + f.key))
      issues.push({ code: "required", path: "fields." + f.key, message: f.label });
  }
  const clause = /^Điều\s*\d+/iu;
  c.terms.forEach((t, i) => {
    // A Word "Điều" whose text the upload split into sub-sections ("2.1 Nội dung…") is complete when one of them has text.
    if (c.templateSnapshot?.wordStorageKey && clause.test(t.title) && !t.content.trim()) {
      const next = c.terms.findIndex((x, j) => j > i && clause.test(x.title));
      if (c.terms.slice(i + 1, next < 0 ? undefined : next).length) return;
    }
    if ((!c.templateSnapshot?.wordStorageKey || t.editable !== false || clause.test(t.title)) && !t.content.trim())
      issues.push({ code: "required", path: "terms", message: `Thiếu nội dung điều khoản “${t.title}”.` });
  });
  return issues;
}
export function issueTarget(path: string) {
  return path.startsWith("milestones")
    ? "payment-schedule"
    : path.startsWith("fields.PROVIDER")
      ? "provider-fields"
      : path.startsWith("fields.CUSTOMER") || path === "partyType" || path === "customerBusinessId"
        ? "customer-fields"
        : path.startsWith("items")
          ? "contract-items"
          : path.startsWith("terms")
            ? "contract-terms"
            : "contract-info";
}
export function focusIssue(path: string) {
  const el = document.getElementById(issueTarget(path));
  const details = el?.querySelector("details");
  if (details) details.open = true;
  el?.scrollIntoView({ behavior: "smooth", block: "start" });
  el?.focus({ preventScroll: true });
}
