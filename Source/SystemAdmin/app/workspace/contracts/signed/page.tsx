"use client";
import { ListPager } from "@/components/scanned-contracts/list-pager";
import { SortHeader, type SortState } from "@/components/internal/list-tools";

import { Suspense, useEffect, useState } from "react";
import { useSearchParams } from "next/navigation";
import Link from "next/link";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "@/components/internal/workspace.module.css";
import { dateTime, internalApi, money } from "@/services/internal-api";
import { useInternalUser } from "@/components/internal/internal-shell";
import { dayText, HandoverForm, PaymentStateBadge } from "@/components/internal/payment-state";
import { onNotificationRefresh } from "../../../../../Shared/notification-navigation";

type Entry = {
  documentId: string; versionId: string; code: string; name: string; customerName: string;
  employeeName: string; versionNo: string; signedAt: string | null;
  paperSigned: boolean;
  /** Signed by OTP: its printed copy with the red seal is filed, or may still be added. */
  hasPaperCopy: boolean; canAddPaperCopy: boolean;
  payment: { total: number; paid: number; paidInstallment: number | null };
};
type Page = { items: Entry[]; hasMore: boolean; total: number };
type Installment = { id: string; title: string; amount: number; dueDate: string | null; paid: boolean; paidAt: string | null;
  state: string; daysOverdue: number; fromHandover: boolean; handoverDate: string | null };

function paymentLabel(payment: Entry["payment"]) {
  const { total, paid, paidInstallment } = payment;
  if (!total) return "Chưa có lịch thanh toán";
  if (!paid) return total > 2 ? `Chưa thanh toán (0/${total} đợt)` : "Chưa thanh toán";
  if (paid === total) return `Đã thanh toán đủ (${total === 1 ? "100%" : `${paid}/${total} đợt`})`;
  if (paidInstallment) return `Đã thanh toán đợt ${paidInstallment}`;
  return `Đã thanh toán ${paid}/${total} đợt`;
}

function PaymentDialog({ entry, close, onSaved }: { entry: Entry; close: () => void; onSaved: () => void }) {
  const path = `/signed-contracts/${entry.documentId}/versions/${entry.versionId}/payments`;
  const [items, setItems] = useState<Installment[] | null>(null);
  const [selected, setSelected] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  useEffect(() => {
    let active = true;
    internalApi<Installment[]>(path).then(rows => { if (active) setItems(rows); })
      .catch(e => { if (active) setError(e.message); });
    return () => { active = false; };
  }, [path]);
  async function confirm() {
    if (busy || !selected) return;
    setBusy(true); setError(""); setNotice("");
    try {
      await internalApi(`${path}/${selected}/confirm`, "POST");
      onSaved();
      setSelected("");
      setItems(await internalApi<Installment[]>(path));
      setNotice("Đã ghi nhận thanh toán và báo Sale phụ trách.");
    } catch (e) { setError((e as Error).message); }
    finally { setBusy(false); }
  }
  const needsHandover = !!items?.some(row => row.fromHandover);
  const handoverDate = items?.find(row => row.handoverDate)?.handoverDate ?? null;
  return <Dialog open onOpenChange={open => { if (!open && !busy) close(); }}>
    <DialogContent className="max-h-[90vh] overflow-y-auto">
      <DialogHeader><DialogTitle>Kiểm tra thanh toán</DialogTitle>
        <DialogDescription>{entry.code} · Phiên bản {entry.versionNo}</DialogDescription>
      </DialogHeader>
      {error && <p role="alert" className={ui.error}>{error}</p>}
      {notice && <p role="status">{notice}</p>}
      {!items && !error && <p role="status">Đang tải lịch thanh toán…</p>}
      {items?.length === 0 && <p>Chưa có lịch thanh toán.</p>}
      {!!items?.length && <fieldset disabled={busy} className="grid max-h-[50vh] gap-3 overflow-auto">
        <legend>Chọn đợt đã đối chiếu</legend>
        {items.map((row, index) => <label key={row.id} className={ui.card}>
          <input type="radio" name="payment-installment" disabled={row.paid}
            checked={selected === row.id} onChange={() => setSelected(row.id)}/> <strong>{row.title || `Đợt ${index + 1}`}</strong>
          <p>{money(row.amount)} ₫ · Hạn {row.dueDate ? dayText(row.dueDate) : "chưa xác định"}</p>
          <p><PaymentStateBadge state={row.state} daysOverdue={row.daysOverdue}/>{row.paid && row.paidAt && ` ${dateTime(row.paidAt)}`}</p>
        </label>)}
      </fieldset>}
      {!!items?.some(row => !row.paid) && <button type="button" disabled={!selected || busy} className={ui.primaryButton}
        onClick={() => void confirm()}>{busy ? "Đang xác nhận…" : "Xác nhận và báo Sale"}</button>}
      {needsHandover && <div className="grid gap-2 border-t border-border pt-3"><p>Ngày bàn giao/nghiệm thu: <strong>{handoverDate ? dayText(handoverDate) : "chưa ghi nhận"}</strong></p>
        <HandoverForm documentId={entry.documentId} versionId={entry.versionId} current={handoverDate} onSaved={async () => {
          setNotice(""); setItems(await internalApi<Installment[]>(path)); setNotice("Đã lưu ngày bàn giao và tính lại hạn thanh toán."); }}/></div>}
    </DialogContent>
  </Dialog>;
}

