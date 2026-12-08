"use client";

import { useEffect, useMemo, useState } from "react";
import Link from "next/link";
import { Copy, FilePlus2, FileSignature, RefreshCw, Search } from "lucide-react";
import { internalApi, InternalApiError } from "@/services/internal-api";
import { quotationApi, type Quotation } from "@/services/quotations-api";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "@/components/internal/workspace.module.css";

const labels: Record<string, string> = { Draft: "Nháp", Sent: "Đã gửi", Viewed: "Đã xem", Accepted: "Đồng ý", Rejected: "Từ chối", Expired: "Hết hạn" };
const money = (value: number, currency: string) => new Intl.NumberFormat("vi-VN", { style: "currency", currency, maximumFractionDigits: 0 }).format(value);
const date = (value: string) => new Date(value).toLocaleDateString("vi-VN");

export default function QuotationsPage() {
  const [rows, setRows] = useState<Quotation[]>([]);
  const [search, setSearch] = useState("");
  const [status, setStatus] = useState("all");
  const [busy, setBusy] = useState(true);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [reload, setReload] = useState(0);
  useEffect(() => {
    let active = true;
    setBusy(true); setError("");
    void quotationApi.list().then(data => { if (active) setRows(data); })
      .catch((e: unknown) => { if (active) setError(e instanceof InternalApiError ? e.message : "Không tải được danh sách báo giá."); })
      .finally(() => { if (active) setBusy(false); });
    return () => { active = false; };
  }, [reload]);
  const filtered = useMemo(() => rows.filter(q => (status === "all" || q.status === status)
    && `${q.number} ${q.title} ${q.customerName ?? ""}`.toLocaleLowerCase("vi").includes(search.trim().toLocaleLowerCase("vi"))), [rows, status, search]);
  const summary = useMemo(() => ({ total: rows.length, pending: rows.filter(q => ["Sent", "Viewed"].includes(q.status)).length,
    accepted: rows.filter(q => q.status === "Accepted").length }), [rows]);
  function duplicate(id: number) {
    window.location.assign(`/workspace/quotations/new?duplicateId=${id}`);
  }
  async function remove(id: number) {
    if (!window.confirm("Xóa bản Nháp hiện tại? Nếu báo giá có phiên bản trước, hệ thống sẽ giữ lịch sử và chuyển về bản đó. Nếu đây là phiên bản duy nhất, toàn bộ báo giá sẽ bị xóa.")) return;
    try { await quotationApi.removeDraft(id); setNotice("Đã xóa bản Nháp hiện tại. Lịch sử các phiên bản còn lại được giữ nguyên."); setReload(v => v + 1); }
    catch (e) { setError(e instanceof Error ? e.message : "Không thể xóa báo giá."); }
  }
  return <main className={s.page}>
    <div className={s.titleRow}><div><span className={s.eyebrow}>Kinh doanh</span><h1>Báo giá</h1><p className={s.muted}>Tạo báo giá, gửi khách xem qua liên kết và theo dõi phản hồi.</p></div>
      <Link href="/workspace/quotations/new" className={ui.primaryButton}><FilePlus2 size={17}/> Tạo báo giá</Link></div>
    <section className={s.stats} aria-label="Tổng quan báo giá">
      <div className={s.stat}><FileSignature/><div><strong>{summary.total}</strong><span className={s.muted}>Tổng báo giá</span></div></div>
      <div className={s.stat}><RefreshCw/><div><strong>{summary.pending}</strong><span className={s.muted}>Chờ khách phản hồi</span></div></div>
      <div className={s.stat}><Copy/><div><strong>{summary.accepted}</strong><span className={s.muted}>Khách đã đồng ý</span></div></div>
    </section>
    {error && <p role="alert" className={ui.error}>{error}</p>}
    {notice && <p role="status" className={ui.notice}>{notice}</p>}
    <section className={ui.card}>
      <div className={s.toolbar}><label className="flex min-w-[240px] flex-1 items-center gap-2"><Search size={16}/><input value={search} onChange={e => setSearch(e.target.value)} placeholder="Tìm số báo giá, tiêu đề, khách hàng" aria-label="Tìm báo giá"/></label>
        <select value={status} onChange={e => setStatus(e.target.value)} aria-label="Lọc theo trạng thái"><option value="all">Tất cả trạng thái</option>{Object.entries(labels).map(([key, label]) => <option key={key} value={key}>{label}</option>)}</select>
        <button className={ui.secondaryButton} onClick={() => setReload(v => v + 1)} disabled={busy}><RefreshCw size={15}/> Tải lại</button></div>
      {busy ? <p className={s.empty}>Đang tải báo giá…</p> : filtered.length === 0 ? <div className={s.empty}><FileSignature size={38}/><strong>{rows.length ? "Không tìm thấy báo giá phù hợp" : "Chưa có báo giá"}</strong><p>Tạo báo giá đầu tiên để gửi khách xem.</p></div> :
        <div className={s.tableWrap}><table className={s.table}><thead><tr><th>Số báo giá</th><th>Khách hàng</th><th>Trạng thái</th><th>Giá trị</th><th>Hiệu lực đến</th><th><span className="sr-only">Thao tác</span></th></tr></thead><tbody>
          {filtered.map(q => <tr key={q.id}><td><Link href={`/workspace/quotations/${q.id}`}>{q.number}</Link><div className={s.muted} style={{ marginTop: 4 }}>{q.title} · v{q.versionNumber}</div></td><td>{q.customerName ?? q.customerId}</td><td><span className={`${s.badge} ${q.status === "Rejected" || q.status === "Expired" ? s.warning : ""}`}>{labels[q.status] ?? q.status}</span></td><td>{money(q.grandTotal, q.currencyCode)}</td><td>{date(q.expirationDate)}</td><td className="whitespace-nowrap"><button className={ui.secondaryButton} onClick={() => void duplicate(q.id)} aria-label={`Nhân bản ${q.number}`}><Copy size={14}/></button>{q.status === "Draft" && <button className="ml-2 text-destructive" onClick={() => void remove(q.id)}>Xóa nháp</button>}</td></tr>)}
        </tbody></table></div>}
    </section>
  </main>;
}
