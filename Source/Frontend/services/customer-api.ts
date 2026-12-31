import type { DraftContent } from "@/services/internal-api";
export type CustomerSession = { id: string; name: string; mustChangePassword: boolean; linkReviewId?: string | null };
export type ReviewLinkStatus = { verified: boolean; reviewId: string | null; expiresAt: string };
export type CustomerSigningOtpResult = {
  challengeId: string;
  expiresAt: string;
  deliveryChannel: string;
  developmentOtp: string | null;
};
export type CustomerReviewSummary = {
  id: string;
  contractName: string;
  versionNo: string;
  status: string;
  sentAt: string;
  respondedAt: string | null;
  firstViewedAt?: string | null;
  isSigned: boolean;
  parentName?: string | null;
  documentType?: number;
  documentTypeName?: string | null;
};
export type ReviewComment = {
  id: string;
  termKey: string | null;
  termTitle: string | null;
  parentId: string | null;
  content: string;
  authorName: string;
  fromCustomer: boolean;
  resolved: boolean;
  createdAt: string;
  section?: string | null;
  carried?: boolean;
};
export type CustomerReviewDetail = {
  id: string;
  contractName: string;
  versionNo: string;
  status: string;
  sentAt: string;
  message: string | null;
  customerNote: string | null;
  respondedAt: string | null;
  documentHash: string;
  rowVersion: string;
  content: DraftContent;
  comments: ReviewComment[];
  isSigned: boolean;
  related?: CustomerRelatedDocument[];
};
/** The contract a document belongs to (PARENT) or a document attached to it; reviewId is null until the company sends it. */
export type CustomerRelatedDocument = {
  relation: "PARENT" | "ATTACHMENT";
  name: string;
  documentType: number;
  reviewId: string | null;
  status: string | null;
  isSigned: boolean;
  documentTypeName?: string | null;
};
export const DOCUMENT_TYPE_LABELS = ["Hợp đồng", "Phụ lục", "Biên bản bàn giao", "Biên lai", "Đề nghị thanh toán"];
export const documentTypeLabel = (type: number | null | undefined) =>
  DOCUMENT_TYPE_LABELS[(type ?? 1) - 1] ?? "Văn bản";
export const customerStatusLabel: Record<string, string> = {
  SENT: "Chờ bạn xem",
  VIEWED: "Chờ bạn phản hồi",
  APPROVED: "Đã đồng ý · theo dõi ký",
  CHANGES_REQUESTED: "Bạn đã yêu cầu sửa",
  REJECTED: "Bạn đã từ chối",
  REVOKED: "Đã thu hồi",
  SUPERSEDED: "Đã có phiên bản mới",
};
export const isOpenReview = (status: string) => status === "SENT" || status === "VIEWED";
export class CustomerApiError extends Error {
  constructor(
    public status: number,
    message: string,
    public code?: string,
  ) {
    super(message);
  }
}
let csrfToken: string | undefined;
export async function customerApi<T>(path: string, method = "GET", body?: unknown): Promise<T> {
  if (method !== "GET" && !csrfToken) {
    const response = await fetch("/api/customer/auth/csrf", { credentials: "same-origin", cache: "no-store" });
    if (!response.ok) throw new CustomerApiError(response.status, "Không kết nối được hệ thống. Vui lòng thử lại.");
    csrfToken = (await response.json()).token;
  }
  const response = await fetch(`/api/customer${path}`, {
    method,
    credentials: "same-origin",
    cache: "no-store",
    headers: { "Content-Type": "application/json", ...(csrfToken ? { "X-CSRF-TOKEN": csrfToken } : {}) },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (!response.ok) {
    const error = await response.json().catch(() => null);
    if (response.status === 400) csrfToken = undefined;
    throw new CustomerApiError(
      response.status,
      error?.message ??
        (response.status === 429
          ? "Bạn thao tác quá nhanh. Vui lòng thử lại sau."
          : "Không thể xử lý yêu cầu. Vui lòng thử lại."),
      error?.code ?? undefined,
    );
  }
  return response.status === 204 ? (undefined as T) : response.json();
}
export async function customerApiForm<T>(path: string, form: FormData): Promise<T> {
  if (!csrfToken) {
    const tokenResponse = await fetch("/api/customer/auth/csrf", { credentials: "same-origin", cache: "no-store" });
    if (!tokenResponse.ok)
      throw new CustomerApiError(tokenResponse.status, "Không kết nối được hệ thống. Vui lòng thử lại.");
    csrfToken = (await tokenResponse.json()).token as string;
  }
  const token = csrfToken;
  const response = await fetch(`/api/customer${path}`, {
    method: "POST",
    credentials: "same-origin",
    cache: "no-store",
    headers: { "X-CSRF-TOKEN": token },
    body: form,
  });
  if (!response.ok) {
    const error = await response.json().catch(() => null);
    if (response.status === 400) csrfToken = undefined;
    if (response.status === 409 && error?.code === "scan_similar" && !form.has("confirmSimilar")) {
      if (!window.confirm(error.message + "\n\nBạn vẫn muốn lưu?"))
        throw new CustomerApiError(409, "Đã hủy lưu tài liệu tương tự.");
      form.set("confirmSimilar", "true");
      return customerApiForm<T>(path, form);
    }
    throw new CustomerApiError(
      response.status,
      error?.message ?? "Không thể tải bản scan lên. Vui lòng thử lại.",
      error?.code,
    );
  }
  return response.json();
}
export async function customerApiBlob(path: string, method = "GET", body?: unknown): Promise<Blob> {
  if (method !== "GET" && !csrfToken) {
    const response = await fetch("/api/customer/auth/csrf", { credentials: "same-origin", cache: "no-store" });
    if (!response.ok) throw new CustomerApiError(response.status, "Không kết nối được hệ thống. Vui lòng thử lại.");
    csrfToken = (await response.json()).token;
  }
  const response = await fetch(`/api/customer${path}`, {
    method,
    credentials: "same-origin",
    cache: "no-store",
    headers: {
      ...(body === undefined ? {} : { "Content-Type": "application/json" }),
      ...(csrfToken ? { "X-CSRF-TOKEN": csrfToken } : {}),
    },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (!response.ok) {
    const error = await response.json().catch(() => null);
    if (response.status === 400) csrfToken = undefined;
    throw new CustomerApiError(
      response.status,
      error?.message ?? "Không thể tải tài liệu. Vui lòng thử lại.",
      error?.code,
    );
  }
  return response.blob();
}
/** Sends the customer to the right page for auth errors; returns false when the error was handled that way. */
export function handleAuthError(error: unknown, replace: (url: string) => void): boolean {
  if (error instanceof CustomerApiError && error.status === 401) {
    replace("/portal/login");
    return false;
  }
  if (error instanceof CustomerApiError && error.code === "REVIEW_LINK_SESSION") {
    replace("/portal/login");
    return false;
  }
  if (error instanceof CustomerApiError && error.code === "PASSWORD_CHANGE_REQUIRED") {
    replace("/portal/change-password");
    return false;
  }
  return true;
}
