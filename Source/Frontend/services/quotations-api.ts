import axiosClient, { publicAxiosClient } from "@/lib/axios-interceptor";

export interface QuotationItemResponse {
  id: number;
  productId: number | null;
  serviceId: number | null;
  name: string;
  productCode: string | null;
  sectionKey: string | null;
  groupName: string | null;
  description: string | null;
  quantity: number;
  unit: string | null;
  unitPrice: number;
  discountAmount: number;
  taxRate: number;
  lineTotal: number;
  columnValues: Record<string, string>;
  productName: string;
  amount: number;
}

export interface QuotationWorkflowResponse {
  id: number;
  number: string;
  customerId: number;
  customerName: string | null;
  versionId: number;
  versionNumber: number;
  title: string;
  description: string | null;
  issueDate: string;
  expirationDate: string;
  currencyCode: string;
  subtotal: number;
  discountAmount: number;
  taxAmount: number;
  grandTotal: number;
  status: string;
  termsAndConditions: string | null;
  columns: Array<{ key: string; label: string }>;
  sections: Array<{ key: string; title: string; columns: Array<{ key: string; label: string }> }>;
  internalNotes: string | null;
  createdAtUtc: string;
  sentAtUtc: string | null;
  viewedAtUtc: string | null;
  customerResponse: string | null;
  customerResponseReason: string | null;
  respondedAtUtc: string | null;
  emailDeliveryStatus: string | null;
  emailDeliveryError: string | null;
  accessLinkActive: boolean;
  relatedContractId?: string | null;
  items: QuotationItemResponse[];
}

export interface QuotationResponseDto extends QuotationWorkflowResponse {
  quotationId: number;
  quotationNo: string;
  quotationDate: string;
  totalAmount: number;
  quatationStatus: string;
}

export interface SaveQuotationRequest {
  customerId: number;
  title: string;
  description?: string;
  currencyCode: string;
  expirationDate: string;
  termsAndConditions?: string;
  internalNotes?: string;
  discountRate: number;
  columns: Array<{ key: string; label: string }>;
  sections?: Array<{ key: string; title: string; columns: Array<{ key: string; label: string }> }>;
  items: Array<{
    productId: number | null;
    serviceId: number | null;
    name: string;
    productCode?: string;
    sectionKey?: string;
    groupName?: string;
    description?: string;
    quantity: number;
    unit?: string;
    unitPrice: number;
    taxRate: number;
    columnValues?: Record<string, string>;
  }>;
}

export interface PublicQuotation {
  number: string;
  customerName: string | null;
  title: string;
  description: string | null;
  issueDate: string;
  expirationDate: string;
  currencyCode: string;
  subtotal: number;
  discountAmount: number;
  taxAmount: number;
  grandTotal: number;
  status: string;
  termsAndConditions: string | null;
  columns: Array<{ key: string; label: string }>;
  sections?: Array<{ key: string; title: string; columns: Array<{ key: string; label: string }> }>;
  items: QuotationItemResponse[];
}

const BASE_URL = "/api/quotations";
const portalOrigin = () => typeof window === "undefined" ? undefined : window.location.origin;

function toListItem(value: QuotationWorkflowResponse): QuotationResponseDto {
  return {
    ...value,
    items: value.items.map((item) => ({ ...item, productName: item.name, amount: item.lineTotal })),
    quotationId: value.id,
    quotationNo: value.number,
    quotationDate: value.issueDate,
    totalAmount: value.grandTotal,
    quatationStatus: value.status,
  };
}

export const quotationApi = {
  getAll: async () => {
    const values = await axiosClient.get<unknown, QuotationWorkflowResponse[]>(BASE_URL);
    return values.map(toListItem);
  },
  getById: async (id: number) => toListItem(await axiosClient.get<unknown, QuotationWorkflowResponse>(`${BASE_URL}/${id}`)),
  getVersions: async (id: number) => (await axiosClient.get<unknown, QuotationWorkflowResponse[]>(`${BASE_URL}/${id}/versions`)).map(toListItem),
  create: async (data: SaveQuotationRequest) => toListItem(await axiosClient.post<unknown, QuotationWorkflowResponse>(BASE_URL, data)),
  update: async (id: number, data: SaveQuotationRequest) => toListItem(await axiosClient.put<unknown, QuotationWorkflowResponse>(`${BASE_URL}/${id}`, data)),
  duplicate: async (id: number) => toListItem(await axiosClient.post<unknown, QuotationWorkflowResponse>(`${BASE_URL}/${id}/duplicate`)),
  createVersion: async (id: number) => toListItem(await axiosClient.post<unknown, QuotationWorkflowResponse>(`${BASE_URL}/${id}/versions`)),
  share: (id: number) => axiosClient.post<unknown, { accessUrl: string; expiresAtUtc: string; deliveryStatus: string; deliveryError: string | null }>(`${BASE_URL}/${id}/send`, { expiresInDays: 14 }),
  retrySend: (id: number) => axiosClient.post<unknown, { accessUrl: string; expiresAtUtc: string; deliveryStatus: string; deliveryError: string | null }>(`${BASE_URL}/${id}/send/retry`),
  revoke: (id: number) => axiosClient.post<unknown, void>(`${BASE_URL}/${id}/revoke`),
  delete: (id: number) => axiosClient.delete<unknown, void>(`${BASE_URL}/${id}`),
  exportDocx: (id: number) => axiosClient.get(`${BASE_URL}/${id}/export/docx`, { responseType: "blob" }),
  exportXlsx: (id: number) => axiosClient.get(`${BASE_URL}/${id}/export/xlsx`, { responseType: "blob" }),
  getPublic: (token: string) => publicAxiosClient.get<unknown, PublicQuotation>(
    `/api/public/quotations/${encodeURIComponent(token)}`, { baseURL: portalOrigin() }),
  respond: (token: string, response: "Accepted" | "Rejected", reason?: string) => publicAxiosClient.post(
    `/api/public/quotations/${encodeURIComponent(token)}/response`, { response, reason }, { baseURL: portalOrigin() }),
};
