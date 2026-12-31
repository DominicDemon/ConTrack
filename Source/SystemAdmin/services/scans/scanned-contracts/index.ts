import { scanApi } from "../http";
import type {
  AddScanKeywordInput,
  ScanEmailInput,
  ScanEmailJob,
  ScanKeyword,
  ScanKeywordJobStatus,
  ScanKeywordState,
} from "../signed-scans";

/** OCR_JOB.ocr_job_processing_status, as MasterDB-Optimize_v1 lists it. */
export type OcrJobStatus = "QUEUED" | "PROCESSING" | "SUCCESS" | "NEED_REVIEW" | "FAILED";

export interface ScannedJobSummary {
  jobId: string;
  fileId: string;
  fileName: string;
  fileSizeBytes: string;
  ocrStatus: ScanKeywordJobStatus;
  jobStatus: OcrJobStatus;
  contractId: string | null;
  contractCode: string | null;
  pageCount: number | null;
  /** The first contract code, tax code and party name OCR read, to recognise the scan without opening it. */
  foundContractCode: string | null;
  foundTaxCode: string | null;
  foundCustomerName: string | null;
  /** The name of another scan with exactly the same content, if any. */
  sameFileAs: string | null;
  /** How many other scans carry the same contract code. */
  sameContractCodeCount: number;
  labels?: ScanLabelTag[];
}

/** The colours SCAN_LABEL accepts. */
export const SCAN_LABEL_COLORS = ["slate", "blue", "green", "amber", "red", "violet", "teal", "pink"] as const;
export type ScanLabelColor = (typeof SCAN_LABEL_COLORS)[number];

/** A label as shown on a scan. */
export interface ScanLabelTag {
  labelId: string;
  name: string;
  color: ScanLabelColor;
}

/** A label shared by the company; fileCount counts the scans the employee may see. */
export interface ScanLabel extends ScanLabelTag {
  fileCount: number;
}

/** Which scans the list keeps. */
export type ScannedBatchFilter = "all" | "review" | "noContract" | "mine";

/** Counts over every scan the employee may see; they do not change with the filter. */
export interface ScannedBatchSummary {
  files: number;
  review: number;
  noContract: number;
  reading: number;
  mine: number;
}

export interface ScannedBatchList extends ScanPage<ScannedBatch> {
  summary: ScannedBatchSummary;
}

/** One page of a list; total counts every row the employee may see. */
export interface ScanPage<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

export interface ScannedBatch {
  batchId: string;
  status: "PENDING" | "PROCESSING" | "COMPLETED" | "FAILED";
  totalFiles: number;
  createdAt: string;
  uploadedBy: string;
  jobs: ScannedJobSummary[];
}

export interface CustomerOption {
  customerId: string;
  name: string;
  taxCode: string | null;
  phoneNumber: string | null;
}

export interface ContractTypeOption {
  contractTypeId: number;
  code: string;
  name: string;
}

export interface ScannedSuggestion {
  contractCode: string | null;
  taxCode: string | null;
  phoneNumber: string | null;
  customerName: string | null;
  matchedCustomers: CustomerOption[];
}

/** A CONTRACTS row with source_type SCANNED. Dates are yyyy-MM-dd. */
export interface ScannedContract {
  contractId: string;
  contractCode: string;
  contractName: string;
  customerId: string | null;
  customerName: string | null;
  contractTypeId: number | null;
  contractTypeName: string | null;
  status: string | null;
  approvalStatus: string | null;
  signedDate: string | null;
  effectiveDate: string | null;
  expirationDate: string | null;
  currency: string | null;
  contractValue: number | null;
  description: string | null;
  fileId: string | null;
  fileName: string | null;
  jobId: string | null;
  createdBy: string;
  createdAt: string;
}

export interface ScannedJobDetail {
  jobId: string;
  batchId: string;
  fileId: string;
  fileName: string;
  contentType: string;
  fileSizeBytes: string;
  sha256: string;
  uploadedBy: string;
  uploadedAt: string;
  jobStatus: OcrJobStatus;
  keywords: ScanKeywordState;
  suggestion: ScannedSuggestion;
  contract: ScannedContract | null;
}

export interface ConfirmScannedContractInput {
  contractCode: string;
  contractName: string;
  customerId: string;
  contractTypeId: number | null;
  signedDate: string;
  effectiveDate: string | null;
  expirationDate: string | null;
  contractValue: number | null;
  currency: string | null;
  description: string | null;
}

/** The API reads the employee's 12-character key from this header (never the URL). */
const keyHeader = (fileKey?: string) => (fileKey ? { "X-File-Key": fileKey } : undefined);