function SignedPdf({ entry, close }: { entry: Entry; close: () => void }) {
  const [url, setUrl] = useState("");
  const [error, setError] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    let fileUrl = "";
    async function open() {
      try {
        const response = await fetch(`/api/internal/signed-contracts/${entry.documentId}/versions/${entry.versionId}/pdf`, {
          cache: "no-store", signal: controller.signal,
        });
        if (!response.ok) {
          const body = await response.json().catch(() => null);
          throw new Error(body?.message || "Không mở được tệp PDF của phiên bản này.");
        }
        if (!response.headers.get("content-type")?.startsWith("application/pdf")) throw new Error("Máy chủ chưa trả về tệp PDF.");
        const blob = await response.blob();
        if (controller.signal.aborted) return;
        fileUrl = URL.createObjectURL(blob);
        setUrl(fileUrl);
      } catch (e) { if (!controller.signal.aborted) setError((e as Error).message); }
    }
    void open();
    return () => { controller.abort(); if (fileUrl) URL.revokeObjectURL(fileUrl); };
  }, [entry]);
  return <Dialog open onOpenChange={open => { if (!open) close(); }}>
    <DialogContent className="w-[95vw] sm:max-w-6xl">
      <DialogHeader><DialogTitle>{entry.name}</DialogTitle>
        <DialogDescription>{entry.code} · Phiên bản {entry.versionNo} · {entry.customerName}</DialogDescription>
      </DialogHeader>
      {error ? <p className={ui.error} role="alert">{error}</p> : url ? <>
        <iframe title="Bản PDF đã ký của hai bên" src={url} className="h-[65vh] w-full rounded border"/>
        <a className={ui.primaryButton} download={`${entry.code || entry.documentId}-v${entry.versionNo}-da-ky.pdf`} href={url}>Tải PDF</a>
      </> : <p role="status">Đang mở bản đã ký…</p>}
    </DialogContent>
  </Dialog>;
}

export default function SignedContractsPage() {
  return <Suspense fallback={<p role="status">Đang tải hợp đồng…</p>}><SignedContracts/></Suspense>;
}

function SignedContracts() {
  const documentId = useSearchParams().get("documentId");
  return <SignedContractsTable key={documentId} documentId={documentId}/>;
}

