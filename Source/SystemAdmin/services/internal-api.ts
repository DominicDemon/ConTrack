import { requiredPartyFields } from "../../Shared/draft-validation";
import type { DocumentRule } from "../../Shared/document-rules";
import { draftTotals } from "../../Shared/draft-money";
export type InternalUser = {
  id: string;
  name: string;
  username: string;
  permissions: string[];
  canManageAll: boolean;
  canManageLegal: boolean;
  canWrite: boolean;
  canCheck: boolean;
  canApprove: boolean;
  canManageTemplates: boolean;
  canManageEmployees: boolean;
  mustChangePassword: boolean;
  department: string | null;
  isManager: boolean;
};
export type EmployeeAdminRow = {
  id: string;
  code: string;
  username: string;
  name: string;
  email: string | null;
  phone: string | null;
  status: "ACTIVE" | "LOCKED" | string;
  mustChangePassword: boolean;
  lastLoginAt: string | null;
  departmentId: string | null;
  isManager: boolean;
};
/** staffPermissions is null when the department has a manager only (Ban Giám Đốc). */
export type DepartmentOption = {
  id: string;
  code: string;
  name: string;
  staffPermissions: string[] | null;
  managerPermissions: string[];
  managerId: string | null;
  managerName: string | null;
};
export type TemporaryPasswordResult = { employee: EmployeeAdminRow; temporaryPassword: string };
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
  printFormat?: ContractFormat | null;
  id: string;
  name: string;
  revision: string;
  isDemo: boolean;
  isImported?: boolean;
  documentType?: number;
  rule?: DocumentRule | null;
  wordStorageKey?: string | null;
  wordSha256?: string | null;
  manualWordContent?: boolean;
  fields: DraftField[];
  terms: DraftTerm[];
  /** The contract template a child template (appendix, handover record…) belongs to. */ parentTemplateId?:
    string | null;
};
/** Document types of a template and of a document made from it (CONTRACT_TEMPLATE / CONTRACT_DOCUMENT document_type). */
export const DOCUMENT_TYPES = ["Hợp đồng", "Phụ lục", "Biên bản bàn giao", "Biên lai", "Đề nghị thanh toán"] as const;
/** A document type from the Loại văn bản page (DOCUMENT_CATEGORY) and its sending rule. locked: the contract type, never changed. */
export type DocumentCategory = {
  id: number;
  name: string;
  active: boolean;
  builtin: boolean;
  locked: boolean;
  templateCount: number;
  rule: DocumentRule;
  numberCode: string | null;
};
let categoryNames = new Map<number, string>(DOCUMENT_TYPES.map((name, index) => [index + 1, name]));
/** Name of a document type; the built-in names until loadDocumentCategories has read the list. */
export const documentTypeLabel = (type: number | undefined) => categoryNames.get(type ?? 1) ?? "Văn bản";
let categoriesRequest: Promise<DocumentCategory[]> | null = null;
/** Read once per page load (force after a change on the Loại văn bản page); also refreshes documentTypeLabel. */
export function loadDocumentCategories(force = false) {
  if (!categoriesRequest || force)
    categoriesRequest = internalApi<DocumentCategory[]>("/document-categories")
      .then((list) => {
        categoryNames = new Map(list.map((c) => [c.id, c.name]));
        return list;
      })
      .catch((error) => {
        categoriesRequest = null;
        throw error;
      });
  return categoriesRequest;
}
/** One row of the template library (Tạo mẫu văn bản): every type, hidden ones included. */
export type TemplateSummary = {
  id: string;
  name: string;
  documentType: number;
  parentTemplateId: string | null;
  parentName: string | null;
  active: boolean;
  word: boolean;
  childCount: number;
  documentCount: number;
  createdAt: string;
  updatedAt: string | null;
  fields?: { key: string; label: string; required: boolean }[];
};
export type RelatedDocument = {
  id: string;
  code: string | null;
  name: string;
  documentType: number;
  status: number;
  templateId: string;
  createdAt: string;
};
/** A contract and its attached documents: its parent (for a child), its children, and the child templates it can make them from. */
export type DraftRelations = {
  parent: RelatedDocument | null;
  children: RelatedDocument[];
  childTemplates: { id: string; name: string; documentType: number }[];
};
/** A template a signed contract's dependent document can start from; suggested = a child template of the contract's own template. */
export type DependentTemplateOption = {
  id: string;
  name: string;
  documentType: number;
  typeName: string;
  suggested: boolean;
};
/** GET /contract-drafts/{id}/dependent-templates: the templates and the contract's values (PARENT_*) the document prints. */
export type DependentSource = { templates: DependentTemplateOption[]; parentValues: Record<string, string> };
export type CustomerOption = {
  id: string;
  name: string;
  phone: string;
  fields: Record<string, string>;
  businessId?: string | null;
};
export type CustomerPartyType = "PERSON" | "BUSINESS" | "GROUP";
/** name, phone, email: the account, i.e. the contact person (Người liên hệ) of a business or a group. company…companyEmail: its first company, the one a contract names. */
export type CustomerInput = {
  name: string;
  phone: string;
  email: string;
  company: string;
  taxCode: string;
  address: string;
  partyType?: CustomerPartyType;
  groupName?: string;
  contactTitle?: string;
  representative?: string;
  companyPhone?: string;
  companyEmail?: string;
  representativeTitle?: string;
  fax?: string;
  bankAccountNumber?: string;
  bankName?: string;
};
export type ProductOption = { id: string; name: string; price: number; unit: string | null };
export type EmployeeOption = { id: string; name: string };
export type DraftItem = {
  productId: string | null;
  name: string;
  unit?: string;
  /** Own VAT rate; empty uses the contract rate. */ vatPercent?: number | null;
  /** Not taxed: VAT "/" (its rate is kept at 0). */ vatExempt?: boolean | null;
  quantity: number;
  unitPrice: number;
  discountPercent: number;
  discountAmount: number;
};
export type DraftTotals = { subtotal: number; discount: number; vat: number; total: number };
export type BusinessOption = {
  id: string;
  name: string;
  taxCode: string;
  address: string;
  representative: string;
  phone?: string;
  email?: string;
  representativeTitle?: string;
  fax?: string;
  bankAccountNumber?: string;
  bankName?: string;
};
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
  /** A document that follows a signed contract: that contract's values it prints (PARENT_*, MILESTONE_*); set by the server. */ parentValues?: Record<
    string,
    string
  > | null;
  /** A Word draft: false = its text has no items table, so no item is required. */ wordItemsTable?: boolean | null;
  officeOrigin?: boolean;
  /** A renewal the Sếp made: the Sếp sends and signs it, no Hành chính step. */ directorOrigin?: boolean;
  parentMilestoneKey?: string | null;
  parentMilestoneRequired?: boolean | null;
  numberingBusinessId?: string | null;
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
export type DraftIssue = { code: string; path: string; message: string };
export type CarriedDraftComment = {
  id: string;
  termKey: string | null;
  content: string;
  sourceCommentId: string | null;
  sourceVersionId: string | null;
  resolved: boolean;
};
export type DraftRecord = {
  /** A person's contract signed by OTP: its stamped copy, "PendingReview" or "Accepted"; null = not filed. */ stampedCopyStatus?:
    string | null;
  renewalSourceId?: string | null;
  renewalSourceCode?: string | null;
  paperEvidencePending?: boolean;
  /** Paper copies to print, and those the customer returns; null = not tracked. */ printedCopies?: number | null;
  expectedReturnCopies?: number | null;
  issues?: DraftIssue[];
  carriedComments?: CarriedDraftComment[];
  id: string;
  code: string;
  employeeId: string;
  employeeName: string;
  rowVersion: string;
  versionRowVersion: string;
  updatedAt: string;
  content: DraftContent;
  status: number;
  versionNo: string;
  locked: boolean;
  canEdit: boolean;
  customerName: string;
  customerPhoneMasked: string;
  latestReviewStatus: string | null;
  sendBlockedReason: string | null;
  /** False for a prospect: no portal login yet, reads and signs through the emailed link. */ customerHasAccount?: boolean;
};
export type DraftSummary = {
  id: string;
  code: string;
  name: string;
  customerName: string;
  employeeId: string;
  employeeName: string;
  updatedAt: string;
  missingCount: number;
  status: number;
  latestReviewStatus: string | null;
  templateId: string;
  documentType: number;
};
export type SigningMonitorEntry = {
  id: string;
  code: string;
  name: string;
  customerName: string;
  employeeId: string;
  employeeName: string;
  updatedAt: string;
  status: number;
  versionNo: string;
  signatureCount: number;
  signedCount: number;
  companySigned: boolean;
  customerSigned: boolean;
  latestReviewStatus: string | null;
  lastSignedAt: string | null;
  paper?: boolean;
};
export type SigningTimelineEvent = {
  at: string;
  category: string;
  title: string;
  detail: string | null;
  state: string;
};
export type SigningSignerProgress = {
  id: string;
  versionNo: string;
  party: string;
  role: string;
  name: string;
  title: string | null;
  email: string | null;
  status: number;
  signedAt: string | null;
  documentHash: string | null;
  rejectReason: string | null;
};
export type SigningArtifactInfo = {
  fileName: string;
  contentType: string;
  size: string;
  sha256: string;
  role: number;
  primary: boolean;
  addedAt: string;
};
export type SigningMonitorDetail = {
  id: string;
  code: string;
  name: string;
  customerName: string;
  employeeName: string;
  createdAt: string;
  updatedAt: string;
  status: number;
  versionNo: string;
  versionLocked: boolean;
  snapshotHash: string | null;
  timeline: SigningTimelineEvent[];
  signers: SigningSignerProgress[];
  artifacts: SigningArtifactInfo[];
};
export class InternalApiError extends Error {
  constructor(
    public status: number,
    message: string,
    public issues: DraftIssue[] = [],
  ) {
    super(message);
  }
}
let csrfToken: string | undefined;
type ApiErrorBody = { message?: string; code?: string };
function readApiError(body: string, fallback: string): ApiErrorBody {
  if (!body.trim()) return { message: fallback };
  try {
    const value: unknown = JSON.parse(body);
    if (typeof value === "object" && value !== null && "message" in value && typeof value.message === "string")
      return {
        message: value.message,
        ...("code" in value && typeof value.code === "string" ? { code: value.code } : {}),
      };
  } catch {
    /* The caller reports a safe fallback for non-JSON error bodies. */
  }
  return { message: fallback };
}
async function refreshCsrfToken(): Promise<void> {
  const response = await fetch("/api/internal/auth/csrf", { credentials: "same-origin", cache: "no-store" });
  const body = await response.text();
  if (!response.ok) {
    const error = readApiError(body, "Không thể khởi tạo phiên bảo vệ. Vui lòng tải lại trang.");
    if (response.status === 400) csrfToken = undefined;
    throw new InternalApiError(
      response.status,
      error.message ?? "Không thể khởi tạo phiên bảo vệ. Vui lòng tải lại trang.",
    );
  }
  let parsed: unknown = null;
  try {
    parsed = body ? JSON.parse(body) : null;
  } catch {
    throw new InternalApiError(response.status, "Máy chủ trả mã bảo vệ không hợp lệ. Vui lòng tải lại trang.");
  }
  if (
    typeof parsed !== "object" ||
    parsed === null ||
    !("token" in parsed) ||
    typeof parsed.token !== "string" ||
    !parsed.token
  )
    throw new InternalApiError(response.status, "Máy chủ không trả mã bảo vệ hợp lệ. Vui lòng tải lại trang.");
  csrfToken = parsed.token;
}
export async function internalApi<T>(path: string, method = "GET", body?: unknown): Promise<T> {
  const normalizedMethod = method.toUpperCase();
  if (normalizedMethod !== "GET" && !csrfToken) await refreshCsrfToken();
  const send = () =>
    fetch(`/api/internal${path}`, {
      method: normalizedMethod,
      credentials: "same-origin",
      cache: "no-store",
      headers: { "Content-Type": "application/json", ...(csrfToken ? { "X-CSRF-TOKEN": csrfToken } : {}) },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  let response = await send();
  let responseBody = response.status === 204 ? "" : await response.text();
  const optionalApprovalState = normalizedMethod === "GET" && /^\/contract-drafts\/\d+\/internal-approval$/.test(path);
  const error = response.ok
    ? null
    : readApiError(
        responseBody,
        response.status === 429
          ? "Bạn thao tác quá nhanh. Vui lòng thử lại sau một phút."
          : `Không thể xử lý yêu cầu ${normalizedMethod} ${path} (HTTP ${response.status}).`,
      );
  if (normalizedMethod !== "GET" && response.status === 400 && error?.message?.includes("Phiên bảo vệ đã hết hạn")) {
    csrfToken = undefined;
    await refreshCsrfToken();
    response = await send();
    responseBody = response.status === 204 ? "" : await response.text();
  }
  if (!response.ok) {
    const finalError =
      error && response.status === 400
        ? readApiError(responseBody, error.message ?? "Yêu cầu không hợp lệ.")
        : readApiError(
            responseBody,
            response.status === 429
              ? "Bạn thao tác quá nhanh. Vui lòng thử lại sau một phút."
              : `Không thể xử lý yêu cầu ${normalizedMethod} ${path} (HTTP ${response.status}).`,
          );
    if (response.status === 400) csrfToken = undefined;
    throw new InternalApiError(response.status, finalError.message ?? "Không thể xử lý yêu cầu.");
  }
  if (optionalApprovalState && (response.status === 204 || !responseBody.trim())) return null as T;
  if (response.status === 204) return undefined as T;
  if (!responseBody.trim())
    throw new InternalApiError(
      response.status,
      `Máy chủ trả về nội dung rỗng cho ${normalizedMethod} ${path}; kết quả chưa được xác nhận.`,
    );
  try {
    return JSON.parse(responseBody) as T;
  } catch {
    throw new InternalApiError(response.status, `Máy chủ trả dữ liệu không hợp lệ cho ${normalizedMethod} ${path}.`);
  }
}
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
export const estimateTotals = (content: DraftContent): DraftTotals => draftTotals(content);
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
export type ReviewSummary = {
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
  comments: ReviewComment[];
  linkExpiresAt: string | null;
  linkEmailSent?: boolean | null;
};
export type DraftVersionHistoryItem = {
  id: string;
  versionNo: string;
  changeNote: string | null;
  createdAt: string;
  isCurrent: boolean;
  locked: boolean;
  snapshotHash: string | null;
};
export type InternalApprovalState = {
  id: string;
  status: number;
  submittedAt: string;
  workflowName: string;
  comment: string | null;
  signingStarted: boolean;
};
export type CompanySigningQueueItem = {
  signatureId: string;
  documentId: string;
  versionId: string;
  code: string;
  contractName: string;
  customerName: string;
  signerName: string;
  createdAt: string;
};
/** Contract party filter: a person signs electronically, a business signs and stamps the printed contract. */
export const partyTypeLabel: Record<string, string> = {
  PERSON: "Khách cá nhân (ký điện tử)",
  BUSINESS: "Khách doanh nghiệp (ký giấy, đóng dấu)",
};
export const documentStatusLabel: Record<number, string> = {
  0: "Nháp",
  1: "Đang thương lượng",
  2: "Chờ kiểm tra",
  3: "Chờ ký",
  4: "Đã ký",
  5: "Hoàn tất",
  6: "Đã đóng",
  7: "Khách từ chối",
};
export const reviewStatusLabel: Record<string, string> = {
  SENT: "Đã gửi, khách chưa mở",
  VIEWED: "Khách đã xem",
  APPROVED: "Khách đồng ý",
  CHANGES_REQUESTED: "Khách yêu cầu sửa",
  REJECTED: "Khách từ chối",
  REVOKED: "Đã thu hồi",
  SUPERSEDED: "Đã thay bằng bản mới",
};

/**
 * The draft as the server takes it: only the fields its template has. The page keeps more (the customer's position, fax, bank…)
 * to fill the Word text, but the server refuses any other key ("Trường nhập không thuộc mẫu"). Every request that sends the
 * draft goes through this, so a preview and the save that checks it see the same values.
 */
export function contentForServer(content: DraftContent): DraftContent {
  const fields = content.templateSnapshot?.fields;
  return fields
    ? {
        ...content,
        fields: Object.fromEntries(Object.entries(content.fields).filter(([key]) => fields.some((f) => f.key === key))),
      }
    : content;
}
// Older uploaded templates did not declare the company fields.
export function completePartyFields(template: TemplateDefinition): TemplateDefinition {
  return {
    ...template,
    fields: [...template.fields, ...requiredPartyFields.filter((f) => !template.fields.some((x) => x.key === f.key))],
  };
}
export type CustomerRow = {
  id: string;
  name: string;
  phone: string;
  email: string | null;
  address: string | null;
  taxIdentifier: string | null;
  active: boolean;
  businessCount: number;
  createdAt: string;
  lastLoginAt: string | null;
  ownerId: string | null;
  ownerName: string | null;
  partyType?: CustomerPartyType | null;
  groupName?: string | null;
  contactTitle?: string | null;
  holder?: PersonHolder | null;
};
/** Who a person customer's contracts name as Bên A, apart from the account (the contact person). Empty = the account itself. */
export type PersonHolder = {
  name: string | null;
  phone: string | null;
  email: string | null;
  bankAccountNumber: string | null;
  bankName: string | null;
};
export type CustomerOwnerOption = { id: string; name: string };
export type ProductRow = {
  id: string;
  code: string | null;
  name: string;
  unit: string | null;
  categoryId: number | null;
  categoryName: string | null;
  price: number | null;
  description: string | null;
};
export type CategoryOption = { id: number; name: string };
export type ServiceRow = {
  id: string;
  name: string;
  unit: string | null;
  price: number | null;
  typeName: string | null;
  active: boolean;
};
export type DepartmentRow = {
  id: string;
  code: string;
  name: string;
  description: string | null;
  status: string;
  managerName: string | null;
  memberCount: number;
  staffRoleName: string | null;
  managerRoleName: string;
};

export type CustomerLookupResult = { customer: CustomerOption; businessId: string | null; businessName: string | null };

/** The company's contract print format (Thiết lập tham số hợp đồng); sizes in points, margins in millimetres. */
export type ContractFormat = {
  fontFamily: string;
  titleFontSize: number;
  headingFontSize: number;
  bodyFontSize: number;
  marginTopMm: number;
  marginBottomMm: number;
  marginLeftMm: number;
  marginRightMm: number;
  lineSpacing: number;
  paragraphSpacingPt?: number;
  letterSpacingPt?: number;
  indentMm?: number;
  titleUppercase: boolean;
  showNationalMotto: boolean;
  wordOverrides?: string[];
};
export function loadContractFormat(id: string) {
  return internalApi<{ name: string; word: boolean; format: ContractFormat; fonts: string[] }>(
    `/contract-templates/${id}/format`,
  );
}
