import type { ServerPage } from "@/components/internal/server-list";
/**
 * API contract between the web app and the API for paper-signing evidence, as
 * Master_Database_HuongDan describes it: F18 (upload the scan of the signed paper for the agreed
 * version, then check it), F19 (replace it) and F29 (audit and notifications). OCR reads keywords
 * from each file in the background, to compare the paper with the contract and to search by.
 *
 * Every status travels as text. The API maps it to the numeric codes in the master database
 * once the team settles them, so nothing here depends on those numbers.
 */

export type ScanKeywordType = "ContractCode" | "TaxCode" | "PhoneNumber" | "CustomerName" | "Email";

export type ScanKeywordSource = "Ocr" | "Manual";

export type ScanKeywordJobStatus = "Pending" | "Processing" | "Done" | "Failed";

export type ContractStatusKey =
  "Draft" | "Negotiating" | "PendingApproval" | "PendingSignature" | "Signed" | "Completed" | "Cancelled" | "Failed";

export type SignedEvidenceStatus = "PendingReview" | "Accepted" | "Rejected" | "Superseded";

export interface ScanKeyword {
  keywordId: string;
  type: ScanKeywordType;
  /** Contract codes upper case, tax codes and phone numbers digits only, names as on the paper. */
  value: string;
  /** First page the keyword was read on; null for a keyword added by hand. */
  page: number | null;
  source: ScanKeywordSource;
}

export interface ScanKeywordState {
  status: ScanKeywordJobStatus;
  pagesRead: number | null;
  pageCount: number | null;
  /** An error code only, never OCR text, e.g. "OcrEngineUnavailable". */
  lastErrorCode: string | null;
  completedAt: string | null;
  items: ScanKeyword[];
}

export interface PersonRef {
  employeeId: string;
  displayName: string;
  roleName: string | null;
}

/** GET /api/contract-documents */
export interface ContractListItem {
  documentId: string;
  documentCode: string | null;
  documentName: string;
  customerName: string;
  contractStatus: ContractStatusKey;
  totalAmount: number;
  versionNo: string | null;
  signedOnline: boolean;
  /** The newest paper evidence that is not replaced, if any. */
  paperEvidenceStatus: SignedEvidenceStatus | null;
  paperCopies: PaperCopies | null;
  /** BUSINESS signs on paper; PERSON signed by OTP and filed its printed copy with the red seal. */
  partyType: "BUSINESS" | "PERSON";
  /** Where it stands in paper signing: its copy to check, to send again, to send, or accepted. */
  step: "review" | "resend" | "upload" | "accepted" | "other";
}

/** Paper copies of a contract, totals so far; null on a contract = not tracked. Dates are yyyy-MM-dd. */
export interface PaperCopies {
  printed: number;
  expectedReturn: number;
  sent: number;
  sentDate: string | null;
  returned: number;
  returnedDate: string | null;
  /** Days after sentDate by which the copies are expected back (7 unless changed). */
  returnDays: number;
  /** Papers sent with the contract (invoice, power of attorney…). */
  items: PaperItem[] | null;
}

export interface PaperItem {
  name: string;
  sent: number;
  expectedReturn: number;
  returned: number;
}

/** A document attached to the contract (handover record, appendix…) with its own paper copies. */
export interface AttachedPaper {
  documentId: string;
  documentCode: string | null;
  documentName: string;
  contractStatus: string;
  paperCopies: PaperCopies | null;
}

export interface SignedVersion {
  versionId: string;
  versionNo: string;
  isLocked: boolean;
  /** yyyy-MM-dd once signed. */
  signDate: string | null;
}

export type ContentCheckResult = "Match" | "Mismatch" | "NotFound" | "Pending";

/** F18 step 1: what OCR read on the paper against the contract. */
export interface ContentCheck {
  /** ProviderPhone: Bên B's phone (PhoneNumber is Bên A's). */
  field: ScanKeywordType | "ProviderPhone";
  expected: string | null;
  found: string[];
  result: ContentCheckResult;
}

