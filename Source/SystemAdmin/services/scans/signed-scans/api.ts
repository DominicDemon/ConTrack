import type { ServerPage } from "@/components/internal/server-list";
import { getScanErrorMessage, scanApi } from "../http";
import type {
  AcceptSignedEvidenceInput,
  AddScanKeywordInput,
  ContractListItem,
  DownloadedScanFile,
  ScanKeyword,
  ScanKeywordState,
  BrowseQuery,
  BrowseResult,
  ScanSearchQuery,
  ScanSearchResponse,
  SignedEvidenceApi,
  PaperCopies,
  PaperStep,
  SignedEvidenceOverview,
  UploadSignedEvidenceInput,
  ScanEmailInput,
  ScanEmailJob,
} from "./types";

const fileNameFromDisposition = (header: unknown): string | null => {
  if (typeof header !== "string") return null;
  const encoded = /filename\*=UTF-8''([^;]+)/i.exec(header);
  if (encoded) {
    try {
      return decodeURIComponent(encoded[1].trim());
    } catch {
      // Fall back to the plain file name below.
    }
  }
  const plain = /filename="?([^";]+)"?/i.exec(header);
  return plain ? plain[1].trim() : null;
};

/** The API reads the employee's 12-character key from this header (never the URL). */
const keyHeader = (fileKey?: string) => (fileKey ? { "X-File-Key": fileKey } : undefined);

/** Calls the internal API. */
export const httpSignedEvidenceApi: SignedEvidenceApi = {
  async listContracts(query: string) {
    try {
      const { data } = await scanApi.get<ServerPage<ContractListItem>>(`/contract-documents?${query}`);
      return data;
    } catch (error) {
      throw new Error(getScanErrorMessage(error, "Không tải được danh sách hợp đồng."));
    }
  },

  async getOverview(documentId: string) {
    const { data } = await scanApi.get<SignedEvidenceOverview>(`/contract-documents/${documentId}/signed-evidence`);
    return data;
  },

  async setPaperStep(documentId: string, step: PaperStep, done: boolean) {
    const { data } = await scanApi.post<SignedEvidenceOverview>(`/contract-documents/${documentId}/paper-steps`, {
      step,
      done,
    });
    return data;
  },

  async setPaperCopies(documentId: string, copies: PaperCopies) {
    const { data } = await scanApi.post<SignedEvidenceOverview>(
      `/contract-documents/${documentId}/paper-copies`,
      copies,
    );
    return data;
  },

  async upload(documentId: string, input: UploadSignedEvidenceInput) {
    const form = new FormData();
    form.append("file", input.file);
    form.append("versionId", String(input.versionId));
    form.append("signDate", input.signDate);
    const { data } = await scanApi.post<SignedEvidenceOverview>(
      `/contract-documents/${documentId}/signed-evidence`,
      form,
    );
    return data;
  },

  async accept(evidenceId: string, input: AcceptSignedEvidenceInput) {
    const { data } = await scanApi.post<SignedEvidenceOverview>(`/signed-evidence/${evidenceId}/accept`, input);
    return data;
  },

  async reject(evidenceId: string, reason: string) {
    const { data } = await scanApi.post<SignedEvidenceOverview>(`/signed-evidence/${evidenceId}/reject`, { reason });
    return data;
  },

  async supersede(evidenceId: string, file: File, reason: string) {
    const form = new FormData();
    form.append("file", file);
    form.append("reason", reason);
    const { data } = await scanApi.post<SignedEvidenceOverview>(`/signed-evidence/${evidenceId}/supersede`, form);
    return data;
  },

  async downloadFile(evidenceId: string, fileKey?: string, download?: boolean): Promise<DownloadedScanFile> {
    const response = await scanApi.get<Blob>(`/signed-evidence/${evidenceId}/file`, {
      params: download ? { download: true } : undefined,
      responseType: "blob",
      headers: keyHeader(fileKey),
    });
    return {
      blob: response.data,
      fileName: fileNameFromDisposition(response.headers["content-disposition"]) ?? `ban-ky-${evidenceId}.pdf`,
    };
  },

  async retryKeywords(evidenceId: string, fileKey?: string) {
    const { data } = await scanApi.post<ScanKeywordState>(`/signed-evidence/${evidenceId}/keywords/retry`, undefined, {
      headers: keyHeader(fileKey),
    });
    return data;
  },

  async addKeyword(evidenceId: string, input: AddScanKeywordInput) {
    const { data } = await scanApi.post<ScanKeyword>(`/signed-evidence/${evidenceId}/keywords`, input);
    return data;
  },

  async removeKeyword(evidenceId: string, keywordId: string) {
    await scanApi.delete(`/signed-evidence/${evidenceId}/keywords/${keywordId}`);
  },

  /** Sends the evidence file as a PDF attachment; the server opens it with the sender's key, like "View". */
  async emailFile(evidenceId: string, input: ScanEmailInput, fileKey?: string): Promise<ScanEmailJob> {
    const { data } = await scanApi.post<ScanEmailJob>(`/signed-evidence/${evidenceId}/email`, input, {
      headers: keyHeader(fileKey),
    });
    return data;
  },

  /** How far a sending started by this user has got; emails go out in the background. */
  async emailProgress(jobId: string): Promise<ScanEmailJob> {
    const { data } = await scanApi.get<ScanEmailJob>(`/scan-emails/${jobId}`);
    return data;
  },

  async browse(query: BrowseQuery, signal?: AbortSignal) {
    const { data } = await scanApi.get<BrowseResult>("/signed-evidence/browse", { params: query, signal });
    return data;
  },

  async search(query: ScanSearchQuery) {
    const { data } = await scanApi.get<ScanSearchResponse>("/signed-evidence/search", {
      params: { q: query.q, type: query.type, from: query.from || undefined, to: query.to || undefined },
    });
    return data;
  },
};
