import { internalApi } from "@/services/internal-api";

export type QuotationStatus = "Draft" | "Sent" | "Viewed" | "Accepted" | "Rejected" | "Expired";
export type QuotationItem = {
  id: number; productId: string | null; serviceId: string | null; name: string; productCode: string | null; sectionKey: string | null; groupName: string | null;
  description: string | null; quantity: number; unit: string | null; unitPrice: number;
  discountAmount: number; taxRate: number; lineTotal: number; columnValues: Record<string, string>;
};
export type QuotationTableColumn = { key: string; label: string };
export type QuotationSection = { key: string; title: string; columns: QuotationTableColumn[] };
export type Quotation = {
  id: number; number: string; customerId: string; customerName: string | null;
  versionId: number; versionNumber: number; title: string; description: string | null;
  issueDate: string; expirationDate: string; currencyCode: string; subtotal: number;
  discountAmount: number; taxAmount: number; grandTotal: number; status: QuotationStatus;
  termsAndConditions: string | null; internalNotes: string | null; createdAtUtc: string;
  sentAtUtc: string | null; viewedAtUtc: string | null; customerResponse: string | null;
  customerResponseReason: string | null; respondedAtUtc: string | null; items: QuotationItem[];
  columns: QuotationTableColumn[];
  sections: QuotationSection[];
  relatedContractId: string | null; emailDeliveryStatus: string | null;
  emailDeliveryError: string | null; accessLinkActive: boolean;
};
export type SaveQuotation = {
  customerId: string; title: string; description: string; currencyCode: string;
  expirationDate: string; termsAndConditions: string; internalNotes: string;
  discountRate: number;
  columns: QuotationTableColumn[];
  sections: QuotationSection[];
  items: Array<{ productId: string | null; serviceId: string | null; name: string; productCode: string; sectionKey: string;
    groupName: string; description: string; quantity: number; unit: string; unitPrice: number; taxRate: number; columnValues: Record<string, string> }>;
};
export type CustomerOption = { id: string; name: string; phone: string; email: string | null };
export type CatalogOption = { id: string; name: string; unit: string | null; price: number | null; code?: string | null; description?: string | null };
export type ShareResult = { accessUrl: string; expiresAtUtc: string; deliveryStatus: string; deliveryError: string | null };

export const quotationApi = {
  list: () => internalApi<Quotation[]>("/quotations"),
  get: (id: number) => internalApi<Quotation>(`/quotations/${id}`),
  history: (id: number) => internalApi<Quotation[]>(`/quotations/${id}/versions`),
  create: (request: SaveQuotation) => internalApi<Quotation>("/quotations", "POST", request),
  update: (id: number, request: SaveQuotation) => internalApi<Quotation>(`/quotations/${id}`, "PUT", request),
  duplicate: (id: number) => internalApi<Quotation>(`/quotations/${id}/duplicate`, "POST", {}),
  createVersion: (id: number) => internalApi<Quotation>(`/quotations/${id}/versions`, "POST", {}),
  removeDraft: (id: number) => internalApi<void>(`/quotations/${id}`, "DELETE"),
  send: (id: number) => internalApi<ShareResult>(`/quotations/${id}/send`, "POST", { expiresInDays: 14 }),
  retrySend: (id: number) => internalApi<ShareResult>(`/quotations/${id}/send/retry`, "POST", {}),
  revoke: (id: number) => internalApi<void>(`/quotations/${id}/revoke`, "POST", {}),
  searchCustomers: (search = "") => internalApi<CustomerOption[]>(`/quotations/customers?search=${encodeURIComponent(search)}`),
  products: (search = "") => internalApi<CatalogOption[]>(`/catalog/products?search=${encodeURIComponent(search)}`),
  services: () => internalApi<Array<CatalogOption & { active: boolean }>>("/catalog/services"),
  async export(id: number, format: "docx" | "xlsx") {
    const response = await fetch(`/api/internal/quotations/${id}/export/${format}`, { credentials: "same-origin", cache: "no-store" });
    if (!response.ok) throw new Error("Không thể tải tệp báo giá.");
    return response.blob();
  },
};
