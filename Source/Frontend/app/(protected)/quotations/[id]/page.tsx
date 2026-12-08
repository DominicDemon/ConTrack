"use client";

import { Fragment, useEffect, useState } from "react";
import { useParams, useRouter } from "next/navigation";
import { Header } from "@/components/ui/custom/header";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { toast } from "@/components/ui/sonner";
import { quotationApi, type QuotationResponseDto } from "@/services/quotations-api";

const money = (value: number, currency: string) => new Intl.NumberFormat("vi-VN", { style: "currency", currency, maximumFractionDigits: currency === "VND" ? 0 : 2 }).format(value);

function downloadFile(response: Blob | { data: Blob }, filename: string) {
  const blob = response instanceof Blob ? response : response.data;
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = filename;
  anchor.click();
  URL.revokeObjectURL(url);
}

export default function QuotationDetailsPage() {
  const params = useParams<{ id: string }>();
  const router = useRouter();
  const id = Number(params.id);
  const [quotation, setQuotation] = useState<QuotationResponseDto | null>(null);
  const [versions, setVersions] = useState<QuotationResponseDto[]>([]);
  const [loading, setLoading] = useState(true);
  const columns = quotation?.columns?.length ? quotation.columns : [
    { key: "product", label: "Sản phẩm - Mã" }, { key: "description", label: "Diễn giải" },
    { key: "unit", label: "ĐVT" }, { key: "quantity", label: "SL" },
    { key: "unitPrice", label: "Đơn giá" }, { key: "lineTotal", label: "Thành tiền" },
  ];
  const itemCell = (item: QuotationResponseDto["items"][number], key: string) => {
    switch (key) {
      case "product": return <>{item.name}{item.productCode && <small className="block text-muted-foreground">Mã: {item.productCode}</small>}</>;
      case "description": return item.description;
      case "unit": return item.unit;
      case "quantity": return item.quantity;
      case "unitPrice": return money(item.unitPrice, quotation?.currencyCode ?? "VND");
      case "lineTotal": return money(item.quantity * item.unitPrice, quotation?.currencyCode ?? "VND");
      case "taxRate": return item.taxRate === 0 ? "Không chịu thuế" : `${item.taxRate}%`;
      case "discountAmount": return money(item.discountAmount, quotation?.currencyCode ?? "VND");
      default: return item.columnValues?.[key] ?? "";
    }
  };

  const refresh = async () => {
    const [current, history] = await Promise.all([quotationApi.getById(id), quotationApi.getVersions(id)]);
    setQuotation(current);
    setVersions(history);
  };

  useEffect(() => {
    let active = true;
    Promise.all([quotationApi.getById(id), quotationApi.getVersions(id)]).then(([current, history]) => {
      if (!active) return;
      setQuotation(current);
      setVersions(history);
    }).catch(() => toast.error("Không tải được thông tin báo giá.")).finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, [id]);

  const share = async () => {
    try {
      const result = await quotationApi.share(id);
      await navigator.clipboard.writeText(result.accessUrl);
      if (result.deliveryStatus === "Delivered") toast.success("Đã gửi email cho khách hàng và sao chép liên kết.");
      else toast.error("Email chưa gửi được; liên kết đã sao chép để bạn gửi thủ công.");
      await refresh();
    } catch { toast.error("Không thể gửi báo giá. Hãy kiểm tra ngày hiệu lực."); }
  };
  const retrySend = async () => {
    try {
      const result = await quotationApi.retrySend(id);
      await navigator.clipboard.writeText(result.accessUrl);
      if (result.deliveryStatus === "Delivered") toast.success("Đã gửi lại email báo giá.");
      else toast.error("Gửi email vẫn thất bại; liên kết mới đã sao chép để gửi thủ công.");
      await refresh();
    } catch { toast.error("Không thể gửi lại báo giá."); }
  };
  const duplicate = async () => {
    try { const copy = await quotationApi.duplicate(id); router.push(`/quotations/${copy.id}`); }
    catch { toast.error("Không thể nhân bản báo giá."); }
  };
  const createVersion = async () => {
    try { await quotationApi.createVersion(id); await refresh(); toast.success("Đã tạo phiên bản nháp mới."); }
    catch { toast.error("Không thể tạo phiên bản mới."); }
  };
  const revoke = async () => {
    try { await quotationApi.revoke(id); await refresh(); toast.success("Đã thu hồi liên kết."); }
    catch { toast.error("Không thể thu hồi liên kết."); }
  };
  const exportFile = async (format: "docx" | "xlsx") => {
    try {
      const result = format === "docx" ? await quotationApi.exportDocx(id) : await quotationApi.exportXlsx(id);
      downloadFile(result as Blob | { data: Blob }, `${quotation?.quotationNo ?? "quotation"}.${format}`);
    } catch { toast.error("Không thể xuất tài liệu."); }
  };

  return <>
    <Header />
    <main className="mx-auto max-w-5xl space-y-5 p-4 lg:p-10">
      {loading && <p role="status">Đang tải báo giá…</p>}
      {!loading && !quotation && <p role="alert">Không tìm thấy báo giá.</p>}
      {quotation && <>
        <div className="flex flex-wrap items-start justify-between gap-4"><div><p className="text-sm text-muted-foreground">{quotation.quotationNo} · Phiên bản {quotation.versionNumber}</p><h1 className="text-2xl font-semibold">{quotation.title}</h1><p className="mt-1">Khách hàng: {quotation.customerName || `KH-${quotation.customerId}`} · Trạng thái: <strong>{quotation.status}</strong></p></div><Button variant="outline" onClick={() => router.push("/quotations")}>Danh sách báo giá</Button></div>
        <Card><CardHeader><CardTitle>Chi tiết báo giá</CardTitle></CardHeader><CardContent className="space-y-4">
          {quotation.description && <p className="whitespace-pre-wrap">{quotation.description}</p>}
          <div className="overflow-x-auto"><table className="w-full min-w-[760px] text-sm"><thead><tr className="border-b text-left">{columns.map(column => <th key={column.key} className="px-2 py-2">{column.label}</th>)}</tr></thead><tbody>{quotation.items.map((item, index) => <Fragment key={item.id}>{item.groupName && (!index || quotation.items[index - 1]?.groupName !== item.groupName) && <tr><td colSpan={columns.length} className="bg-muted/50 px-2 py-2 font-semibold">{item.groupName}</td></tr>}<tr className="border-b">{columns.map(column => <td key={column.key} className="px-2 py-2 align-top">{itemCell(item, column.key)}</td>)}</tr></Fragment>)}</tbody></table></div>
          <div className="space-y-1 text-right text-sm"><p>Tạm tính: {money(quotation.subtotal, quotation.currencyCode)}</p><p>Giảm giá: {money(quotation.discountAmount, quotation.currencyCode)}</p><p>Thuế: {money(quotation.taxAmount, quotation.currencyCode)}</p><p className="text-lg font-semibold">Tổng cộng: {money(quotation.grandTotal, quotation.currencyCode)}</p></div>
          <p className="text-sm">Hiệu lực đến: {new Date(quotation.expirationDate).toLocaleDateString("vi-VN")}</p>
          {quotation.termsAndConditions && <div><h2 className="font-medium">Điều khoản</h2><p className="whitespace-pre-wrap text-sm">{quotation.termsAndConditions}</p></div>}
          {quotation.internalNotes && <div className="rounded-md bg-muted p-3"><h2 className="font-medium">Ghi chú nội bộ</h2><p className="whitespace-pre-wrap text-sm">{quotation.internalNotes}</p></div>}
          {quotation.customerResponse && <p role="status">Khách đã {quotation.customerResponse === "Accepted" ? "đồng ý" : "từ chối"} lúc {quotation.respondedAtUtc ? new Date(quotation.respondedAtUtc).toLocaleString("vi-VN") : ""}{quotation.customerResponseReason ? ` · Lý do: ${quotation.customerResponseReason}` : ""}</p>}
          {quotation.emailDeliveryStatus === "Failed" && <p role="alert">Gửi email thất bại: {quotation.emailDeliveryError ?? "Không rõ nguyên nhân."}</p>}
          <p className="text-sm text-muted-foreground">Liên kết khách hàng: {quotation.accessLinkActive ? "Đang hoạt động" : quotation.sentAtUtc ? "Không còn hoạt động" : "Chưa chia sẻ"}</p>
          <div className="flex flex-wrap gap-2 border-t pt-4">
            {quotation.status === "Draft" && <Button variant="outline" onClick={() => router.push(`/quotations/new?id=${quotation.id}`)}>Sửa nháp</Button>}
            {quotation.status === "Draft" && <Button onClick={() => void share()}>Gửi link cho khách</Button>}
            {["Sent", "Viewed"].includes(quotation.status) && <Button variant="destructive" onClick={() => void revoke()}>Thu hồi link</Button>}
            {["Sent", "Viewed"].includes(quotation.status) && (!quotation.accessLinkActive || quotation.emailDeliveryStatus === "Failed") && <Button variant="outline" onClick={() => void retrySend()}>Gửi lại link / email</Button>}
            {["Sent", "Viewed", "Accepted", "Rejected"].includes(quotation.status) && <Button variant="outline" onClick={() => void createVersion()}>Tạo phiên bản mới</Button>}
            <Button variant="outline" onClick={() => void duplicate()}>Nhân bản</Button>
            <Button variant="outline" onClick={() => void exportFile("docx")}>Xuất DOCX</Button>
            <Button variant="outline" onClick={() => void exportFile("xlsx")}>Xuất Excel</Button>
            {quotation.status === "Accepted" && !quotation.relatedContractId && <Button onClick={() => router.push(`/contracts/create?quotationId=${quotation.id}`)}>Tạo hợp đồng nháp</Button>}
            {quotation.relatedContractId && <Button variant="outline" onClick={() => router.push(`/contracts/${quotation.relatedContractId}`)}>Mở hợp đồng liên quan</Button>}
          </div>
        </CardContent></Card>
        <Card><CardHeader><CardTitle>Lịch sử phiên bản và phản hồi</CardTitle></CardHeader><CardContent className="space-y-3">{versions.map((version) => <div key={version.versionId} className="rounded-md border p-3"><div className="flex justify-between gap-2"><strong>Phiên bản {version.versionNumber}</strong><span>{version.status}</span></div><p className="text-sm text-muted-foreground">Tạo: {new Date(version.createdAtUtc).toLocaleString("vi-VN")}{version.sentAtUtc ? ` · Gửi: ${new Date(version.sentAtUtc).toLocaleString("vi-VN")}` : ""}{version.viewedAtUtc ? ` · Xem: ${new Date(version.viewedAtUtc).toLocaleString("vi-VN")}` : ""}</p>{version.customerResponse && <p className="text-sm">Phản hồi: {version.customerResponse}{version.respondedAtUtc ? ` · ${new Date(version.respondedAtUtc).toLocaleString("vi-VN")}` : ""}</p>}</div>)}</CardContent></Card>
      </>}
    </main>
  </>;
}