function SignedContractsTable({ documentId }: { documentId: string | null }) {
  const { canCheck, permissions } = useInternalUser();
  const [search, setSearch] = useState("");
  const [page, setPage] = useState(1);
  const [method, setMethod] = useState("");
  type Column = "name" | "customer" | "employee" | "version" | "signed";
  const [sort, setSort] = useState<SortState<Column>>({ key: "signed", dir: "desc" });
  const sortBy = (key: Column, firstDir: "asc" | "desc" = "asc") => { setPage(1); setSort(old => old.key === key ? { key, dir: old.dir === "asc" ? "desc" : "asc" } : { key, dir: firstDir }); };
  const [result, setResult] = useState<Page | null>(null);
  const [error, setError] = useState("");
  const [selected, setSelected] = useState<Entry | null>(null);
  const [paymentEntry, setPaymentEntry] = useState<Entry | null>(null);
  const [refresh, setRefresh] = useState(0);
  useEffect(() => onNotificationRefresh(() => setRefresh(n => n + 1)), []);
  useEffect(() => {
    let active = true;
    setResult(null); setError("");
    const timer = setTimeout(() => {
      const params = new URLSearchParams({ page: String(page), search: search.trim() });
      if (documentId) params.set("documentId", documentId);
      if (method) params.set("method", method);
      params.set("sort", sort.key); params.set("desc", String(sort.dir === "desc"));
      void internalApi<Page>(`/signed-contracts?${params}`).then(data => { if (active) setResult(data); })
        .catch(e => { if (active) setError(e.message); });
    }, 200);
    return () => { active = false; clearTimeout(timer); };
  }, [search, page, refresh, documentId, method, sort]);
  return <main className={s.page}>
    <div className={s.titleRow}><div><span className={s.eyebrow}>Hợp đồng</span><h1>Hợp đồng đã ký</h1><p className={s.muted}>Bản đã ký của từng hợp đồng, cách ký và tình trạng thanh toán.</p></div></div>
    <section className={ui.card}>
      <div className={s.toolbar}>{documentId ? <Link href="/workspace/contracts/signed">Xem tất cả hợp đồng đã ký</Link> : <input className={ui.field} type="search" aria-label="Tìm hợp đồng đã ký"
        placeholder="Tìm theo số hợp đồng, tên hợp đồng hoặc khách hàng…" value={search}
        onChange={e => { setSearch(e.target.value); setPage(1); }}/>}
        {!documentId && <select aria-label="Lọc cách ký" className={ui.field} style={{ maxWidth: 220 }} value={method} onChange={e => { setMethod(e.target.value); setPage(1); }}>
          <option value="">Ký điện tử và ký giấy</option><option value="ELECTRONIC">Ký điện tử</option><option value="PAPER">Ký giấy, đóng dấu</option></select>}</div>
      {error ? <p role="alert" className={ui.error}>{error}</p> : !result ? <p className={s.empty}>Đang tải hợp đồng…</p>
        : result.items.length === 0 ? <div className={s.empty}><strong>{search || method ? "Không tìm thấy hợp đồng phù hợp" : "Chưa có hợp đồng đã ký"}</strong><p>{search || method ? "Thử đổi từ khóa hoặc bộ lọc." : "Hợp đồng ký xong sẽ xuất hiện tại đây."}</p></div>
        : <div className={s.tableWrap}><table className={s.table}><thead><tr><SortHeader label="Hợp đồng" column="name" sort={sort} onSort={sortBy}/><SortHeader label="Khách hàng" column="customer" sort={sort} onSort={sortBy}/><SortHeader label="Phụ trách" column="employee" sort={sort} onSort={sortBy}/><SortHeader label="Phiên bản" column="version" sort={sort} onSort={sortBy} firstDir="desc"/><SortHeader label="Ký hoàn tất" column="signed" sort={sort} onSort={sortBy} firstDir="desc"/><th>Thanh toán</th><th><span className="sr-only">Thao tác</span></th></tr></thead>
          <tbody>{result.items.map(row => <tr key={row.versionId}><td><strong>{row.name}</strong><div className={s.muted}>{row.code}</div></td>
            <td>{row.customerName}</td><td>{row.employeeName}</td><td>v{row.versionNo}</td><td>{row.signedAt ? dateTime(row.signedAt) : "—"}</td>
            <td><span className={s.badge}>{paymentLabel(row.payment)}</span>
              {canCheck && row.payment.total > 0 && <div><button type="button" className={ui.secondaryButton} onClick={() => setPaymentEntry(row)}>Kiểm tra thanh toán</button></div>}</td>
            <td>{row.paperSigned ? (permissions.includes("contract.signed_evidence.view")
              ? <Link className={ui.secondaryButton} href={`/workspace/signed-contracts/${row.documentId}`}>Mở hồ sơ ký giấy</Link>
              : <span className={s.muted}>Đã xác nhận bản ký giấy</span>)
              : <><button className={ui.secondaryButton} onClick={() => setSelected(row)}>Xem bản đã ký</button>
                {(row.hasPaperCopy || row.canAddPaperCopy) && permissions.includes("contract.signed_evidence.view")
                  && <div><Link className={ui.secondaryButton} href={`/workspace/signed-contracts/${row.documentId}`}>
                    {row.hasPaperCopy ? "Mở bản đóng dấu" : "Tải bản đóng dấu"}</Link></div>}</>}</td></tr>)}</tbody></table></div>}
      {!!result && <ListPager page={page} pageSize={10} total={result.total} onPage={setPage} label="hợp đồng"/>}
    </section>
    {selected && <SignedPdf entry={selected} close={() => setSelected(null)}/>}
    {paymentEntry && <PaymentDialog entry={paymentEntry} close={() => setPaymentEntry(null)} onSaved={() => setRefresh(n => n + 1)}/>}
  </main>;
}
