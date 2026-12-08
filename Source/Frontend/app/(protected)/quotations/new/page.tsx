"use client";

import { useEffect, useMemo, useState, type FormEvent } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { Header } from "@/components/ui/custom/header";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { toast } from "@/components/ui/sonner";
import { customerApi, type CustomerLookupResponse } from "@/services/customers-api";
import { productApi, type ProductResponse } from "@/services/catalog/products-api";
import { serviceApi, type ServiceResponse } from "@/services/catalog/services-api";
import { quotationApi, type SaveQuotationRequest } from "@/services/quotations-api";

type DraftItem = SaveQuotationRequest["items"][number];

export default function NewQuotationPage() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const editId = Number(searchParams.get("id")) || null;
  const [customers, setCustomers] = useState<CustomerLookupResponse[]>([]);
  const [products, setProducts] = useState<ProductResponse[]>([]);
  const [services, setServices] = useState<ServiceResponse[]>([]);
  const [customerId, setCustomerId] = useState("");
  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [terms, setTerms] = useState("");
  const [internalNotes, setInternalNotes] = useState("");
  const [expiresAt, setExpiresAt] = useState(() => new Date(Date.now() + 14 * 86400000).toISOString().slice(0, 10));
  const [discountRate, setDiscountRate] = useState(0);
  const [items, setItems] = useState<DraftItem[]>([]);
  const [catalogChoice, setCatalogChoice] = useState("");
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    let active = true;
    Promise.all([
      customerApi.lookup(),
      productApi.getList({ page: 1, pageSize: 500, status: 1 }),
      serviceApi.getList({ page: 1, pageSize: 500, status: 1 }),
    ]).then(([customerRows, productRows, serviceRows]) => {
      if (!active) return;
      setCustomers(customerRows);
      setProducts(productRows.items ?? []);
      setServices(serviceRows.items ?? []);
    }).catch(() => toast.error("Không tải được khách hàng hoặc danh mục sản phẩm, dịch vụ."));
    return () => { active = false; };
  }, []);

  useEffect(() => {
    if (!editId) return;
    let active = true;
    quotationApi.getById(editId).then(async (quotation) => {
      if (!active) return;
      if (quotation.status !== "Draft") { toast.error("Chỉ có thể chỉnh sửa báo giá Nháp."); return; }
      setCustomerId(String(quotation.customerId));
      const customerRows = await customerApi.lookup(quotation.customerName ?? undefined);
      if (!active) return;
      setCustomers(customerRows);
      setTitle(quotation.title);
      setDescription(quotation.description ?? "");
      setTerms(quotation.termsAndConditions ?? "");
      setInternalNotes(quotation.internalNotes ?? "");
      setExpiresAt(quotation.expirationDate.slice(0, 10));
      setDiscountRate(quotation.subtotal ? quotation.discountAmount / quotation.subtotal * 100 : 0);
      setItems(quotation.items.map((item) => ({ productId: item.productId, serviceId: item.serviceId,
        name: item.name, description: item.description ?? "", quantity: item.quantity, unit: item.unit ?? "",
        unitPrice: item.unitPrice, taxRate: item.taxRate })));
    }).catch(() => toast.error("Không tải được báo giá để chỉnh sửa."));
    return () => { active = false; };
  }, [editId]);

  const subtotal = useMemo(() => items.reduce((sum, item) => sum + Math.round(item.quantity * item.unitPrice * 100) / 100, 0), [items]);
  const discount = useMemo(() => Math.round(subtotal * discountRate) / 100, [subtotal, discountRate]);
  const tax = useMemo(() => {
    return items.reduce((sum, item, index) => {
      const gross = Math.round(item.quantity * item.unitPrice * 100) / 100;
      const proportionalDiscount = (row: DraftItem) => subtotal === 0 ? 0 : Math.round(discount * (Math.round(row.quantity * row.unitPrice * 100) / 100) / subtotal * 100) / 100;
      const allocatedBefore = items.slice(0, index).reduce((allocated, previous) => allocated + proportionalDiscount(previous), 0);
      const rowDiscount = index === items.length - 1 ? discount - allocatedBefore : proportionalDiscount(item);
      return sum + Math.round((gross - rowDiscount) * item.taxRate) / 100;
    }, 0);
  }, [items, discount, subtotal]);
  const total = Math.max(0, subtotal - discount + tax);

  const addCatalogItem = () => {
    const [kind, rawId] = catalogChoice.split(":");
    const id = Number(rawId);
    const product = kind === "product" ? products.find((x) => x.productId === id) : undefined;
    const service = kind === "service" ? services.find((x) => x.serviceId === id) : undefined;
    if (!product && !service) return;
    setItems((current) => [...current, {
      productId: product?.productId ?? null,
      serviceId: service?.serviceId ?? null,
      name: product?.productName ?? service?.serviceName ?? "",
      description: product?.productShortDesc ?? service?.serviceShortDesc ?? "",
      quantity: 1,
      unit: product?.unitName ?? service?.unitName ?? "",
      unitPrice: product?.productPrice ?? service?.servicePrice ?? 0,
      taxRate: 0,
    }]);
    setCatalogChoice("");
  };

  const save = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!customerId || !title.trim() || !items.length) {
      toast.error("Hãy chọn khách hàng, nhập tiêu đề và thêm ít nhất một hạng mục.");
      return;
    }
    setSaving(true);
    try {
      const request: SaveQuotationRequest = {
        customerId: Number(customerId), title: title.trim(), description,
        currencyCode: "VND", expirationDate: new Date(`${expiresAt}T00:00:00Z`).toISOString(),
        termsAndConditions: terms, internalNotes, discountRate,
        columns: [
          { key: "product", label: "Sản phẩm - Mã" }, { key: "description", label: "Diễn giải" },
          { key: "unit", label: "ĐVT" }, { key: "quantity", label: "SL" },
          { key: "unitPrice", label: "Đơn giá" }, { key: "lineTotal", label: "Thành tiền" },
        ],
        items: items.map(item => ({ ...item, productCode: "", groupName: "", columnValues: {} })),
      };
      const quotation = editId ? await quotationApi.update(editId, request) : await quotationApi.create(request);
      toast.success("Đã lưu báo giá nháp.");
      router.replace(`/quotations/${quotation.id}`);
    } catch {
      toast.error("Không thể lưu báo giá. Hãy kiểm tra dữ liệu và thử lại.");
    } finally {
      setSaving(false);
    }
  };

  return <>
    <Header />
    <main className="mx-auto w-full max-w-5xl space-y-6 p-4 lg:p-10">
      <div><h1 className="text-2xl font-semibold">{editId ? "Chỉnh sửa báo giá nháp" : "Tạo báo giá"}</h1><p className="mt-1 text-sm text-muted-foreground">Lưu nháp trước khi chia sẻ với khách hàng.</p></div>
      <form onSubmit={save} className="space-y-5">
        <Card><CardHeader><CardTitle>Thông tin báo giá</CardTitle></CardHeader><CardContent className="grid gap-4 md:grid-cols-2">
          <div className="space-y-2"><Label htmlFor="customer">Khách hàng</Label><select id="customer" className="h-10 w-full rounded-md border bg-background px-3" value={customerId} onChange={(event) => setCustomerId(event.target.value)} required disabled={Boolean(editId)}><option value="">Chọn khách hàng</option>{customers.map((customer) => <option key={customer.customerId} value={customer.customerId}>{customer.customerCompany || customer.customerFullName || `KH-${customer.customerId}`}</option>)}</select></div>
          <div className="space-y-2"><Label htmlFor="title">Tiêu đề</Label><Input id="title" value={title} onChange={(event) => setTitle(event.target.value)} maxLength={300} required /></div>
          <div className="space-y-2 md:col-span-2"><Label htmlFor="description">Phạm vi công việc</Label><textarea id="description" className="min-h-24 w-full rounded-md border bg-background p-3" value={description} onChange={(event) => setDescription(event.target.value)} maxLength={4000} /></div>
          <div className="space-y-2"><Label htmlFor="expiry">Hiệu lực đến</Label><Input id="expiry" type="date" value={expiresAt} onChange={(event) => setExpiresAt(event.target.value)} required /></div>
          <div className="space-y-2"><Label htmlFor="discount">Giảm giá (%)</Label><Input id="discount" type="number" min="0" max="100" step="0.01" value={discountRate} onChange={(event) => setDiscountRate(Number(event.target.value))} /></div>
          <div className="space-y-2 md:col-span-2"><Label htmlFor="terms">Điều khoản thương mại</Label><textarea id="terms" className="min-h-24 w-full rounded-md border bg-background p-3" value={terms} onChange={(event) => setTerms(event.target.value)} maxLength={4000} /></div>
        </CardContent></Card>
        <Card><CardHeader><CardTitle>Sản phẩm và dịch vụ</CardTitle></CardHeader><CardContent className="space-y-4">
          <div className="flex flex-col gap-2 sm:flex-row"><select aria-label="Chọn sản phẩm hoặc dịch vụ" className="h-10 flex-1 rounded-md border bg-background px-3" value={catalogChoice} onChange={(event) => setCatalogChoice(event.target.value)}><option value="">Chọn từ danh mục</option><optgroup label="Sản phẩm">{products.map((item) => <option key={`p-${item.productId}`} value={`product:${item.productId}`}>{item.productName} · {item.productPrice ?? 0}</option>)}</optgroup><optgroup label="Dịch vụ">{services.map((item) => <option key={`s-${item.serviceId}`} value={`service:${item.serviceId}`}>{item.serviceName} · {item.servicePrice ?? 0}</option>)}</optgroup></select><Button type="button" variant="outline" onClick={addCatalogItem} disabled={!catalogChoice}>Thêm hạng mục</Button></div>
          {items.map((item, index) => <div key={`${item.productId ?? item.serviceId}-${index}`} className="grid gap-3 rounded-lg border p-3 md:grid-cols-[minmax(0,2fr)_100px_130px_130px_auto] md:items-end"><div><Label>Tên hạng mục</Label><Input value={item.name} onChange={(e) => setItems((rows) => rows.map((row, i) => i === index ? { ...row, name: e.target.value } : row))} /></div><div><Label>Số lượng</Label><Input type="number" min="0.001" step="0.001" value={item.quantity} onChange={(e) => setItems((rows) => rows.map((row, i) => i === index ? { ...row, quantity: Number(e.target.value) } : row))} /></div><div><Label>Đơn giá</Label><Input type="number" min="0" step="0.01" value={item.unitPrice} onChange={(e) => setItems((rows) => rows.map((row, i) => i === index ? { ...row, unitPrice: Number(e.target.value) } : row))} /></div><div><Label>Thuế (%)</Label><Input type="number" min="0" max="100" step="0.01" value={item.taxRate} onChange={(e) => setItems((rows) => rows.map((row, i) => i === index ? { ...row, taxRate: Number(e.target.value) } : row))} /></div><Button type="button" variant="ghost" onClick={() => setItems((rows) => rows.filter((_, i) => i !== index))} aria-label={`Xóa ${item.name}`}>Xóa</Button></div>)}
          <div className="ml-auto max-w-sm space-y-1 border-t pt-4 text-right text-sm"><p>Tạm tính: {subtotal.toLocaleString("vi-VN")} ₫</p><p>Giảm giá: {discount.toLocaleString("vi-VN")} ₫</p><p>Thuế: {tax.toLocaleString("vi-VN")} ₫</p><p className="text-lg font-semibold">Tổng cộng: {total.toLocaleString("vi-VN")} ₫</p></div>
        </CardContent></Card>
        <div className="space-y-2"><Label htmlFor="internal-notes">Ghi chú nội bộ (chỉ nhân viên xem)</Label><textarea id="internal-notes" className="min-h-20 w-full rounded-md border bg-background p-3" value={internalNotes} onChange={(event) => setInternalNotes(event.target.value)} maxLength={4000} /></div>
        <div className="flex justify-end gap-3"><Button type="button" variant="outline" onClick={() => router.back()}>Hủy</Button><Button type="submit" disabled={saving}>{saving ? "Đang lưu…" : "Lưu nháp"}</Button></div>
      </form>
    </main>
  </>;
}
