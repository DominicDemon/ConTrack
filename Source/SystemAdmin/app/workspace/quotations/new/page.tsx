"use client";

import { useEffect, useState, type ChangeEvent, type FormEvent } from "react";
import { useRouter } from "next/navigation";
import Link from "next/link";
import { ArrowLeft, FileSpreadsheet, Plus } from "lucide-react";
import { quotationApi, encodeQuotationFile, type QuotationCustomer } from "@/services/quotations-api";
import { FileInput } from "@/components/ui/custom/file-input";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "@/components/internal/workspace.module.css";

const maxFileSize = 20 * 1024 * 1024;
const fileNameWithoutExtension = (fileName: string) => fileName.replace(/\.(xlsx|docx)$/i, "");

export default function NewQuotationDocumentPage() {
  const router = useRouter();
  const [customers, setCustomers] = useState<QuotationCustomer[]>([]);
  const [customersError, setCustomersError] = useState("");
  const [file, setFile] = useState<File | null>(null);
  const [fileError, setFileError] = useState("");
  const [customerId, setCustomerId] = useState("");
  const [title, setTitle] = useState("");
  const [customerBusy, setCustomerBusy] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => {
    let active = true;
    void quotationApi
      .searchCustomers()
      .then((result) => {
        if (active) setCustomers(result);
      })
      .catch((e) => {
        if (active) setCustomersError(e instanceof Error ? e.message : "Không tải được danh sách khách hàng.");
      })
      .finally(() => {
        if (active) setCustomerBusy(false);
      });
    return () => {
      active = false;
    };
  }, []);

  function chooseFile(event: ChangeEvent<HTMLInputElement>) {
    const selected = event.currentTarget.files?.[0] ?? null;
    setFile(null);
    setFileError("");
    if (!selected) return;
    if (!/\.(xlsx|docx)$/i.test(selected.name)) {
      setFileError("Chỉ nhận file Excel .xlsx hoặc Word .docx.");
      return;
    }
    if (selected.size > maxFileSize) {
      setFileError("File báo giá không được vượt quá 20 MB.");
      return;
    }
    setFile(selected);
  }

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!file) {
      setError("Chọn file Excel .xlsx hoặc Word .docx để tạo báo giá.");
      return;
    }
    setSaving(true);
    setError("");
    try {
      const workbook = await encodeQuotationFile(file);
      const quotationTitle = title.trim() || fileNameWithoutExtension(file.name);
      const document = await quotationApi.create(customerId || null, quotationTitle, workbook);
      router.push(`/workspace/quotations/${document.id}`);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Không tạo được báo giá.");
    } finally {
      setSaving(false);
    }
  }

  return (
    <main className={s.page}>
      <div className={s.titleRow}>
        <div>
          <span className={s.eyebrow}>Báo giá</span>
          <h1>Tạo báo giá</h1>
        </div>
      </div>
      {error && (
        <p role="alert" className={ui.error}>
          {error}
        </p>
      )}
      <form className={`${ui.card} ${s.section} grid max-w-3xl gap-5`} onSubmit={submit}>
        <FileInput
          label="File báo giá (.docx hoặc .xlsx)"
          accept=".docx,.xlsx,application/vnd.openxmlformats-officedocument.wordprocessingml.document,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
          required
          disabled={saving}
          aria-describedby="quotation-upload-hint"
          onChange={chooseFile}
        />
        <p
          id="quotation-upload-hint"
          className={fileError ? "text-sm text-red-700" : s.muted}
          role={fileError ? "alert" : undefined}
        >
          {fileError ||
            (file
              ? `${file.name} · ${(file.size / 1024 / 1024).toFixed(2)} MB`
              : "Chỉ nhận .docx hoặc .xlsx, tối đa 20 MB.")}
        </p>
        {customersError && (
          <p role="alert" className={ui.error}>
            {customersError} Bạn vẫn có thể lưu nháp chưa gắn khách hàng.
          </p>
        )}
        <label className={s.label}>
          Khách hàng
          <select
            className={ui.field}
            value={customerId}
            onChange={(event) => setCustomerId(event.target.value)}
            disabled={customerBusy || saving}
          >
            <option value="">Chưa chọn (có thể bổ sung sau)</option>
            {customers.map((customer) => (
              <option key={customer.id} value={customer.id}>
                {customer.name} · {customer.phone ?? "Thiếu số điện thoại"}
              </option>
            ))}
          </select>
        </label>
        <label className={s.label}>
          Tên báo giá
          <input
            className={ui.field}
            maxLength={300}
            value={title}
            onChange={(event) => setTitle(event.target.value)}
            placeholder={file ? fileNameWithoutExtension(file.name) : "Mặc định lấy theo tên file"}
            disabled={saving}
          />
        </label>
        {file && (
          <p className={ui.notice}>
            <FileSpreadsheet size={16} className="inline" /> Sau khi tạo, bạn có thể chỉnh sửa file trong ONLYOFFICE.
          </p>
        )}
        <div className="flex flex-wrap items-center justify-end gap-3">
          <Link href="/workspace/quotations" className={ui.secondaryButton}>
            <ArrowLeft size={16} /> Danh sách
          </Link>
          <button className={ui.primaryButton} disabled={saving || !file}>
            <Plus size={16} />
            {saving ? "Đang tải file…" : "Tạo báo giá"}
          </button>
        </div>
      </form>
    </main>
  );
}