export interface EvidenceReview {
  result: "Accepted" | "Rejected";
  reviewerName: string;
  at: string;
  note: string | null;
}

export interface SignedEvidence {
  evidenceId: string;
  versionId: string;
  versionNo: string;
  status: SignedEvidenceStatus;
  /** The date on the paper, yyyy-MM-dd. */
  signDate: string;
  fileName: string;
  contentType: string;
  fileSizeBytes: string;
  pageCount: number | null;
  sha256: string;
  uploadedBy: PersonRef;
  uploadedAt: string;
  supersedesEvidenceId: string | null;
  supersedeReason: string | null;
  supersededAt: string | null;
  supersededByName: string | null;
  review: EvidenceReview | null;
  keywords: ScanKeywordState;
  contentChecks: ContentCheck[];
  /** OCR found a difference or could not read the paper: accepting needs a note. */
  needsNoteToAccept: boolean;
}

export type SignedEvidenceEventKind =
  "Uploaded" | "Accepted" | "Rejected" | "Superseded" | "KeywordAdded" | "KeywordRemoved";

export interface SignedEvidenceEvent {
  at: string;
  kind: SignedEvidenceEventKind;
  actorName: string | null;
  evidenceId: string;
  detail: string | null;
}

/** GET /api/contract-documents/{documentId}/signed-evidence */
export interface SignedEvidenceOverview {
  documentId: string;
  documentCode: string | null;
  documentName: string;
  contractStatus: ContractStatusKey;
  customerName: string;
  customerTaxCode: string | null;
  customerPhone: string | null;
  totalAmount: number;
  currentVersion: SignedVersion | null;
  signedOnline: boolean;
  canUpload: boolean;
  uploadBlockedReason: string | null;
  /** Newest first. */
  evidences: SignedEvidence[];
  /** Newest first. */
  history: SignedEvidenceEvent[];
  /** Paper-signing steps already done for the current version (kept on the server). */
  paperSteps?: PaperStep[];
  paperCopies: PaperCopies | null;
  /** Documents attached to this contract that the user may open. */
  attachments?: AttachedPaper[];
}

export type PaperStep = "TAX_CHECKED" | "PRINTED" | "SIGNED_ON_PAPER";

export interface UploadSignedEvidenceInput {
  file: File;
  versionId: string;
  /** The date on the paper, yyyy-MM-dd. */
  signDate: string;
}

export interface AcceptSignedEvidenceInput {
  partyASigned: boolean;
  partyBSigned: boolean;
  contentMatches: boolean;
  note: string | null;
}

export interface AddScanKeywordInput {
  type: ScanKeywordType;
  value: string;
}

export type ScanSearchType = ScanKeywordType | "All";

export type BrowseSource = "All" | "Online" | "Paper" | "Scan";
export type BrowseStatus = "All" | ContractStatusKey | "Expired" | "Linked" | "Unlinked";
export interface BrowseQuery extends ScanSearchQuery {
  source: BrowseSource;
  status: BrowseStatus;
  sort: "Newest" | "Oldest" | "Name";
  page: number;
  pageSize: number;
}
export interface BrowseResult {
  query: string;
  page: number;
  total: number;
  rows: Array<{
    expired: boolean;
    contract?: OnlineContractSearchResult | null;
    evidence?: ScanSearchResult | null;
    scan?: ScannedSearchResult | null;
  }>;
}

export interface ScanSearchQuery {
  q: string;
  type: ScanSearchType;
  /** yyyy-MM-dd, inclusive: upload date of scans, signing date of evidence. */
  from?: string;
  to?: string;
}

export interface ScanSearchMatch {
  type: ScanKeywordType;
  value: string;
  page: number | null;
  source: ScanKeywordSource;
}

export interface ScanSearchResult {
  documentId: string;
  documentCode: string | null;
  documentName: string;
  customerName: string;
  contractStatus: ContractStatusKey;
  evidenceId: string;
  evidenceStatus: SignedEvidenceStatus;
  signDate: string;
  matches: ScanSearchMatch[];
  /** Email addresses on the scan, offered as recipients when sending it. */
  emails: string[];
}

