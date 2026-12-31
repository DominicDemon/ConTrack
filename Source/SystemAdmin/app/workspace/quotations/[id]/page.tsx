"use client";
import { useEffect, useRef, useState, type FormEvent } from "react";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { ArrowLeft, Copy, FilePlus2, Loader2, Save, Send, Trash2, UserPlus } from "lucide-react";
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from "@/components/ui/alert-dialog";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import OnlyOfficeEditor, { type OnlyOfficeHandle } from "@/components/internal/onlyoffice-editor";
import { toast } from "@/components/ui/sonner";
import { CustomerCreateFields, customerCreateReady, newCustomer } from "@/components/internal/customer-create-fields";
import {
  quotationApi,
  type QuotationCustomer,
  type QuotationDocument,
  type QuotationFile,
  type QuotationReview,
} from "@/services/quotations-api";
import { DateTimeInput } from "@/components/ui/custom/date-time-input";
import {
  InternalApiError,
  dateTime,
  internalApi,
  reviewStatusLabel,
  type CustomerInput,
  type CustomerOption,
} from "@/services/internal-api";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "@/components/internal/workspace.module.css";
import { MAX_NOTE_LENGTH } from "../../../../../Shared/note-limits";

const invalidFileNameCharacters = new Set(["<", ">", ":", '"', "|", "?", "*", "/", "\\"]);
const vietnamOffsetMs = 7 * 60 * 60 * 1000;
const maxReviewLinkLifetimeMs = 30 * 86400000;
const vietnamDateTimeInput = (date: Date) => new Date(date.getTime() + vietnamOffsetMs).toISOString().slice(0, 16);
const inSevenDays = () => vietnamDateTimeInput(new Date(Date.now() + 7 * 86400000));
const parseVietnamDateTime = (value: string) => new Date(`${value}:00+07:00`);
const formatVietnamDateTime = (value: string) => {
  const date = parseVietnamDateTime(value);
  return Number.isNaN(date.getTime()) ? "—" : dateTime(date.toISOString());
};
function getLinkExpiryError(value: string) {
  if (!value) return "Chọn ngày và giờ hết hạn link.";
  const expiry = parseVietnamDateTime(value).getTime();
  if (!Number.isFinite(expiry) || expiry <= Date.now()) return "Thời điểm hết hạn phải ở tương lai.";
  if (expiry > Date.now() + maxReviewLinkLifetimeMs) return "Link báo giá chỉ được có hiệu lực tối đa 30 ngày.";
  return "";
}
type RecipientLookup = { customerId: string; customer: QuotationCustomer | null };
type ReviewAction = { kind: "send" } | { kind: "resend"; review: QuotationReview };

function getFileNameError(value: string, wordDocument: boolean) {
  const name = value.trim();
  if (!name) return "Nhập tên file báo giá.";
  if (name.length > 255) return "Tên file không được vượt quá 255 ký tự.";
  if ([...name].some((character) => invalidFileNameCharacters.has(character)))
    return "Tên file chứa ký tự không hợp lệ hoặc đường dẫn.";
  const expectedExtension = wordDocument ? ".docx" : ".xlsx";
  if (!name.toLowerCase().endsWith(expectedExtension)) return `Tên file phải có phần mở rộng ${expectedExtension}.`;
  return "";
}

