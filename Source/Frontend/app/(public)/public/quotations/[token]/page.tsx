"use client";

import { useEffect, useState } from "react";
import { useParams } from "next/navigation";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { quotationApi, type PublicQuotation } from "@/services/quotations-api";

function getErrorMessage(error: unknown): string | null {
  if (!error || typeof error !== "object" || !("response" in error)) return null;
  const response = error.response;
  if (!response || typeof response !== "object" || !("data" in response)) return null;
  const data = response.data;
  if (!data || typeof data !== "object" || !("message" in data)) return null;
  return typeof data.message === "string" ? data.message : null;
}

export default function PublicQuotationReviewPage() {
  const { token } = useParams<{ token: string }>();
  const [quotation, setQuotation] = useState<PublicQuotation | null>(null);
  const [reason, setReason] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [responding, setResponding] = useState(false);

  useEffect(() => {
    let active = true;
    quotationApi.getPublic(token).then((value) => { if (active) setQuotation(value); })
      .catch((requestError: unknown) => {
        if (active) setError(getErrorMessage(requestError) ?? "Liên kết báo giá không hợp lệ, đã hết hạn hoặc bị thu hồi.");
      }).finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, [token]);

  const respond = async (choice: "Accepted" | "Rejected") => {
    const label = choice === "Accepted" ? "đồng ý báo giá" : "từ chối báo giá";
    if (!window.confirm(`Bạn xác nhận ${label}? Phản hồi này áp dụng cho báo giá đang xem và không phải chữ ký hợp đồng.`)) return;
    setResponding(true);
    try {
      await quotationApi.respond(token, choice, reason.trim() || undefined);
      setMessage(choice === "Accepted" ? "Bạn đã đồng ý báo giá. Nhân viên sẽ tiếp tục quy trình hợp đồng nếu phù hợp." : "Đã ghi nhận phản hồi từ chối báo giá.");
      setQuotation((current) => current ? { ...current, status: choice } : current);
    } catch (requestError: unknown) {
      setError(getErrorMessage(requestError) ?? "Không thể ghi nhận phản hồi. Liên kết có thể đã hết hạn hoặc đã được phản hồi.");
    } finally { setResponding(false); }
  };

  const money = (value: number) => new Intl.NumberFormat("vi-VN", { style: "currency", currency: quotation?.currencyCode ?? "VND", maximumFractionDigits: quotation?.currencyCode === "VND" ? 0 : 2 }).format(value);
  const columns = quotation?.columns?.length ? quotation.columns : [
    { key: "product", label: "Sản phẩm - Mã" }, { key: "description", label: "Diễn giải" },
    { key: "unit", label: "ĐVT" }, { key: "quantity", label: "SL" },
    { key: "unitPrice", label: "Đơn giá" }, { key: "lineTotal", label: "Thành tiền" },
  ];
  const sections = quotation?.sections?.length ? quotation.sections : [{ key: "legacy", title: "Chi tiết báo giá", columns }];
  const itemCell = (item: PublicQuotation["items"][number], key: string) => {
    switch (key) {
      case "product": return <>{item.name}{item.productCode && <small className="block text-muted-foreground">Mã: {item.productCode}</small>}</>;
      case "description": return item.description;
      case "unit": return item.unit;
      case "quantity": return item.quantity;
      case "unitPrice": return money(item.unitPrice);
      case "lineTotal": return money(item.quantity * item.unitPrice);
      case "taxRate": return item.taxRate === 0 ? "Không chịu thuế" : `${item.taxRate}%`;
      case "discountAmount": return money(item.discountAmount);
      default: return item.columnValues?.[key] ?? "";
    }
  };
  const canRespond = quotation && ["Sent", "Viewed"].includes(quotation.status);

  return <main className="min-h-screen bg-muted/30 px-4 py-10"><div className="mx-auto max-w-4xl space-y-5">
    <header><p className="text-sm text-muted-foreground">ConTrack · Báo giá gửi khách</p><h1 className="text-2xl font-semibold">Xem và phản hồi báo giá</h1><p className="mt-1 text-sm">Bạn không cần đăng nhập. Việc đồng ý báo giá không phải là ký hợp đồng.</p></header>
    {loading && <p role="status">Đang tải báo giá…</p>}
    {error && <Card><CardContent className="py-6"><p role="alert">{error}</p></CardContent></Card>}
    {message && <Card><CardContent className="py-6"><p role="status">{message}</p></CardContent></Card>}
    {quotation && <Card><CardHeader><CardTitle>{quotation.title}</CardTitle><p className="text-sm text-muted-foreground">Số {quotation.number} · Trạng thái {quotation.status}</p>{quotation.customerName && <p className="text-sm">Khách hàng: {quotation.customerName}</p>}</CardHeader><CardContent className="space-y-5">
      {quotation.description && <p className="whitespace-pre-wrap">{quotation.description}</p>}
      <div className="space-y-5">{sections.map(section => <section key={section.key}><h2 className="mb-2 font-semibold">{section.title}</h2><div className="overflow-x-auto"><table className="w-full min-w-[760px] text-sm"><thead><tr className="border-b text-left">{section.columns.map(column => <th key={column.key} className="py-2 px-2">{column.label}</th>)}</tr></thead><tbody>{quotation.items.filter(item => item.sectionKey === section.key).map(item => <tr key={item.id} className="border-b">{section.columns.map(column => <td key={column.key} className="px-2 py-2 align-top">{itemCell(item, column.key)}</td>)}</tr>)}</tbody></table></div></section>)}</div>
      <div className="space-y-1 text-right text-sm"><p>Tạm tính: {money(quotation.subtotal)}</p><p>Giảm giá: {money(quotation.discountAmount)}</p><p>Thuế: {money(quotation.taxAmount)}</p><p className="text-lg font-semibold">Tổng cộng: {money(quotation.grandTotal)}</p></div>
      <p className="text-sm">Ngày phát hành: {new Date(quotation.issueDate).toLocaleDateString("vi-VN")} · Hiệu lực đến: {new Date(quotation.expirationDate).toLocaleDateString("vi-VN")}</p>
      {quotation.termsAndConditions && <section><h2 className="font-medium">Điều khoản</h2><p className="whitespace-pre-wrap text-sm">{quotation.termsAndConditions}</p></section>}
      {canRespond && !message && <div className="space-y-3 border-t pt-4"><label htmlFor="reason" className="text-sm font-medium">Lý do từ chối (tùy chọn)</label><Input id="reason" value={reason} onChange={(event) => setReason(event.target.value)} maxLength={1000} placeholder="Chỉ cần điền nếu bạn từ chối" /><div className="flex flex-wrap gap-3"><Button disabled={responding} onClick={() => void respond("Accepted")}>Đồng ý báo giá</Button><Button variant="outline" disabled={responding} onClick={() => void respond("Rejected")}>Từ chối</Button></div><p className="text-xs text-muted-foreground">Phản hồi sẽ được lưu cho báo giá này; hợp đồng, nếu được tạo, vẫn qua quy trình duyệt và ký riêng.</p></div>}
      {quotation.status === "Accepted" && <p role="status">Báo giá này đã được đồng ý.</p>}
      {quotation.status === "Rejected" && <p role="status">Báo giá này đã bị từ chối.</p>}
    </CardContent></Card>}
  </div></main>;
}
