"use client";

import { useEffect, useMemo, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { Copy, FilePlus2, FileSpreadsheet, Loader2, RefreshCw, Trash2 } from "lucide-react";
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
import { toast } from "@/components/ui/sonner";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "@/components/internal/workspace.module.css";
import { quotationApi, type QuotationDocument } from "@/services/quotations-api";
import { dateTime, reviewStatusLabel } from "@/services/internal-api";
import { RowMenu } from "@/components/internal/row-menu";
import { DropdownMenuItem } from "@/components/ui/dropdown-menu";

export default function QuotationsPage() {
  const router = useRouter();
  const [rows, setRows] = useState<QuotationDocument[]>([]);
  const [search, setSearch] = useState("");
  const [busy, setBusy] = useState(true);
  const [error, setError] = useState("");
  const [duplicateSource, setDuplicateSource] = useState<QuotationDocument | null>(null);
  const [duplicateError, setDuplicateError] = useState("");
  const [duplicateBusy, setDuplicateBusy] = useState(false);
  const [deleting, setDeleting] = useState<QuotationDocument | null>(null);
  const [deleteBusy, setDeleteBusy] = useState(false);
  const [deleteError, setDeleteError] = useState("");
  const [reload, setReload] = useState(0);

  function load() {
    setBusy(true);
    setReload((current) => current + 1);
  }

  useEffect(() => {
    let active = true;
    void quotationApi
      .list()
      .then((result) => {
        if (active) {
          setRows(result);
          setError("");
        }
      })
      .catch((e) => {
        if (active) setError(e instanceof Error ? e.message : "Không tải được danh sách tài liệu.");
      })
      .finally(() => {
        if (active) setBusy(false);
      });
    return () => {
      active = false;
    };
  }, [reload]);

  const filtered = useMemo(
    () =>
      rows.filter((row) =>
        `${row.number} ${row.title} ${row.customerName ?? ""}`
          .toLocaleLowerCase("vi")
          .includes(search.trim().toLocaleLowerCase("vi")),
      ),
    [rows, search],
  );
  function openDuplicate(row: QuotationDocument) {
    setDuplicateError("");
    setDuplicateSource(row);
  }

  async function duplicate() {
    if (!duplicateSource) return;
    setDuplicateBusy(true);
    setDuplicateError("");
    try {
      const copy = await quotationApi.duplicate(duplicateSource.id);
      toast.success("Đã nhân bản báo giá", { description: `${copy.title} · Chưa chọn khách hàng.` });
      setDuplicateSource(null);
      router.push(`/workspace/quotations/${copy.id}`);
    } catch (e) {
      setDuplicateError(e instanceof Error ? e.message : "Không nhân bản được file.");
    } finally {
      setDuplicateBusy(false);
    }
  }

  async function deleteDraft() {
    if (!deleting || deleting.status !== "Draft") return;
    setDeleteBusy(true);
    setDeleteError("");
    try {
      await quotationApi.deleteDraft(deleting.id);
      setRows((current) => current.filter((row) => row.id !== deleting.id));
      toast.success("Đã xóa báo giá nháp", { description: `${deleting.number} · ${deleting.title}` });
      setDeleting(null);
    } catch (e) {
      setDeleteError(e instanceof Error ? e.message : "Không xóa được báo giá nháp.");
    } finally {
      setDeleteBusy(false);
    }
  }

  return (
    <main className={s.page}>
      <div className={s.titleRow}>
        <div>
          <span className={s.eyebrow}>Tài liệu</span>
          <h1>Báo giá</h1>
        </div>
        <Link href="/workspace/quotations/new" className={ui.primaryButton}>
          <FilePlus2 size={17} /> Tạo báo giá
        </Link>
      </div>

      {error && (
        <p role="alert" className={ui.error}>
          {error}
        </p>
      )}

      <section className={ui.card}>
        <div className={s.toolbar}>
          <input
            className={ui.field}
            value={search}
            onChange={(event) => setSearch(event.target.value)}
            placeholder="Tìm mã, tên file hoặc khách hàng…"
            aria-label="Tìm báo giá"
          />
          <button type="button" className={ui.secondaryButton} onClick={load} disabled={busy} aria-label="Làm mới">
            <RefreshCw size={16} />
          </button>
        </div>

        {busy ? (
          <p className={s.empty} role="status">
            Đang tải…
          </p>
        ) : filtered.length === 0 ? (
          <div className={s.empty}>
            <FileSpreadsheet size={38} />
            <strong>{search.trim() ? "Không tìm thấy báo giá phù hợp" : "Chưa có báo giá"}</strong>
            <p>{search.trim() ? "Thử đổi từ khóa." : "Tải file Word hoặc Excel để bắt đầu."}</p>
          </div>
        ) : (
          <div className={s.tableWrap}>
            <table className={`${s.table} ${s.cards}`}>
              <thead>
                <tr>
                  <th>Mã / tài liệu</th>
                  <th>Khách hàng</th>
                  <th>Trạng thái</th>
                  <th>Phiên bản</th>
                  <th>Cập nhật</th>
                  <th>
                    <span className="sr-only">Thao tác</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((row) => (
                  <tr key={row.id}>
                    <td>
                      <Link href={`/workspace/quotations/${row.id}`}>{row.number}</Link>
                      <div className={s.muted}>
                        {row.title} · {row.fileName}
                      </div>
                    </td>
                    <td data-label="Khách hàng">
                      {row.customerName ?? <span className={s.muted}>Chưa chọn khách hàng</span>}
                    </td>
                    <td data-label="Trạng thái">
                      <span
                        className={`${s.badge} ${row.reviewStatus === "APPROVED" ? s.good : row.reviewStatus === "REJECTED" ? s.danger : row.reviewStatus === "CHANGES_REQUESTED" ? s.warning : ""}`}
                      >
                        {row.reviewStatus
                          ? (reviewStatusLabel[row.reviewStatus] ?? row.reviewStatus)
                          : row.status === "Draft"
                            ? "Bản nháp"
                            : row.status}
                      </span>
                    </td>
                    <td data-label="Phiên bản">{row.versionNo}</td>
                    <td data-label="Cập nhật" className={s.muted}>
                      {dateTime(row.updatedAt)}
                    </td>
                    <td>
                      <div className="flex flex-nowrap items-center justify-end gap-2">
                        <Link
                          className={ui.secondaryButton}
                          href={`/workspace/quotations/${row.id}`}
                          aria-label={`Mở ${row.number}`}
                        >
                          Mở
                        </Link>
                        <RowMenu name={row.number}>
                          <DropdownMenuItem onSelect={() => openDuplicate(row)}>
                            <Copy />
                            Nhân bản
                          </DropdownMenuItem>
                          {row.status === "Draft" && (
                            <DropdownMenuItem
                              variant="destructive"
                              onSelect={() => {
                                setDeleteError("");
                                setDeleting(row);
                              }}
                            >
                              <Trash2 />
                              Xóa nháp
                            </DropdownMenuItem>
                          )}
                        </RowMenu>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <Dialog
        open={duplicateSource !== null}
        onOpenChange={(open) => {
          if (!open && !duplicateBusy) setDuplicateSource(null);
        }}
      >
        <DialogContent className="max-h-[90vh] overflow-y-auto sm:max-w-lg">
          <DialogHeader>
            <DialogTitle>Nhân bản báo giá</DialogTitle>
            <DialogDescription>
              Tạo bản nháp mới giữ nguyên tên và file báo giá. Khách hàng nhận báo giá sẽ để trống để bạn chọn sau.
            </DialogDescription>
          </DialogHeader>
          {duplicateSource && (
            <p className={s.muted}>
              {duplicateSource.number} · {duplicateSource.title} · v{duplicateSource.versionNo} ·{" "}
              {duplicateSource.fileName}
            </p>
          )}
          <p className={s.muted}>Khách hàng nhận: Chưa chọn</p>
          {duplicateError && (
            <p role="alert" className={ui.error}>
              {duplicateError}
            </p>
          )}
          <DialogFooter>
            <button
              type="button"
              className={ui.secondaryButton}
              onClick={() => setDuplicateSource(null)}
              disabled={duplicateBusy}
            >
              Hủy
            </button>
            <button
              type="button"
              className={ui.primaryButton}
              onClick={() => void duplicate()}
              disabled={!duplicateSource || duplicateBusy}
            >
              {duplicateBusy && <Loader2 size={15} className="animate-spin" />}
              {duplicateBusy ? "Đang nhân bản…" : "Tạo bản nháp"}
            </button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      <AlertDialog
        open={deleting !== null}
        onOpenChange={(open) => {
          if (!open && !deleteBusy) {
            setDeleting(null);
            setDeleteError("");
          }
        }}
      >
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Xóa báo giá nháp?</AlertDialogTitle>
            <AlertDialogDescription>
              {deleting && (
                <>
                  Báo giá{" "}
                  <strong>
                    {deleting.number} · {deleting.title}
                  </strong>{" "}
                  và các phiên bản của file sẽ bị xóa vĩnh viễn. Thao tác này không thể hoàn tác.
                </>
              )}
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