export default function QuotationDocumentPage() {
  const params = useParams<{ id: string }>();
  const id = params.id;
  const router = useRouter();
  const editor = useRef<OnlyOfficeHandle>(null);
  const [document, setDocument] = useState<QuotationDocument | null>(null);
  const [documentLoading, setDocumentLoading] = useState(true);
  const [file, setFile] = useState<QuotationFile | null>(null);
  const [fileName, setFileName] = useState("");
  const [customers, setCustomers] = useState<QuotationCustomer[]>([]);
  const [recipientLookup, setRecipientLookup] = useState<RecipientLookup | null>(null);
  const [targetCustomerId, setTargetCustomerId] = useState("");
  const [customerBusy, setCustomerBusy] = useState(true);
  const [quickCreateOpen, setQuickCreateOpen] = useState(false);
  const [quickCreateBusy, setQuickCreateBusy] = useState(false);
  const [quickCreateError, setQuickCreateError] = useState("");
  const [quickCustomerForm, setQuickCustomerForm] = useState<CustomerInput>(newCustomer);
  const [message, setMessage] = useState("");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const [duplicateBusy, setDuplicateBusy] = useState(false);
  const [dirty, setDirty] = useState(false);
  const [notice, setNotice] = useState("");
  const [reviews, setReviews] = useState<QuotationReview[]>([]);
  const [reviewAction, setReviewAction] = useState<ReviewAction | null>(null);
  const [sendConfirmed, setSendConfirmed] = useState(false);
  const [linkExpiresAt, setLinkExpiresAt] = useState(inSevenDays);
  const [deleteOpen, setDeleteOpen] = useState(false);
  const [deleteBusy, setDeleteBusy] = useState(false);
  const [deleteError, setDeleteError] = useState("");
  const normalizedFileName = fileName.trim();
  const isWordQuotation = file?.fileName.toLowerCase().endsWith(".docx") ?? false;
  const fileNameError = file ? getFileNameError(fileName, isWordQuotation) : "";
  const hasUnsavedChanges = dirty || (file !== null && normalizedFileName !== file.fileName);
  const assignedCustomerId = document?.customerId == null ? "" : String(document.customerId);
  const customerSelectionChanged = targetCustomerId !== assignedCustomerId;
  const selectedCustomerId = targetCustomerId || null;
  const recipient =
    selectedCustomerId !== null && recipientLookup?.customerId === selectedCustomerId ? recipientLookup.customer : null;
  const recipientBusy = selectedCustomerId !== null && recipientLookup?.customerId !== selectedCustomerId;
  const quickCreateReady = customerCreateReady(quickCustomerForm) && Boolean(quickCustomerForm.email.trim());
  const latestReview = reviews[0] ?? null;
  const canEditQuotation =
    document !== null && (document.status === "Draft" || latestReview?.status === "CHANGES_REQUESTED");
  const canSendCurrentVersion =
    document !== null &&
    (document.status === "Draft" ||
      (latestReview?.status === "CHANGES_REQUESTED" && Number(document.versionNo) > Number(latestReview.versionNo)));
  const canCreateContract = Boolean(
    document?.customerId &&
    latestReview?.status === "APPROVED" &&
    Number(latestReview.versionNo) === Number(document.versionNo),
  );
  const linkExpiryError = getLinkExpiryError(linkExpiresAt);
  const recipientBlockReason =
    selectedCustomerId === null
      ? "Chọn khách hàng nhận báo giá."
      : customerSelectionChanged
        ? "Đang lưu khách hàng nhận báo giá."
        : customerBusy
          ? "Đang tải danh sách khách hàng."
          : recipientBusy
            ? "Đang xác minh thông tin khách hàng."
            : !recipient
              ? "Không xác minh được khách hàng nhận."
              : !recipient.email?.trim()
                ? "Khách hàng chưa có email nhận link/thông báo."
                : !recipient.emailValid
                  ? "Email khách hàng không hợp lệ; cập nhật hồ sơ khách hàng trước khi gửi."
                  : !recipient.phone?.trim()
                    ? "Khách hàng chưa có số điện thoại để xác minh."
                    : "";
  const fileBlockReason = !file
    ? "Chưa tải được file báo giá."
    : hasUnsavedChanges
      ? "Lưu file báo giá và tên file trước khi gửi."
      : "";
  const sendBlockedReason = !document
    ? "Đang tải hồ sơ báo giá."
    : !canSendCurrentVersion
      ? latestReview?.status === "CHANGES_REQUESTED"
        ? "Tạo và lưu phiên bản mới sau khi xử lý góp ý trước khi gửi lại."
        : "Phiên bản này đã gửi hoặc không còn ở trạng thái có thể gửi khách."
      : recipientBlockReason || fileBlockReason || linkExpiryError;
  const resendBlockReason = (review: QuotationReview) => {
    if (review.id !== latestReview?.id || review.versionNo !== document?.versionNo)
      return "Chỉ gửi lại link cho phiên bản báo giá mới nhất.";
    if (!["SENT", "VIEWED"].includes(review.status)) return "Lần gửi này không còn chờ khách xem.";
    return !document ? "Đang tải hồ sơ báo giá." : recipientBlockReason || fileBlockReason || linkExpiryError;
  };
  const actionBlockReason =
    reviewAction?.kind === "resend" ? resendBlockReason(reviewAction.review) : sendBlockedReason;
  useEffect(() => {
    let active = true;
    void Promise.all([quotationApi.list(), quotationApi.file(id), quotationApi.reviews(id)])
      .then(([rows, workbook, history]) => {
        if (active) {
          const row = rows.find((item) => item.id === id) ?? null;
          if (!row) throw new Error("Không tìm thấy hồ sơ báo giá hoặc bạn không có quyền truy cập.");
          setDocument(row);
          setTargetCustomerId(row.customerId ?? "");
          setFile(workbook);
          setFileName(workbook.fileName);
          setReviews(history);
        }
      })
      .catch((e: unknown) => {
        if (active) setError(e instanceof Error ? e.message : "Không tải được báo giá.");
      })
      .finally(() => {
        if (active) setDocumentLoading(false);
      });
    return () => {
      active = false;
    };
  }, [id]);
  useEffect(() => {
    let active = true;
    void quotationApi
      .searchCustomers()
      .then(
        (result) => {
          if (active) setCustomers(result);
        },
        (e: unknown) => {
          if (active) setError(e instanceof Error ? e.message : "Không tải được khách hàng.");
        },
      )
      .finally(() => {
        if (active) setCustomerBusy(false);
      });
    return () => {
      active = false;
    };
  }, []);
  async function save() {
    if (!canEditQuotation || !file || !editor.current || fileNameError || !hasUnsavedChanges) return;
    setBusy(true);
    setError("");
    try {
      const base64 = dirty
        ? isWordQuotation
          ? await editor.current.getDocx()
          : await editor.current.getXlsx()
        : file.base64;
      const row = await quotationApi.save(id, normalizedFileName, base64);
      setDocument(row);
      setTargetCustomerId(row.customerId == null ? "" : String(row.customerId));
      setFile({ fileName: normalizedFileName, base64 });
      setFileName(normalizedFileName);
      setDirty(false);
      setNotice("");
      toast.success("Đã lưu phiên bản báo giá", { description: `${normalizedFileName} · Phiên bản ${row.versionNo}` });
    } catch (e) {
      setError(e instanceof Error ? e.message : "Không lưu được file báo giá.");
    } finally {
      setBusy(false);
    }
  }
  async function duplicate() {
    if (!document || busy || duplicateBusy || hasUnsavedChanges) return;
    setDuplicateBusy(true);
    setError("");
    try {
      const copy = await quotationApi.duplicate(id);
      toast.success("Đã nhân bản báo giá", { description: `${copy.title} · Chưa chọn khách hàng.` });
      router.push(`/workspace/quotations/${copy.id}`);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Không nhân bản được báo giá.");
    } finally {
      setDuplicateBusy(false);
    }
  }
  function openSendConfirmation() {
    if (sendBlockedReason) {
      setError(sendBlockedReason);
      return;
    }
    setError("");
    setSendConfirmed(false);
    setReviewAction({ kind: "send" });
  }

  function openResendConfirmation(review: QuotationReview) {
    const reason = resendBlockReason(review);
    if (reason) {
      setError(reason);
      return;
    }
    setError("");
    setSendConfirmed(false);
    setReviewAction({ kind: "resend", review });
  }

  async function send() {
    if (!reviewAction) return;
    if (actionBlockReason) {
      setError(actionBlockReason);
      return;
    }
    if (!sendConfirmed) {
      setError("Xác nhận đã kiểm tra thông tin trước khi tiếp tục.");
      return;
    }
    if (!document?.customerId || !recipient || !recipient.email?.trim() || !recipient.phone?.trim() || !file) {
      setError("Không đủ thông tin người nhận hoặc file báo giá. Tải lại hồ sơ và kiểm tra khách hàng.");
      return;
    }
    const expiry = parseVietnamDateTime(linkExpiresAt);
    if (
      !Number.isFinite(expiry.getTime()) ||
      expiry.getTime() <= Date.now() ||
      expiry.getTime() > Date.now() + maxReviewLinkLifetimeMs
    ) {
      setError(getLinkExpiryError(linkExpiresAt));
      return;
    }
    setBusy(true);
    setError("");
    try {
      const expiryUtc = expiry.toISOString();
      const review =
        reviewAction.kind === "send"
          ? await quotationApi.send(id, message.trim(), expiryUtc)
          : await quotationApi.resend(reviewAction.review, expiryUtc);
      setNotice(
        review.linkEmailSent === false
          ? "Đã ghi nhận yêu cầu nhưng email chưa được gửi. Kiểm tra email khách hàng và cấu hình gửi thư, rồi gửi lại link."
          : reviewAction.kind === "send"
            ? `Đã gửi báo giá phiên bản ${review.versionNo} cho ${recipient.name}.`
            : `Đã gửi lại link báo giá phiên bản ${review.versionNo} cho ${recipient.name}.`,
      );
      setReviews((current) => [review, ...current.filter((item) => item.id !== review.id)]);
      if (reviewAction.kind === "send")
        setDocument((current) =>
          current ? { ...current, status: review.status, reviewId: review.id, reviewStatus: review.status } : current,
        );
      setReviewAction(null);
      setSendConfirmed(false);
    } catch (e) {
      setError(e instanceof InternalApiError ? e.message : e instanceof Error ? e.message : "Không gửi được báo giá.");
    } finally {
      setBusy(false);
    }
  }
  async function selectCustomerForSending(nextCustomerId: string) {
    if (!document || document.status !== "Draft" || customerBusy || quickCreateBusy || busy) return;
    setTargetCustomerId(nextCustomerId);
    setCustomerBusy(true);
    setError("");
    try {
      const updated = await quotationApi.assignCustomer(id, nextCustomerId || null);
      setDocument(updated);
      setTargetCustomerId(updated.customerId == null ? "" : String(updated.customerId));
      toast.success(updated.customerName ? "Đã chọn khách nhận báo giá" : "Đã bỏ khách hàng khỏi bản nháp", {
        description: updated.customerName ?? updated.number,
      });
    } catch (e) {
      setTargetCustomerId(assignedCustomerId);
      setError(e instanceof Error ? e.message : "Không cập nhật được khách hàng.");
    } finally {
      setCustomerBusy(false);
    }
  }
  async function createQuickCustomer(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!document || document.status !== "Draft" || !quickCreateReady) return;
    if (!event.currentTarget.reportValidity()) return;
    setQuickCreateBusy(true);
    setCustomerBusy(true);
    setQuickCreateError("");
    let createdCustomerId: string | null = null;
    try {
      const created = await internalApi<CustomerOption>("/customers", "POST", quickCustomerForm);
      createdCustomerId = created.id;
      if (!createdCustomerId.trim()) throw new Error("Máy chủ trả mã khách hàng không hợp lệ.");
      const customer = await quotationApi.customer(createdCustomerId);
      if (!customer) throw new Error("Không tìm thấy khách hàng mới trong danh sách được phép gửi báo giá.");
      setCustomers((current) =>
        current.some((item) => item.id === customer.id)
          ? current
          : [...current, customer].sort((a, b) => a.name.localeCompare(b.name, "vi")),
      );
      setRecipientLookup({ customerId: createdCustomerId, customer });
      const updated = await quotationApi.assignCustomer(id, createdCustomerId);
      setDocument(updated);
      setTargetCustomerId(String(createdCustomerId));
      setQuickCreateOpen(false);
      setQuickCustomerForm(newCustomer());
      toast.success("Đã tạo và chọn khách nhận báo giá", { description: `${customer.name} · ${customer.email}` });
    } catch (e) {
      const reason = e instanceof Error ? e.message : "Không tạo hoặc gắn được khách hàng.";
      setQuickCreateError(
        createdCustomerId === null
          ? reason
          : `Khách hàng đã được tạo nhưng chưa tự động gắn vào báo giá. Nếu chưa thấy trong danh sách, tải lại trang rồi chọn khách vừa tạo. ${reason}`,
      );
    } finally {
      setQuickCreateBusy(false);
      setCustomerBusy(false);
    }
  }
  useEffect(() => {
    if (!targetCustomerId) return;
    const customerId = targetCustomerId;
    let active = true;
    void quotationApi
      .customer(customerId)
      .then((value) => {
        if (active) {
          setRecipientLookup({ customerId, customer: value });
          if (value)
            setCustomers((current) =>
              current.some((customer) => customer.id === value.id) ? current : [...current, value],
            );
        }
      })
      .catch((e: unknown) => {
        if (active) {
          setRecipientLookup({ customerId, customer: null });
          setError(e instanceof Error ? e.message : "Không xác minh được khách hàng nhận báo giá.");
        }
      });
    return () => {
      active = false;
    };
  }, [targetCustomerId]);
  async function deleteDraft() {
    if (!document || document.status !== "Draft") return;
    setDeleteBusy(true);
    setDeleteError("");
    try {
      await quotationApi.deleteDraft(id);
      toast.success("Đã xóa báo giá nháp", { description: `${document.number} · ${document.title}` });
      router.replace("/workspace/quotations");
    } catch (e) {
      setDeleteError(e instanceof Error ? e.message : "Không xóa được báo giá nháp.");
    } finally {
      setDeleteBusy(false);
    }
  }
  if (documentLoading)
    return (
      <main className={s.page}>
        <p role="status" className={s.empty}>
          <Loader2 size={18} className="inline animate-spin" /> Đang tải hồ sơ báo giá…
        </p>
      </main>
    );
  if (!document)
    return (
      <main className={s.page}>
        <div className={ui.card} style={{ display: "grid", justifyItems: "start", gap: 14, padding: 20 }}>
          <h1>Không tải được báo giá</h1>
          <p role="alert" className={ui.error}>
            {error || "Không tìm thấy hồ sơ báo giá hoặc bạn không có quyền truy cập."}
          </p>
          <Link href="/workspace/quotations" className={ui.secondaryButton}>
            <ArrowLeft size={16} /> Về danh sách
          </Link>
        </div>
      </main>
    );
  return (
    <main className={s.page}>
      <div className={s.titleRow}>
        <div className="min-w-0 flex-1">
          <span className={s.eyebrow}>
            {document?.number ?? "Báo giá"} · {isWordQuotation ? "Word" : "Excel"}
          </span>
          <h1 className="break-words">{document?.title ?? "Đang mở file báo giá"}</h1>
          <p className={s.muted}>
            Khách hàng: {document?.customerName ?? "Chưa chọn khách hàng"} · Phiên bản {document?.versionNo ?? "—"}
          </p>
        </div>
        <div className="flex flex-wrap items-center justify-end gap-2">
          <Link href="/workspace/quotations" className={ui.secondaryButton}>
            <ArrowLeft size={16} /> Danh sách
          </Link>
          {document?.status === "Draft" && (
            <button
              type="button"
              className={`${ui.secondaryButton} text-destructive`}
              onClick={() => {
                setDeleteError("");
                setDeleteOpen(true);
              }}
            >
              <Trash2 size={16} /> Xóa nháp
            </button>
          )}
          <button
            type="button"
            className={ui.secondaryButton}
            disabled={busy || duplicateBusy || hasUnsavedChanges}
            aria-describedby={hasUnsavedChanges ? "quotation-duplicate-hint" : undefined}
            onClick={() => void duplicate()}
          >
            {duplicateBusy ? <Loader2 size={16} className="animate-spin" /> : <Copy size={16} />}
            {duplicateBusy ? "Đang nhân bản…" : "Nhân bản"}
          </button>
        </div>
      </div>
      {hasUnsavedChanges && (
        <p id="quotation-duplicate-hint" role="status" className={`${s.muted} -mt-2 mb-3`}>
          Lưu file và tên file trước khi nhân bản để bản sao giữ đúng nội dung đang hiển thị.
        </p>
      )}
      {error && (
        <p role="alert" className={ui.error}>
          {error}
        </p>
      )}
      {notice && (
        <p role="status" className={ui.notice}>
          {notice}
        </p>
      )}
      <section className={`${ui.card} ${s.section}`}>
        <div className="mb-4 flex flex-wrap items-end justify-between gap-3">
          <div className="min-w-0 flex-1">
            <h2>Chỉnh sửa file {isWordQuotation ? "Word" : "Excel"}</h2>
            <label htmlFor="quotation-file-name" className="mb-1 mt-3 block text-sm font-medium">
              Tên file báo giá
            </label>
            <input
              id="quotation-file-name"
              className={ui.field}
              value={fileName}
              maxLength={255}
              disabled={!canEditQuotation || !file || busy}
              aria-invalid={Boolean(fileNameError)}
              aria-describedby="quotation-file-name-hint"
              onChange={(event) => {
                setFileName(event.target.value);
                setError("");
              }}
            />
            <p
              id="quotation-file-name-hint"
              className={fileNameError ? "mt-1 text-sm text-red-700" : s.muted}
              role={fileNameError ? "alert" : undefined}
            >
              {fileNameError ||
                (!canEditQuotation
                  ? "Phiên bản đã gửi; file được khóa để giữ đúng nội dung khách đang xem."
                  : hasUnsavedChanges
                    ? "Có thay đổi chưa lưu."
                    : "Đã lưu.")}
            </p>
          </div>
          <button
            type="button"
            className={ui.primaryButton}
            disabled={!canEditQuotation || !hasUnsavedChanges || busy || Boolean(fileNameError)}
            onClick={() => void save()}
          >
            <Save size={16} />
            {busy ? "Đang lưu…" : "Lưu phiên bản"}
          </button>
        </div>
        {file && (
          <div className={s.quotationEditor}>
            <OnlyOfficeEditor
              key={`${id}-${file.base64.slice(0, 32)}`}
              ref={editor}
              fileName={file.fileName}
              base64={file.base64}
              spreadsheet={!isWordQuotation}
              readOnly={!canEditQuotation}
              onChange={() => setDirty(true)}
              onError={setError}
            />
          </div>
        )}
      </section>
      <section className={`${ui.card} ${s.section} mt-5`}>
        <h2>Gửi báo giá cho khách</h2>
        <div className="mt-4 grid gap-4 sm:grid-cols-2">
          <div>
            <h3 className="text-sm font-medium">Người nhận</h3>
            {document?.status === "Draft" && (
              <div className="mt-2 flex flex-wrap items-end gap-2">
                <label htmlFor="quotation-recipient" className={`${s.label} min-w-[240px] flex-1`}>
                  Khách hàng nhận
                  <select
                    id="quotation-recipient"
                    className={ui.field}
                    value={targetCustomerId}
                    onChange={(event) => void selectCustomerForSending(event.target.value)}
                    disabled={!document || customerBusy || quickCreateBusy || busy}
                  >
                    <option value="">Chọn khách hàng</option>
                    {customers.map((customer) => (
                      <option key={customer.id} value={customer.id}>
                        {customer.name} · {customer.phone || "Thiếu điện thoại"}
                      </option>
                    ))}
                  </select>
                </label>
                <button
                  type="button"
                  className={ui.secondaryButton}
                  disabled={!document || customerBusy || quickCreateBusy || busy}
                  onClick={() => {
                    setQuickCreateError("");
                    setQuickCustomerForm(newCustomer());
                    setQuickCreateOpen(true);
                  }}
                >
                  <UserPlus size={16} />
                  Tạo khách nhanh
                </button>
              </div>
            )}
            {recipient ? (
              <dl className="mt-3 grid gap-1 text-sm">
                <div>
                  <dt className="inline text-muted-foreground">Khách hàng: </dt>
                  <dd className="inline">
                    {recipient.name} · mã {recipient.id}
                  </dd>
                </div>
                <div>
                  <dt className="inline text-muted-foreground">Email: </dt>
                  <dd className="inline">
                    {recipient.email || "Chưa có email"}
                    {recipient.email && !recipient.emailValid ? " · Không hợp lệ" : ""}
                  </dd>
                </div>
                <div>
                  <dt className="inline text-muted-foreground">Điện thoại: </dt>
                  <dd className="inline">{recipient.phone || "Chưa có số điện thoại"}</dd>
                </div>
              </dl>
            ) : (
              <p
                className={`${s.muted} mt-3`}
                role={selectedCustomerId !== null && !recipientBusy ? "alert" : undefined}
              >
                {recipientBusy
                  ? "Đang xác minh thông tin khách hàng…"
                  : selectedCustomerId !== null
                    ? "Không xác minh được khách hàng đã chọn."
                    : document?.status === "Draft"
                      ? "Chọn khách hàng để xem email và số điện thoại nhận báo giá."
                      : `Khách hàng: ${document?.customerName ?? "Chưa xác định"}`}
              </p>
            )}
          </div>
          <div>
            <h3 className="text-sm font-medium">Nội dung gửi</h3>
            <dl className="mt-2 grid gap-1 text-sm">
              <div>
                <dt className="inline text-muted-foreground">Hồ sơ: </dt>
                <dd className="inline">
                  {document?.number ?? "—"} · {document?.title ?? "—"}
                </dd>
              </div>
              <div>
                <dt className="inline text-muted-foreground">Phiên bản: </dt>
                <dd className="inline">
                  v{document?.versionNo ?? "—"} · {file?.fileName ?? "Chưa tải file"}
                </dd>
              </div>
            </dl>
          </div>
        </div>
        <label htmlFor="quotation-customer-message" className={`${s.label} mt-4 block`}>
          Lời nhắn kèm theo
          <textarea
            id="quotation-customer-message"
            className={ui.field}
            rows={3}
            maxLength={MAX_NOTE_LENGTH}
            value={message}
            aria-describedby="quotation-message-hint"
            onChange={(event) => setMessage(event.target.value)}
            placeholder="Lời nhắn cho khách hàng"
          />
        </label>
        <p id="quotation-message-hint" className={`${s.muted} mt-1`}>
          Tối đa 4.000 ký tự. Khách đọc lời nhắn này trong email và khi mở báo giá.
        </p>
        <label htmlFor="quotation-link-expiry" className={`${s.label} mt-4 mb-2 block`}>
          Link xem báo giá hết hạn lúc
        </label>
        <DateTimeInput
          id="quotation-link-expiry"
          label="Link hết hạn lúc"
          className={ui.field}
          value={linkExpiresAt}
          onChange={setLinkExpiresAt}
        />
        <p
          id="quotation-link-expiry-hint"
          className={linkExpiryError ? "mt-1 text-sm text-red-700" : `${s.muted} mt-1`}
          role={linkExpiryError ? "alert" : undefined}
        >
          {linkExpiryError ||
            `Hết hạn lúc ${formatVietnamDateTime(linkExpiresAt)} · Tối đa 30 ngày. Khách mở link trong email để xem, góp ý hoặc phản hồi; không cần tài khoản.`}
        </p>
        <div className="mt-4 flex flex-wrap items-center gap-3">
          <button
            type="button"
            className={ui.primaryButton}
            disabled={busy || Boolean(sendBlockedReason)}
            aria-describedby="quotation-send-status"
            onClick={openSendConfirmation}
          >
            <Send size={16} />
            Kiểm tra và xác nhận gửi
          </button>
          <p
            id="quotation-send-status"
            role="status"
            className={sendBlockedReason ? s.muted : "text-sm text-emerald-800"}
          >
            {sendBlockedReason ? `Chưa thể gửi: ${sendBlockedReason}` : "Đã đủ thông tin để mở bước xác nhận."}
          </p>
        </div>
        {!!reviews.length && (
          <div className="mt-5">
            <h3>Lịch sử gửi</h3>
            <ul className="mt-2 grid gap-3">
              {reviews.map((review) => (
                <li key={review.id} className="rounded-md border p-3">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <strong>
                      Phiên bản {review.versionNo} · {reviewStatusLabel[review.status] ?? review.status} ·{" "}
                      {dateTime(review.sentAt)}
                    </strong>
                    {review.linkEmailSent === false && (
                      <span role="status" className="text-amber-800">
                        Email chưa gửi được
                      </span>
                    )}
                  </div>
                  <p className={s.muted}>
                    {review.linkExpiresAt
                      ? `Link hết hạn: ${dateTime(review.linkExpiresAt)}`
                      : "Lần gửi cũ chưa có link; có thể gửi lại bằng link mới."}
                  </p>
                  {review.id === latestReview?.id && ["SENT", "VIEWED"].includes(review.status) && (
                    <button
                      type="button"
                      className={`${ui.secondaryButton} mt-2`}
                      disabled={busy || Boolean(resendBlockReason(review))}
                      aria-describedby={`quotation-resend-status-${review.id}`}
                      onClick={() => openResendConfirmation(review)}
                    >
                      Đặt hạn mới và gửi lại link
                    </button>
                  )}
                  {review.id === latestReview?.id &&
                    ["SENT", "VIEWED"].includes(review.status) &&
                    resendBlockReason(review) && (
                      <p id={`quotation-resend-status-${review.id}`} className={`${s.muted} mt-1`}>
                        {resendBlockReason(review)}
                      </p>
                    )}
                </li>
              ))}
            </ul>
          </div>
        )}
        {canCreateContract && document?.customerId && (
          <Link
            className={`${ui.primaryButton} mt-4`}
            href={`/workspace/contracts/drafts/new?customerId=${encodeURIComponent(document.customerId)}`}
          >
            <FilePlus2 size={16} />
            Tạo hợp đồng nháp với thông tin khách hàng
          </Link>
        )}
      </section>
      <Dialog
        open={reviewAction !== null}
        onOpenChange={(open) => {
          if (!busy && !open) {
            setReviewAction(null);
            setSendConfirmed(false);
          }
        }}
      >
        <DialogContent className="sm:max-w-2xl max-h-[90vh] overflow-y-auto">
          <DialogHeader>
            <DialogTitle>
              {reviewAction?.kind === "resend" ? "Xác nhận gửi lại link báo giá" : "Xác nhận gửi báo giá"}
            </DialogTitle>
            <DialogDescription>
              Kiểm tra đúng khách hàng và phiên bản.{" "}
              {reviewAction?.kind === "resend"
                ? "Link cũ sẽ bị thu hồi khi link mới được tạo."
                : "Sau khi gửi, phiên bản này sẽ bị khóa để giữ nguyên nội dung khách xem."}
            </DialogDescription>
          </DialogHeader>
          <dl className="grid gap-x-6 gap-y-3 rounded-md bg-muted/40 p-4 sm:grid-cols-2">
            <div>
              <dt className={s.muted}>Hồ sơ</dt>
              <dd className="font-medium">
                {document?.number} · {document?.title}
              </dd>
            </div>
            <div>
              <dt className={s.muted}>Phiên bản và file</dt>
              <dd className="font-medium">
                v{reviewAction?.kind === "resend" ? reviewAction.review.versionNo : document?.versionNo} ·{" "}
                {file?.fileName}
              </dd>
            </div>
            <div>
              <dt className={s.muted}>Khách nhận</dt>
              <dd className="font-medium">
                {recipient?.name} · mã {recipient?.id}
              </dd>
            </div>
            <div>
              <dt className={s.muted}>Email / điện thoại</dt>
              <dd className="font-medium">
                {recipient?.email || "Chưa có email"} · {recipient?.phone || "Chưa có điện thoại"}
              </dd>
            </div>
            <div>
              <dt className={s.muted}>Hạn link</dt>
              <dd className="font-medium">{formatVietnamDateTime(linkExpiresAt)}</dd>
            </div>
            <div className="sm:col-span-2">
              <dt className={s.muted}>Lời nhắn</dt>
              <dd className="whitespace-pre-wrap">
                {reviewAction?.kind === "resend"
                  ? reviewAction.review.message || "Không kèm lời nhắn."
                  : message.trim() || "Không kèm lời nhắn."}
              </dd>
            </div>
          </dl>
          <p className={s.muted}>Khách nhận link có thời hạn qua email, mở xem không cần đăng nhập.</p>
          {actionBlockReason && (
            <p role="alert" className={ui.error}>
              {actionBlockReason}
            </p>
          )}
          <label className="flex items-start gap-2 text-sm">
            <input
              type="checkbox"
              checked={sendConfirmed}
              disabled={busy}
              onChange={(event) => setSendConfirmed(event.target.checked)}
            />
            <span>Tôi đã kiểm tra đúng người nhận, email/điện thoại, mã hồ sơ, phiên bản và thời hạn.</span>
          </label>
          <DialogFooter>
            <button type="button" className={ui.secondaryButton} disabled={busy} onClick={() => setReviewAction(null)}>
              Hủy
            </button>
            <button
              type="button"
              className={ui.primaryButton}
              disabled={busy || !sendConfirmed || Boolean(actionBlockReason)}
              onClick={() => void send()}
            >
              <Send size={16} />
              {busy ? "Đang gửi…" : reviewAction?.kind === "resend" ? "Xác nhận gửi lại link" : "Xác nhận gửi"}
            </button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
      <Dialog
        open={quickCreateOpen}
        onOpenChange={(open) => {
          if (!quickCreateBusy) {
            setQuickCreateOpen(open);
            if (!open) setQuickCreateError("");
          }
        }}
      >
        <DialogContent
          className="sm:max-w-xl max-h-[90vh] overflow-y-auto"
          onInteractOutside={(event) => event.preventDefault()}
        >
          <DialogHeader>
            <DialogTitle>Tạo khách nhận báo giá</DialogTitle>
            <DialogDescription>
              Nhập thông tin khách hàng một lần. Khách sẽ được tạo và tự động gắn vào bản nháp này; email là bắt buộc để
              gửi báo giá.
            </DialogDescription>
          </DialogHeader>
          <form className="grid gap-4" onSubmit={(event) => void createQuickCustomer(event)}>
            <CustomerCreateFields
              value={quickCustomerForm}
              onChange={setQuickCustomerForm}
              busy={quickCreateBusy}
              emailRequired
            />
            {quickCreateError && (
              <p role="alert" className={ui.error}>
                {quickCreateError}
              </p>
            )}
            <DialogFooter>
              <button
                type="button"
                className={ui.secondaryButton}
                disabled={quickCreateBusy}
                onClick={() => setQuickCreateOpen(false)}
              >
                Hủy
              </button>
              <button type="submit" className={ui.primaryButton} disabled={quickCreateBusy || !quickCreateReady}>
                <UserPlus size={16} />
                {quickCreateBusy ? "Đang tạo và gắn khách…" : "Tạo và chọn khách"}
              </button>
            </DialogFooter>
          </form>
        </DialogContent>
      </Dialog>
      <AlertDialog
        open={deleteOpen}
        onOpenChange={(open) => {
          if (!open && !deleteBusy) {
            setDeleteOpen(false);
            setDeleteError("");
          }
        }}
      >
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Xóa báo giá nháp?</AlertDialogTitle>
            <AlertDialogDescription>
              Báo giá{" "}
              <strong>
                {document?.number} · {document?.title}
              </strong>{" "}
              và các phiên bản Excel sẽ bị xóa vĩnh viễn. Thao tác này không thể hoàn tác.
            </AlertDialogDescription>
          </AlertDialogHeader>
          {deleteError && (
            <p role="alert" className={ui.error}>
              {deleteError}
            </p>
          )}
          <AlertDialogFooter>
            <AlertDialogCancel disabled={deleteBusy}>Giữ lại</AlertDialogCancel>
            <AlertDialogAction
              className="bg-destructive text-white hover:bg-destructive/90"
              disabled={deleteBusy}
              onClick={(event) => {
                event.preventDefault();
                void deleteDraft();
              }}
            >
              {deleteBusy && <Loader2 size={15} className="animate-spin" />}
              {deleteBusy ? "Đang xóa…" : "Xóa báo giá nháp"}
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </main>
  );
}
