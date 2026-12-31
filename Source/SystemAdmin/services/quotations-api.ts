import { internalApi } from "@/services/internal-api";

export type QuotationDocument = {
  id: string;
  number: string;
  title: string;
  customerId: string | null;
  customerName: string | null;
  status: string;
  versionNo: string;
  fileName: string;
  updatedAt: string;
  reviewId: string | null;
  reviewStatus: string | null;
};
export type QuotationCustomer = {
  id: string;
  name: string;
  phone: string | null;
  email: string | null;
  emailValid: boolean;
};
export type QuotationFile = { fileName: string; base64: string };
export type QuotationReview = {
  id: string;
  versionId: string;
  versionNo: string;
  status: string;
  sentAt: string;
  sentByName: string;
  message: string | null;
  firstViewedAt: string | null;
  customerNote: string | null;
  respondedAt: string | null;
  followupDecision: string | null;
  followupNote: string | null;
  followupDecidedAt: string | null;
  rowVersion: string;
  comments: unknown[];
  linkExpiresAt: string | null;
  linkEmailSent?: boolean | null;
};

const base64File = async (file: File) => {
  const bytes = new Uint8Array(await file.arrayBuffer());
  let binary = "";
  for (let index = 0; index < bytes.length; index += 0x8000)
    binary += String.fromCharCode(...bytes.subarray(index, index + 0x8000));
  return btoa(binary);
};

export const encodeQuotationFile = async (file: File): Promise<QuotationFile> => ({
  fileName: file.name,
  base64: await base64File(file),
});

export const quotationApi = {
  list: () => internalApi<QuotationDocument[]>("/quotations"),
  searchCustomers: (search = "") =>
    internalApi<QuotationCustomer[]>(`/quotations/customers?search=${encodeURIComponent(search)}`),
  create: (customerId: string | null, title: string, workbook: QuotationFile) =>
    internalApi<QuotationDocument>("/quotations", "POST", {
      customerId,
      title,
      fileName: workbook.fileName,
      base64: workbook.base64,
    }),
  customer: (id: string) =>
    internalApi<QuotationCustomer[]>(`/quotations/customers?id=${id}`).then((rows) => rows[0] ?? null),
  duplicate: (id: string) => internalApi<QuotationDocument>(`/quotations/${id}/duplicate`, "POST"),
  assignCustomer: (id: string, customerId: string | null) =>
    internalApi<QuotationDocument>(`/quotations/${id}/customer`, "PUT", { customerId }),
  deleteDraft: (id: string) => internalApi<void>(`/quotations/${id}`, "DELETE"),
  file: (id: string) => internalApi<QuotationFile>(`/quotations/${id}/file`),
  save: (id: string, fileName: string, base64: string) =>
    internalApi<QuotationDocument>(`/quotations/${id}/file`, "PUT", { fileName, base64 }),
  send: (id: string, message: string, linkExpiresAt: string) =>
    internalApi<QuotationReview>(`/quotations/${id}/send`, "POST", {
      message,
      linkExpiresAt,
      contentConfirmed: true,
    }),
  resend: (review: QuotationReview, linkExpiresAt: string) =>
    internalApi<QuotationReview>(`/contract-reviews/${review.id}/resend-link`, "POST", {
      rowVersion: review.rowVersion,
      linkExpiresAt,
    }),
  reviews: (id: string) => internalApi<QuotationReview[]>(`/quotations/${id}/reviews`),
};