/** A scan of an old paper contract; contractId is set only when a contract was also made from it (optional). */
export interface ScannedSearchResult {
  jobId: string;
  fileId: string;
  fileName: string;
  uploadedAt: string;
  uploadedBy: string;
  contractId: string | null;
  contractCode: string | null;
  contractName: string | null;
  customerName: string | null;
  matches: ScanSearchMatch[];
  /** Email addresses on the scan, offered as recipients when sending it. */
  emails: string[];
}

/** Sending a scan by email: one email per address, sent in the background after the request answers. */
export interface ScanEmailInput {
  recipients: string[];
  note?: string;
}

export interface ScanEmailJob {
  jobId: string;
  done: boolean;
  recipients: { email: string; status: "Waiting" | "Sent" | "Failed"; reason: string | null }[];
}

/** What matched on a contract made online: a keyword type, or ContractName for its title. */
export interface OnlineContractMatch {
  type: ScanKeywordType | "ContractName";
  value: string;
  page: null;
  /** Contract: written in the contract itself; Customer: from the customer's record. */
  source: "Contract" | "Customer";
}

/** A contract drafted and signed in the system, found by its own data (no scan involved). */
export interface OnlineContractSearchResult {
  documentId: string;
  documentCode: string | null;
  documentName: string;
  customerName: string;
  contractStatus: ContractStatusKey;
  versionNo: string | null;
  updatedAt: string;
  matches: OnlineContractMatch[];
  /** False for a contract record without drafted content (e.g. made for a test): open its paper-signing page instead. */
  hasDraft: boolean;
}

export interface ScanSearchResponse {
  query: string;
  /** Paper-signing evidence of contracts in the system. */
  items: ScanSearchResult[];
  /** Scanned old paper contracts (Hợp đồng giấy scan). */
  scans: ScannedSearchResult[];
  /** Contracts made online. Missing from an older API. */
  contracts?: OnlineContractSearchResult[];
}

export interface DownloadedScanFile {
  blob: Blob;
  fileName: string;
}

export interface SignedEvidenceApi {
  /** One page; `counts` has how many contracts each filter of the queue holds. */
  listContracts(query: string): Promise<ServerPage<ContractListItem>>;
  getOverview(documentId: string): Promise<SignedEvidenceOverview>;
  /** Records a paper-signing step for the current version and answers with the fresh overview. */
  setPaperStep(documentId: string, step: PaperStep, done: boolean): Promise<SignedEvidenceOverview>;
  setPaperCopies(documentId: string, copies: PaperCopies): Promise<SignedEvidenceOverview>;
  upload(documentId: string, input: UploadSignedEvidenceInput): Promise<SignedEvidenceOverview>;
  accept(evidenceId: string, input: AcceptSignedEvidenceInput): Promise<SignedEvidenceOverview>;
  reject(evidenceId: string, reason: string): Promise<SignedEvidenceOverview>;
  supersede(evidenceId: string, file: File, reason: string): Promise<SignedEvidenceOverview>;
  /** fileKey: the employee's 12-character key, needed for an encrypted scan. */
  downloadFile(evidenceId: string, fileKey?: string, download?: boolean): Promise<DownloadedScanFile>;
  retryKeywords(evidenceId: string, fileKey?: string): Promise<ScanKeywordState>;
  addKeyword(evidenceId: string, input: AddScanKeywordInput): Promise<ScanKeyword>;
  removeKeyword(evidenceId: string, keywordId: string): Promise<void>;
  emailFile(evidenceId: string, input: ScanEmailInput, fileKey?: string): Promise<ScanEmailJob>;
  emailProgress(jobId: string): Promise<ScanEmailJob>;
  browse(query: BrowseQuery, signal?: AbortSignal): Promise<BrowseResult>;
  search(query: ScanSearchQuery): Promise<ScanSearchResponse>;
}