/** Old paper contracts brought in by scanning (ScanEndpoints). */
export const scannedContractsApi = {
  async uploadBatch(files: File[]): Promise<ScannedBatch> {
    const form = new FormData();
    files.forEach((file) => form.append("files", file, file.name));
    const { data } = await scanApi.post<ScannedBatch>("/scanned-contracts/batches", form);
    return data;
  },

  /** With a filter or a file name, only batches holding a matching scan are listed, each with just those scans. */
  async listBatches(
    page = 1,
    pageSize = 10,
    filter: ScannedBatchFilter = "all",
    q = "",
    labelId: string | null = null,
  ): Promise<ScannedBatchList> {
    const { data } = await scanApi.get<ScannedBatchList>("/scanned-contracts/batches", {
      params: { page, pageSize, filter, q: q.trim() || undefined, labelId: labelId ?? undefined },
    });
    return data;
  },

  async getJob(jobId: string): Promise<ScannedJobDetail> {
    const { data } = await scanApi.get<ScannedJobDetail>(`/scanned-contracts/jobs/${jobId}`);
    return data;
  },

  /** Sends the scan as a PDF attachment; the server opens it with the sender's key, like "View". */
  async emailJob(jobId: string, input: ScanEmailInput, fileKey?: string): Promise<ScanEmailJob> {
    const { data } = await scanApi.post<ScanEmailJob>(`/scanned-contracts/jobs/${jobId}/email`, input, {
      headers: keyHeader(fileKey),
    });
    return data;
  },

  async jobFile(jobId: string, fileKey?: string): Promise<Blob> {
    const { data } = await scanApi.get<Blob>(`/scanned-contracts/jobs/${jobId}/file`, {
      responseType: "blob",
      headers: keyHeader(fileKey),
    });
    return data;
  },

  async retry(jobId: string, fileKey?: string): Promise<ScannedJobDetail> {
    const { data } = await scanApi.post<ScannedJobDetail>(`/scanned-contracts/jobs/${jobId}/retry`, undefined, {
      headers: keyHeader(fileKey),
    });
    return data;
  },

  /** A keyword OCR missed or read wrong; the scan is found by it at once. */
  async addKeyword(jobId: string, input: AddScanKeywordInput): Promise<ScanKeyword> {
    const { data } = await scanApi.post<ScanKeyword>(`/scanned-contracts/jobs/${jobId}/keywords`, input);
    return data;
  },

  async removeKeyword(jobId: string, keywordId: string): Promise<void> {
    await scanApi.delete(`/scanned-contracts/jobs/${jobId}/keywords/${keywordId}`);
  },

  async listLabels(): Promise<ScanLabel[]> {
    const { data } = await scanApi.get<ScanLabel[]>("/scanned-contracts/labels");
    return data;
  },

  async createLabel(name: string, color: ScanLabelColor): Promise<ScanLabel> {
    const { data } = await scanApi.post<ScanLabel>("/scanned-contracts/labels", { name, color });
    return data;
  },

  /** Checkers only (contract.scanned.confirm): the change shows on every scan carrying the label. */
  async updateLabel(labelId: string, name: string, color: ScanLabelColor): Promise<ScanLabel> {
    const { data } = await scanApi.put<ScanLabel>(`/scanned-contracts/labels/${labelId}`, { name, color });
    return data;
  },

  /** Checkers only: takes the label off every scan; the scans stay. */
  async deleteLabel(labelId: string): Promise<void> {
    await scanApi.delete(`/scanned-contracts/labels/${labelId}`);
  },

  /** Puts exactly these labels on the scan. */
  async setJobLabels(jobId: string, labelIds: string[]): Promise<ScanLabelTag[]> {
    const { data } = await scanApi.put<ScanLabelTag[]>(`/scanned-contracts/jobs/${jobId}/labels`, { labelIds });
    return data;
  },

  /** A scan uploaded by mistake; refused while OCR reads it or once a contract was made from it. */
  async deleteJob(jobId: string): Promise<void> {
    await scanApi.delete(`/scanned-contracts/jobs/${jobId}`);
  },

  async confirm(jobId: string, input: ConfirmScannedContractInput): Promise<ScannedJobDetail> {
    const { data } = await scanApi.post<ScannedJobDetail>(`/scanned-contracts/jobs/${jobId}/confirm`, input);
    return data;
  },

  async listContracts(
    page = 1,
    pageSize = 20,
    query: { search?: string; sort?: string; desc?: boolean } = {},
  ): Promise<ScanPage<ScannedContract>> {
    const { data } = await scanApi.get<ScanPage<ScannedContract>>("/scanned-contracts", {
      params: { page, pageSize, ...query },
    });
    return data;
  },

  async contractFile(contractId: string, fileKey?: string): Promise<Blob> {
    const { data } = await scanApi.get<Blob>(`/scanned-contracts/${contractId}/file`, {
      responseType: "blob",
      headers: keyHeader(fileKey),
    });
    return data;
  },

  async findCustomers(q: string): Promise<CustomerOption[]> {
    const { data } = await scanApi.get<CustomerOption[]>("/scanned-contracts/customers", { params: { q } });
    return data;
  },

  async contractTypes(): Promise<ContractTypeOption[]> {
    const { data } = await scanApi.get<ContractTypeOption[]>("/scanned-contracts/contract-types");
    return data;
  },
};

export const OCR_JOB_STATUS_LABELS: Record<
  OcrJobStatus,
  { label: string; tone: "info" | "success" | "pending" | "danger" }
> = {
  QUEUED: { label: "Chờ đọc", tone: "info" },
  PROCESSING: { label: "Đang đọc", tone: "info" },
  SUCCESS: { label: "Đọc xong", tone: "success" },
  NEED_REVIEW: { label: "Cần kiểm tra kỹ", tone: "pending" },
  FAILED: { label: "Không đọc được", tone: "danger" },
};
