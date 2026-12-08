"use client";

import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { ArrowLeft, Copy, Download, FilePlus2, RefreshCw, Send, XCircle } from "lucide-react";
import { InternalApiError } from "@/services/internal-api";
import { quotationApi, type Quotation, type ShareResult } from "@/services/quotations-api";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "@/components/internal/workspace.module.css";

const statusLabels: Record<string, string> = { Draft: "Nháp", Sent: "Đã gửi", Viewed: "Đã xem", Accepted: "Đồng ý", Rejected: "Từ chối", Expired: "Hết hạn" };
const money = (value: number, currency: string) => new Intl.NumberFormat("vi-VN", { style: "currency", currency, maximumFractionDigits: currency === "VND" ? 0 : 2 }).format(value);
const dateTime = (value: string | null) => value ? new Date(value).toLocaleString("vi-VN") : "—";

export default function QuotationDetailPage() {
  const params = useParams<{ id: string }>(); const router = useRouter();
  const id = Number(params.id);
  const [quotation, setQuotation] = useState<Quotation | null>(null);
  const [history, setHistory] = useState<Quotation[]>([]);
  const [share, setShare] = useState<ShareResult | null>(null);
  const [duplicateCreated, setDuplicateCreated] = useState(false);
  const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  const reload = useCallback(async () => {
    const [q, versions] = await Promise.all([quotationApi.get(id), quotationApi.history(id)]);
    setQuotation(q); setHistory(versions);
  }, [id]);
  useEffect(() => { let active = true; void Promise.all([quotationApi.get(id), quotationApi.history(id)]).then(([q, versions]) => { if (active) { setQuotation(q); setHistory(versions); } })
    .catch((e: unknown) => { if (active) setError(e instanceof InternalApiError ? e.message : "Không tải được báo giá."); }); return () => { active = false; }; }, [id]);
  useEffect(() => { setDuplicateCreated(new URLSearchParams(window.location.search).get("created") === "duplicate"); }, []);

  async function run(action: () => Promise<unknown>, success?: ShareResult) {
    setBusy(true); setError("");
    try { await action(); if (success) setShare(success); await reload(); }
    catch (e) { setError(e instanceof InternalApiError ? e.message : e instanceof Error ? e.message : "Không hoàn tất được thao tác."); }
    finally { setBusy(false); }
  }
  async function shareQuotation(retry: boolean) {
    setBusy(true); setError("");
    try {
      const result = retry ? await quotationApi.retrySend(id) : await quotationApi.send(id);
      setShare(result); await navigator.clipboard.writeText(result.accessUrl); await reload();
    } catch (e) { setError(e instanceof InternalApiError ? e.message : e instanceof Error ? e.message : "Không gửi được báo giá."); }
    finally { setBusy(false); }
  }
  async function exportFile(format: "docx" | "xlsx") {
    setBusy(true); setError("");
    try { const blob = await quotationApi.export(id, format); const url = URL.createObjectURL(blob); const anchor = document.createElement("a"); anchor.href = url; anchor.download = `${quotation?.number ?? "quotation"}.${format}`; anchor.click(); URL.revokeObjectURL(url); }
    catch (e) { setError(e instanceof Error ? e.message : "Không tải được tệp báo giá."); }
    finally { setBusy(false); }
  }
  function itemCell(item: Quotation["items"][number], key: string) {
    switch (key) {
      case "product": return <><strong>{item.name}</strong>{item.productCode && <div className={s.muted}>Mã: {item.productCode}</div>}</>;
      case "description": return item.description;
      case "unit": return item.unit;
      case "quantity": return item.quantity;
      case "unitPrice": return money(item.unitPrice, quotation?.currencyCode ?? "VND");
      case "lineTotal": return money(item.quantity * item.unitPrice, quotation?.currencyCode ?? "VND");
      case "taxRate": return item.taxRate === 0 ? "Không chịu thuế" : `${item.taxRate}%`;
      case "discountAmount": return money(item.discountAmount, quotation?.currencyCode ?? "VND");
      default: return item.columnValues?.[key] ?? "";
    }
  }
  if (!quotation) return <main className={s.page}>{error ? <p role="alert" className={ui.error}>{error}</p> : <p className={s.empty}>Đang tải báo giá…</p>}</main>;
  const displayColumns = quotation.columns?.length ? quotation.columns : [
    { key: "product", label: "Sản phẩm - Mã" }, { key: "description", label: "Diễn giải" },
    { key: "unit", label: "ĐVT" }, { key: "quantity", label: "SL" },
    { key: "unitPrice", label: "Đơn giá" }, { key: "lineTotal", label: "Thành tiền" },
  ];
  const displaySections = quotation.sections?.length ? quotation.sections : [{ key: "legacy", title: "Chi tiết báo giá", columns: displayColumns }];
  return <main className={s.page}>
    <div className={s.titleRow}><div><span className={s.eyebrow}>{quotation.number} · Phiên bản {quotation.versionNumber}</span><h1>{quotation.title}</h1><p className={s.muted}>Khách hàng: {quotation.customerName ?? quotation.customerId} · Trạng thái: <strong>{statusLabels[quotation.status]}</strong></p></div><Link href="/workspace/quotations" className={ui.secondaryButton}><ArrowLeft size={16}/> Danh sách</Link></div>
    {error && <p role="alert" className={ui.error}>{error}</p>}
    {duplicateCreated && <p role="status" className={ui.notice}>Đã nhân bản báo giá thành công cho khách hàng <strong>{quotation.customerName ?? quotation.customerId}</strong>. Bản sao đã được tạo ở trạng thái Nháp và bạn có thể xem lại trước khi gửi.</p>}
    {quotation.status === "Rejected" && <p role="status" className={`${s.muted} mb-4`}>Khách hàng đã từ chối phiên bản này. Tạo bản chỉnh sửa để mở một bản nháp mới, cập nhật nội dung rồi gửi lại; phản hồi của khách hàng vẫn được lưu trong lịch sử phiên bản.</p>}
    {share && <section className={`${ui.card} ${s.section} mb-5`}><strong>Đã tạo liên kết báo giá</strong><p className={s.muted}>Email: {share.deliveryStatus === "Delivered" ? "đã gửi" : `chưa gửi được${share.deliveryError ? ` — ${share.deliveryError}` : ""}`}. Liên kết đã được chép vào clipboard.</p><div className="mt-2 flex flex-wrap gap-2"><input className={ui.field} readOnly value={share.accessUrl}/><button className={ui.secondaryButton} onClick={() => void navigator.clipboard.writeText(share.accessUrl)}><Copy size={15}/> Chép liên kết</button></div></section>}
    <section className={`${ui.card} ${s.section} mb-5`}><div className="flex flex-wrap gap-2">
      {quotation.status === "Draft" && <><Link className={ui.secondaryButton} href={`/workspace/quotations/new?id=${quotation.id}`}>Sửa nháp</Link><button className={ui.primaryButton} disabled={busy} onClick={() => void shareQuotation(false)}><Send size={15}/> Gửi khách</button></>}
      {["Sent", "Viewed"].includes(quotation.status) && <><button className={ui.primaryButton} disabled={busy} onClick={() => void shareQuotation(true)}><Send size={15}/> Gửi lại liên kết</button>{quotation.accessLinkActive && <button className={ui.secondaryButton} disabled={busy} onClick={() => void run(() => quotationApi.revoke(id))}><XCircle size={15}/> Thu hồi liên kết</button>}</>}
      <button className={ui.secondaryButton} disabled={busy} onClick={() => router.push(`/workspace/quotations/new?duplicateId=${id}`)}><Copy size={15}/> Nhân bản</button>
      {!["Draft", "Expired"].includes(quotation.status) && <button className={ui.secondaryButton} disabled={busy} onClick={() => void run(() => quotationApi.createVersion(id))}><FilePlus2 size={15}/> {quotation.status === "Rejected" ? " Tạo bản chỉnh sửa" : " Tạo phiên bản mới"}</button>}
      <button className={ui.secondaryButton} disabled={busy} onClick={() => void exportFile("docx")}><Download size={15}/> Word</button><button className={ui.secondaryButton} disabled={busy} onClick={() => void exportFile("xlsx")}><Download size={15}/> Excel</button>
      <button className={ui.secondaryButton} disabled={busy} onClick={() => void reload()}><RefreshCw size={15}/> Làm mới</button>
    </div></section>
    {quotation.status === "Accepted" && !quotation.relatedContractId && <section className={`${ui.card} ${s.section} mb-5`}><h2>Tiếp tục lập hợp đồng</h2><p className={s.muted}>Báo giá đã được khách đồng ý. Bạn có thể bắt đầu hợp đồng nháp từ nội dung này; bước này không tự ký hợp đồng.</p><Link className={ui.primaryButton} href={`/workspace/contracts/drafts/new?quotationId=${quotation.id}`}><FilePlus2 size={15}/> Tạo hợp đồng nháp</Link></section>}
    {quotation.relatedContractId && <section className={`${ui.card} ${s.section} mb-5`}><h2>Hợp đồng liên quan</h2><Link href={`/workspace/contracts/drafts/${quotation.relatedContractId}`}>Mở hợp đồng nháp</Link></section>}
    <div className="grid gap-5 xl:grid-cols-[minmax(0,1.5fr)_minmax(280px,.65fr)]">
      <section className={`${ui.card} ${s.section}`}><h2>Chi tiết báo giá</h2><p>{quotation.description}</p><div className={s.quotationSections}>{displaySections.map(section => <article className={s.quotationTableSection} key={section.key}><h3>{section.title}</h3><div className={s.tableWrap}><table className={s.table}><thead><tr>{section.columns.map(column => <th key={column.key}>{column.label}</th>)}</tr></thead><tbody>{quotation.items.filter(item => item.sectionKey === section.key).map(item => <tr key={item.id}>{section.columns.map(column => <td key={column.key}>{itemCell(item, column.key)}</td>)}</tr>)}</tbody></table></div></article>)}</div>
        <div className={s.totals}><div><span>Tạm tính</span><strong>{money(quotation.subtotal, quotation.currencyCode)}</strong></div><div><span>Chiết khấu</span><strong>− {money(quotation.discountAmount, quotation.currencyCode)}</strong></div><div><span>Thuế</span><strong>{money(quotation.taxAmount, quotation.currencyCode)}</strong></div><div><span>Tổng cộng</span><strong>{money(quotation.grandTotal, quotation.currencyCode)}</strong></div></div>
        {quotation.termsAndConditions && <div className="mt-6"><h2>Điều khoản</h2><p className="whitespace-pre-wrap">{quotation.termsAndConditions}</p></div>}
      </section>
      <aside className="grid content-start gap-5"><section className={`${ui.card} ${s.section}`}><h2>Khách phản hồi</h2><p><strong>{quotation.customerResponse ? statusLabels[quotation.customerResponse] ?? quotation.customerResponse : "Chưa phản hồi"}</strong></p>{quotation.customerResponseReason && <p className="whitespace-pre-wrap">{quotation.customerResponseReason}</p>}<p className={s.muted}>Phản hồi: {dateTime(quotation.respondedAtUtc)}</p><p className={s.muted}>Đã gửi: {dateTime(quotation.sentAtUtc)}</p><p className={s.muted}>Đã xem: {dateTime(quotation.viewedAtUtc)}</p><p className={s.muted}>Hiệu lực đến: {new Date(quotation.expirationDate).toLocaleDateString("vi-VN")}</p></section>
        {quotation.internalNotes && <section className={`${ui.card} ${s.section}`}><h2>Ghi chú nội bộ</h2><p className="whitespace-pre-wrap">{quotation.internalNotes}</p></section>}
        <section className={`${ui.card} ${s.section}`}><h2>Lịch sử phiên bản</h2><div className="grid gap-3">{history.map(version => <div className="flex items-center justify-between gap-3 border-b pb-2" key={version.versionId}><span>v{version.versionNumber} · {statusLabels[version.status]}</span><span className={s.muted}>{dateTime(version.sentAtUtc ?? version.createdAtUtc)}</span></div>)}</div></section>
      </aside>
    </div>
  </main>;
}
