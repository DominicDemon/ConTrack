export type DraftField = {
  key: string;
  label: string;
  required: boolean;
  dataType?: "TEXT" | "NUMBER" | "DATE" | "SELECT";
  options?: string[];
  min?: number | null;
  max?: number | null;
};
export type DraftTerm = {
  key: string;
  title: string;
  content: string;
  editable: boolean;
  titleEn?: string | null;
  contentEn?: string | null;
};
export type TemplateDefinition = {
  id: string;
  name: string;
  revision: string;
  isDemo: boolean;
  isImported?: boolean;
  documentType?: number;
  wordStorageKey?: string | null;
  wordSha256?: string | null;
  manualWordContent?: boolean;
  fields: DraftField[];
  terms: DraftTerm[];
};
export type DraftItem = {
  productId: string | null;
  name: string;
  quantity: number;
  unitPrice: number;
  discountPercent: number;
  discountAmount: number;
};
export type DraftTotals = { subtotal: number; discount: number; vat: number; total: number };
export type DraftMilestone = {
  key: string;
  title: string;
  termKey: string;
  percent: number;
  amount: number;
  anchor: "DATE" | "SIGNED" | "HANDOVER";
  offsetDays: number;
  dueDate: string | null;
  condition: string;
};
export type DraftContent = {
  documentKind?: string | null;
  contractNumber?: string | null;
  paymentMethod?: "BANK_TRANSFER" | "CASH" | "CASH_OR_TRANSFER" | null;
  formatVersion?: number;
  partyType?: string;
  customerBusinessId?: string | null;
  paymentMode?: "PERCENT" | "AMOUNT";
  milestones?: DraftMilestone[];
  templateId: string;
  customerId: string;
  name: string;
  fields: Record<string, string>;
  items: DraftItem[];
  terms: DraftTerm[];
  vatPercent: number;
  effectiveDate: string | null;
  expireDate: string | null;
  templateSnapshot: TemplateDefinition | null;
  totals: DraftTotals;
  missingFields: string[];
  languageMode?: "VI_EN" | null;
  nameEn?: string | null;
  fieldsEn?: Record<string, string> | null;
};
export const money = (amount: number) => new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 2 }).format(amount);
/** "16:30 02/12/2026": the one way both sites write a time. */
export const dateTime = (value: string) =>
  new Date(value.endsWith("Z") ? value : value + "Z").toLocaleString("vi-VN", {
    day: "2-digit",
    month: "2-digit",
    year: "numeric",
    hour: "2-digit",
    minute: "2-digit",
  });
