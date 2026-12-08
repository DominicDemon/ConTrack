"use client";

import { useEffect, useMemo, useState, type FormEvent } from "react";
import { useRouter } from "next/navigation";
import Link from "next/link";
import { ArrowDown, ArrowLeft, ArrowUp, Plus, Trash2 } from "lucide-react";
import { InternalApiError } from "@/services/internal-api";
import { quotationApi, type CatalogOption, type CustomerOption, type Quotation, type QuotationSection, type QuotationTableColumn, type SaveQuotation } from "@/services/quotations-api";
import { CustomerFormDialog } from "@/components/internal/catalog-dialogs";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "@/components/internal/workspace.module.css";

type Line = { clientKey: string; type: "product" | "service"; referenceId: string; name: string; productCode: string; sectionKey: string; groupName: string; description: string; unit: string; quantity: string; unitPrice: string; taxRate: string; taxRateMode: "preset" | "custom"; columnValues: Record<string, string> };
const firstSectionKey = "section-1";
const minQuotationSections = 1;
const maxQuotationSections = 12;
const minTableColumns = 4;
const maxTableColumns = 16;
const requiredQuotationColumnKeys = ["product", "quantity", "unitPrice", "lineTotal"];
const defaultColumns: QuotationTableColumn[] = [
  { key: "product", label: "Sản phẩm - Mã" }, { key: "description", label: "Diễn giải" },
  { key: "specifications", label: "Thông số kỹ thuật" }, { key: "origin", label: "Xuất xứ" },
  { key: "unit", label: "ĐVT" }, { key: "quantity", label: "SL" },
  { key: "unitPrice", label: "Đơn giá" }, { key: "taxRate", label: "VAT" }, { key: "lineTotal", label: "Thành tiền" },
];
const blankLine = (sectionKey: string, clientKey = "draft-initial"): Line => ({ clientKey, type: "product", referenceId: "", name: "", productCode: "", sectionKey, groupName: "", description: "", unit: "", quantity: "1", unitPrice: "0", taxRate: "0", taxRateMode: "preset", columnValues: {} });
const defaultSections: QuotationSection[] = [{ key: firstSectionKey, title: "Chi phí chung", columns: defaultColumns }];
const amount = (value: string) => Number(value) || 0;
const round = (value: number) => Math.round((value + Number.EPSILON) * 100) / 100;
const moneyVnd = (value: number) => new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 0 }).format(value);
const initialExpiry = () => { const date = new Date(); date.setDate(date.getDate() + 14); return date.toISOString().slice(0, 10); };

export default function NewQuotationPage() {
  const router = useRouter();
  const [id, setId] = useState<number | null>(null);
  const [customers, setCustomers] = useState<CustomerOption[]>([]);
  const [products, setProducts] = useState<CatalogOption[]>([]);
  const [services, setServices] = useState<CatalogOption[]>([]);
  const [customerId, setCustomerId] = useState("");
  const [customerSearch, setCustomerSearch] = useState("");
  const [customerLoading, setCustomerLoading] = useState(false);
  const [customerError, setCustomerError] = useState("");
  const [selectedCustomerName, setSelectedCustomerName] = useState("");
  const [showCustomerForm, setShowCustomerForm] = useState(false);
  const [duplicating, setDuplicating] = useState(false);
  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [expirationDate, setExpirationDate] = useState(initialExpiry);
  const [discountRate, setDiscountRate] = useState("0");
  const [terms, setTerms] = useState("");
  const [internalNotes, setInternalNotes] = useState("");
  const [items, setItems] = useState<Line[]>([blankLine(firstSectionKey)]);
  const [sections, setSections] = useState<QuotationSection[]>(defaultSections);
  const [columnPresetKey, setColumnPresetKey] = useState("taxRate");
  const [customColumnLabel, setCustomColumnLabel] = useState("");
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const totals = useMemo(() => {
    const subtotal = round(items.reduce((sum, item) => sum + amount(item.quantity) * amount(item.unitPrice), 0));
    const discount = round(subtotal * amount(discountRate) / 100);
    const tax = round(items.reduce((sum, item) => sum + (amount(item.quantity) * amount(item.unitPrice)) * amount(item.taxRate) / 100, 0)
      * (subtotal ? (subtotal - discount) / subtotal : 1));
    return { subtotal, discount, tax: round(tax), total: round(subtotal - discount + tax) };
  }, [items, discountRate]);
  const columnPresets: QuotationTableColumn[] = [
    { key: "product", label: "Sản phẩm - Mã" }, { key: "quantity", label: "SL" },
    { key: "unitPrice", label: "Đơn giá" }, { key: "lineTotal", label: "Thành tiền" },
    { key: "description", label: "Diễn giải" }, { key: "specifications", label: "Thông số kỹ thuật" }, { key: "origin", label: "Xuất xứ" },
    { key: "unit", label: "ĐVT" },
    { key: "taxRate", label: "VAT (%)" }, { key: "discountAmount", label: "Chiết khấu" },
  ];

  useEffect(() => {
    let active = true;
    const params = new URLSearchParams(window.location.search);
    const queryId = Number(params.get("id"));
    const duplicateId = Number(params.get("duplicateId"));
    const isDuplicate = !queryId && duplicateId > 0;
    setDuplicating(isDuplicate);
    const sourceId = queryId || duplicateId;
    void Promise.all([quotationApi.products(), quotationApi.services(), sourceId ? quotationApi.get(sourceId) : Promise.resolve(null)])
      .then(([ps, ss, quotation]) => {
        if (!active) return;
        setProducts(ps); setServices(ss.filter(x => x.active));
        if (quotation) {
          if (!isDuplicate && quotation.status !== "Draft") throw new Error("Chỉ có thể sửa báo giá ở trạng thái Nháp.");
          if (!isDuplicate) setId(quotation.id);
          setCustomerId(isDuplicate ? "" : quotation.customerId); setSelectedCustomerName(isDuplicate ? "" : quotation.customerName ?? "");
          setCustomerSearch(isDuplicate ? "" : quotation.customerName ?? ""); setTitle(isDuplicate ? `${quotation.title} (Bản sao)` : quotation.title); setDescription(quotation.description ?? "");
          setExpirationDate(quotation.expirationDate.slice(0, 10)); setTerms(quotation.termsAndConditions ?? ""); setInternalNotes(quotation.internalNotes ?? "");
          const gross = quotation.items.reduce((sum, row) => sum + row.quantity * row.unitPrice, 0);
          setDiscountRate(gross ? String(round(quotation.discountAmount / gross * 100)) : "0");
          const loadedSections = quotation.sections?.length ? quotation.sections : [{ key: firstSectionKey, title: "Chi phí chung", columns: quotation.columns?.length ? quotation.columns : defaultColumns }];
          setSections(loadedSections);
          setItems(quotation.items.map(row => ({ type: row.productId ? "product" : "service", referenceId: row.productId ?? row.serviceId ?? "", name: row.name,
            clientKey: `saved-${row.id}`, productCode: row.productCode ?? "", sectionKey: row.sectionKey ?? loadedSections.find(section => section.title === row.groupName)?.key ?? loadedSections[0].key,
            groupName: row.groupName ?? "", description: row.description ?? "", unit: row.unit ?? "", quantity: String(row.quantity), unitPrice: String(Number(row.unitPrice)), taxRate: String(row.taxRate), taxRateMode: [0, 8, 10].includes(row.taxRate) ? "preset" : "custom", columnValues: row.columnValues ?? {} })));
        } else setTitle(`Báo giá ${new Date().toLocaleDateString("vi-VN")}`);
      }).catch((e: unknown) => setError(e instanceof InternalApiError ? e.message : e instanceof Error ? e.message : "Không tải được dữ liệu khởi tạo."))
      .finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, []);

  useEffect(() => {
    let active = true;
    const timer = window.setTimeout(() => {
      setCustomerLoading(true); setCustomerError("");
      void quotationApi.searchCustomers(customerSearch.trim()).then(rows => {
        if (active) setCustomers(rows);
      }).catch((e: unknown) => {
        if (active) setCustomerError(e instanceof InternalApiError ? e.message : e instanceof Error ? e.message : "Không tải được danh sách khách hàng.");
      }).finally(() => { if (active) setCustomerLoading(false); });
    }, 250);
    return () => { active = false; window.clearTimeout(timer); };
  }, [customerSearch]);

  function updateItem(index: number, changes: Partial<Line>) {
    setItems(current => current.map((item, position) => {
      if (position !== index) return item;
      const next = { ...item, ...changes };
      if (changes.referenceId !== undefined) {
        const catalog = next.type === "product" ? products : services;
        const selected = catalog.find(value => value.id === changes.referenceId);
        if (selected) { next.name = selected.name; next.productCode = selected.code ?? ""; next.unit = selected.unit ?? ""; next.unitPrice = String(selected.price ?? 0); next.description = selected.description ?? ""; }
      }
      if (changes.type !== undefined) { next.referenceId = ""; next.name = ""; next.unit = ""; next.unitPrice = "0"; }
      return next;
    }));
  }

  function addSection() {
    if (sections.length >= maxQuotationSections) return;
    const section = { key: crypto.randomUUID(), title: sections.length === 1 ? "Chi phí phần cứng" : `Phần chi phí ${sections.length + 1}`, columns: defaultColumns };
    setSections(current => [...current, section]);
    setItems(current => [...current, blankLine(section.key, crypto.randomUUID())]);
  }

  function removeSection(sectionKey: string) {
    if (sections.length <= minQuotationSections) return;
    const sectionIndex = sections.findIndex(section => section.key === sectionKey);
    const destination = sections[sectionIndex === 0 ? 1 : sectionIndex - 1];
    const sectionTitle = sections[sectionIndex]?.title || "bảng này";
    const movedRows = items.filter(item => item.sectionKey === sectionKey).length;
    if (!window.confirm(`Xóa “${sectionTitle}”? ${movedRows} hạng mục sẽ chuyển sang “${destination.title}”.`)) return;
    setSections(current => current.filter(section => section.key !== sectionKey));
    setItems(current => current.map(item => item.sectionKey === sectionKey ? { ...item, sectionKey: destination.key } : item));
  }

  function moveSection(sectionIndex: number, direction: -1 | 1) {
    setSections(current => {
      const next = [...current];
      const targetIndex = sectionIndex + direction;
      if (targetIndex < 0 || targetIndex >= next.length) return current;
      [next[sectionIndex], next[targetIndex]] = [next[targetIndex], next[sectionIndex]];
      return next;
    });
  }

  function moveItem(sectionKey: string, itemIndex: number, direction: -1 | 1) {
    setItems(current => {
      const positions = current.flatMap((item, index) => item.sectionKey === sectionKey ? [index] : []);
      const targetPosition = positions[itemIndex + direction];
      if (targetPosition === undefined) return current;
      const currentPosition = positions[itemIndex];
      const next = [...current];
      [next[currentPosition], next[targetPosition]] = [next[targetPosition], next[currentPosition]];
      return next;
    });
  }

  function moveColumn(sectionKey: string, columnIndex: number, direction: -1 | 1) {
    setSections(current => current.map(section => {
      if (section.key !== sectionKey) return section;
      const next = [...section.columns];
      const targetIndex = columnIndex + direction;
      if (targetIndex < 0 || targetIndex >= next.length) return section;
      [next[columnIndex], next[targetIndex]] = [next[targetIndex], next[columnIndex]];
      return { ...section, columns: next };
    }));
  }

  function addColumn(sectionKey: string, columnKey: string) {
    const column = columnPresets.find(candidate => candidate.key === columnKey);
    if (!column) return;
    setSections(current => current.map(section => section.key === sectionKey && section.columns.length < maxTableColumns
      ? { ...section, columns: [...section.columns, column] } : section));
  }

  function addCustomColumn(sectionKey: string) {
    const label = customColumnLabel.trim();
    if (!label) return;
    setSections(current => current.map(section => section.key === sectionKey && section.columns.length < maxTableColumns
      ? { ...section, columns: [...section.columns, { key: `custom_${crypto.randomUUID()}`, label }] } : section));
    setCustomColumnLabel("");
  }

  function removeColumn(sectionKey: string, columnKey: string) {
    setSections(current => current.map(section => section.key === sectionKey
      ? { ...section, columns: section.columns.filter(column => column.key !== columnKey) } : section));
    setItems(current => current.map(item => {
      if (item.sectionKey !== sectionKey) return item;
      const values = { ...item.columnValues };
      delete values[columnKey];
      return { ...item, columnValues: values };
    }));
  }

  async function save(event: FormEvent) {
    event.preventDefault(); setError("");
    if (sections.length < minQuotationSections || sections.length > maxQuotationSections) {
      setError(`Báo giá cần từ ${minQuotationSections} đến ${maxQuotationSections} bảng.`); return;
    }
    const normalizedTitles = sections.map(section => section.title.trim().toLocaleLowerCase("vi-VN"));
    if (sections.some(section => !section.title.trim() || section.title.trim().length > 200) || new Set(normalizedTitles).size !== normalizedTitles.length) {
      setError("Mỗi bảng cần tiêu đề tối đa 200 ký tự và không trùng với bảng khác."); return;
    }
    const invalidColumns = sections.find(section => section.columns.length < minTableColumns || section.columns.length > maxTableColumns
      || section.columns.some(column => !column.label.trim() || column.label.trim().length > 80)
      || new Set(section.columns.map(column => column.key)).size !== section.columns.length
      || new Set(section.columns.map(column => column.label.trim().toLocaleLowerCase("vi-VN"))).size !== section.columns.length
      || requiredQuotationColumnKeys.some(key => !section.columns.some(column => column.key === key)));
    if (invalidColumns) {
      setError(`“${invalidColumns.title || "Bảng chưa đặt tên"}” cần ${minTableColumns}–${maxTableColumns} cột hợp lệ, gồm Sản phẩm, SL, Đơn giá và Thành tiền; tên cột không được trùng.`); return;
    }
    if (!customerId || !title.trim() || items.some(row => !row.name.trim() || !row.referenceId || amount(row.quantity) <= 0 || !Number.isInteger(amount(row.quantity)) || amount(row.unitPrice) < 0 || !Number.isInteger(amount(row.unitPrice)))) {
      setError("Chọn khách hàng, hoàn thiện từng hạng mục và nhập số lượng cùng đơn giá bằng số nguyên."); return;
    }
    const request: SaveQuotation = { customerId, title: title.trim(), description, currencyCode: "VND", expirationDate,
      termsAndConditions: terms, internalNotes, discountRate: amount(discountRate), columns: sections[0]?.columns ?? defaultColumns, sections, items: items.map(row => ({
        productId: row.type === "product" ? row.referenceId : null, serviceId: row.type === "service" ? row.referenceId : null,
        name: row.name.trim(), productCode: row.productCode, sectionKey: row.sectionKey, groupName: row.groupName, description: row.description, quantity: amount(row.quantity), unit: row.unit,
        unitPrice: amount(row.unitPrice), taxRate: amount(row.taxRate), columnValues: row.columnValues,
      })) };
    setBusy(true);
    try {
      const saved = id ? await quotationApi.update(id, request) : await quotationApi.create(request);
      router.push(`/workspace/quotations/${saved.id}${duplicating ? "?created=duplicate" : ""}`);
    } catch (e) { setError(e instanceof InternalApiError ? e.message : e instanceof Error ? e.message : "Không lưu được báo giá."); }
    finally { setBusy(false); }
  }

  if (loading) return <main className={s.page}><p className={s.empty}>Đang tải dữ liệu báo giá…</p></main>;
  return <main className={s.page}>
    <div className={`${s.titleRow} ${s.quotationTitleRow}`}><div><span className={s.eyebrow}>Báo giá · {id ? "Chỉnh sửa nháp" : duplicating ? "Tạo bản sao" : "Tạo mới"}</span><h1>{id ? "Chỉnh sửa báo giá" : duplicating ? "Nhân bản báo giá" : "Tạo báo giá"}</h1><p className={s.muted}>{duplicating ? "Nội dung đã được sao chép. Chọn khách hàng nhận báo giá mới rồi lưu thành một báo giá độc lập." : "Nhập thông tin khách hàng và hạng mục. Bạn có thể xem lại tổng tiền trước khi lưu bản nháp."}</p></div><Link href="/workspace/quotations" className={ui.secondaryButton}><ArrowLeft size={16}/> Danh sách</Link></div>
    {error && <p role="alert" className={ui.error}>{error}</p>}
    <form onSubmit={save} className="grid gap-5 xl:grid-cols-[minmax(0,1.5fr)_minmax(300px,.7fr)]">
      <div className="grid gap-5">
        <section className={`${ui.card} ${s.section}`}><h2>Thông tin báo giá</h2><div className={s.columns}>
          <div className={s.label}>
            <label htmlFor="quotation-customer-search">{duplicating ? "Khách hàng nhận báo giá mới" : "Khách hàng"}</label>
            <input id="quotation-customer-search" className={ui.field} type="search" autoComplete="off" placeholder="Tìm theo tên, số điện thoại hoặc email"
              value={customerSearch} onChange={e => setCustomerSearch(e.target.value)} disabled={!!id}/>
            <div className="flex items-start gap-2">
              <select className={ui.field} aria-label="Chọn khách hàng cho báo giá" value={customerId} onChange={e => {
                const selectedId = e.target.value; setCustomerId(selectedId);
                setSelectedCustomerName(customers.find(customer => customer.id === selectedId)?.name ?? "");
              }} disabled={!!id || customerLoading} required>
                <option value="">{customerLoading ? "Đang tìm khách hàng…" : "Chọn khách hàng"}</option>
                {customerId && !customers.some(customer => customer.id === customerId) && <option value={customerId}>{selectedCustomerName || "Khách hàng hiện tại"}</option>}
                {customers.map(customer => <option key={customer.id} value={customer.id}>{customer.name} · {customer.phone}</option>)}
              </select>
              {!id && <button type="button" className={ui.secondaryButton} onClick={() => setShowCustomerForm(true)}>Thêm khách hàng mới</button>}
            </div>
            {customerError && <span role="alert" className={ui.error}>{customerError}</span>}
          </div>
          <label className={s.label}>Tiêu đề<input className={ui.field} value={title} onChange={e => setTitle(e.target.value)} maxLength={300} required/></label>
          <label className={s.label}>Hiệu lực đến<input className={ui.field} type="date" value={expirationDate} onChange={e => setExpirationDate(e.target.value)} required/></label>
          <label className={s.label}>Chiết khấu chung (%)<input className={ui.field} type="number" min="0" max="100" step="0.01" value={discountRate} onChange={e => setDiscountRate(e.target.value)}/></label>
        </div><label className={`${s.label} mt-4`}>Mô tả<textarea className={ui.field} rows={3} value={description} onChange={e => setDescription(e.target.value)} maxLength={4000}/></label></section>
        <section className={`${ui.card} ${s.section}`}>
          <header className={`${s.quotationItemsHeading} mb-4`}>
            <div><h2 className="mb-1">Các bảng báo giá</h2><p className={s.muted}>{sections.length}/{maxQuotationSections} bảng · {items.length} hạng mục · Mỗi bảng có tiêu đề và 4–16 cột riêng</p></div>
            <button type="button" className={ui.secondaryButton} onClick={addSection} disabled={sections.length >= maxQuotationSections}><Plus size={15}/> {sections.length >= maxQuotationSections ? "Đã đủ 12 bảng" : "Thêm bảng"}</button>
          </header>
          <div className={s.quotationSections}>
            {sections.map((section, sectionIndex) => {
              const rows = items.flatMap((item, index) => item.sectionKey === section.key ? [{ item, index }] : []);
              const availablePresets = columnPresets.filter(column => !section.columns.some(existing => existing.key === column.key));
              return <article className={s.quotationTableSection} key={section.key}>
                <header className={s.quotationTableSectionHeader}>
                  <label className={s.label}>Tiêu đề bảng<input className={ui.field} value={section.title} onChange={event => setSections(current => current.map(value => value.key === section.key ? { ...value, title: event.target.value } : value))} maxLength={200} required/></label>
                  <span className={s.muted}>Bảng {sectionIndex + 1}/{sections.length} · {rows.length} hạng mục · {section.columns.length}/{maxTableColumns} cột</span>
                  <div className={s.quotationRowActions}>
                    <button type="button" className={s.iconButton} aria-label={`Chuyển bảng ${section.title} lên`} title="Chuyển bảng lên" disabled={sectionIndex === 0} onClick={() => moveSection(sectionIndex, -1)}><ArrowUp size={15}/></button>
                    <button type="button" className={s.iconButton} aria-label={`Chuyển bảng ${section.title} xuống`} title="Chuyển bảng xuống" disabled={sectionIndex === sections.length - 1} onClick={() => moveSection(sectionIndex, 1)}><ArrowDown size={15}/></button>
                    <button type="button" className={s.iconButton} aria-label={`Xóa bảng ${section.title}`} title={sections.length <= minQuotationSections ? "Báo giá phải có ít nhất một bảng" : "Xóa bảng"} disabled={sections.length <= minQuotationSections} onClick={() => removeSection(section.key)}><Trash2 size={15}/></button>
                  </div>
                </header>
                <details className={s.quotationColumnSettings}>
                  <summary>Điều chỉnh cột <span>{section.columns.length} cột · riêng bảng này</span></summary>
                  <p className={s.muted}>Đổi tên hoặc sắp xếp cột bằng nút lên/xuống. Mỗi bảng cần từ {minTableColumns} đến {maxTableColumns} cột.</p>
                  <div className={s.quotationColumnList}>{section.columns.map((column, columnIndex) => <div key={column.key}>
                    <input className={ui.field} aria-label={`Tên cột ${column.label} trong ${section.title}`} value={column.label} maxLength={80} onChange={event => setSections(current => current.map(value => value.key === section.key ? { ...value, columns: value.columns.map((candidate, index) => index === columnIndex ? { ...candidate, label: event.target.value } : candidate) } : value))}/>
                    <button type="button" className={s.iconButton} aria-label={`Chuyển cột ${column.label} lên`} title="Chuyển cột lên" disabled={columnIndex === 0} onClick={() => moveColumn(section.key, columnIndex, -1)}><ArrowUp size={15}/></button>
                    <button type="button" className={s.iconButton} aria-label={`Chuyển cột ${column.label} xuống`} title="Chuyển cột xuống" disabled={columnIndex === section.columns.length - 1} onClick={() => moveColumn(section.key, columnIndex, 1)}><ArrowDown size={15}/></button>
                    <button type="button" className={s.iconButton} aria-label={`Xóa cột ${column.label}`} title={section.columns.length <= minTableColumns ? `Cần giữ ít nhất ${minTableColumns} cột` : ["product", "quantity", "unitPrice", "lineTotal"].includes(column.key) ? "Cột tính giá bắt buộc" : "Xóa cột"} disabled={section.columns.length <= minTableColumns || ["product", "quantity", "unitPrice", "lineTotal"].includes(column.key)} onClick={() => removeColumn(section.key, column.key)}><Trash2 size={15}/></button>
                  </div>)}</div>
                  <div className={s.quotationAddColumn}>
                    <select className={ui.field} aria-label={`Chọn cột có sẵn cho ${section.title}`} value={columnPresetKey} onChange={event => setColumnPresetKey(event.target.value)}><option value="">Chọn cột có sẵn…</option>{availablePresets.map(column => <option key={column.key} value={column.key}>{column.label}</option>)}</select>
                    <button type="button" className={ui.secondaryButton} disabled={!columnPresetKey || !availablePresets.some(column => column.key === columnPresetKey) || section.columns.length >= maxTableColumns} onClick={() => { addColumn(section.key, columnPresetKey); setColumnPresetKey(""); }}><Plus size={15}/> Thêm cột có sẵn</button>
                  </div>
                  <div className={s.quotationAddColumn}>
                    <input className={ui.field} aria-label={`Tên cột mới cho ${section.title}`} placeholder="Tên cột riêng, ví dụ: Bảo hành" value={customColumnLabel} maxLength={80} onChange={event => setCustomColumnLabel(event.target.value)} onKeyDown={event => { if (event.key === "Enter") { event.preventDefault(); addCustomColumn(section.key); } }}/>
                    <button type="button" className={ui.secondaryButton} disabled={!customColumnLabel.trim() || section.columns.length >= maxTableColumns} onClick={() => addCustomColumn(section.key)}><Plus size={15}/> Thêm cột riêng</button>
                  </div>
                </details>
                {rows.map(({ item, index }, rowIndex) => <div className={s.lineItem} key={item.clientKey}>
                  <header className={s.quotationItemHeader}>
                    <strong>{section.title} · Hạng mục {rowIndex + 1}</strong>
                    <span>{moneyVnd(amount(item.quantity) * amount(item.unitPrice))} ₫ <span className={s.muted}>trước thuế</span></span>
                    <div className={s.quotationRowActions}>
                      <button type="button" className={s.iconButton} aria-label={`Chuyển hạng mục ${rowIndex + 1} lên`} disabled={rowIndex === 0} onClick={() => moveItem(section.key, rowIndex, -1)}><ArrowUp size={15}/></button>
                      <button type="button" className={s.iconButton} aria-label={`Chuyển hạng mục ${rowIndex + 1} xuống`} disabled={rowIndex === rows.length - 1} onClick={() => moveItem(section.key, rowIndex, 1)}><ArrowDown size={15}/></button>
                      <button type="button" className={s.iconButton} aria-label={`Xóa hạng mục ${rowIndex + 1}`} disabled={items.length <= 1} onClick={() => setItems(current => current.filter((_, currentIndex) => currentIndex !== index))}><Trash2 size={16}/></button>
                    </div>
                  </header>
                  <div className={s.quotationGroupField}>
                    <label className={s.label}>Loại<select className={ui.field} value={item.type} onChange={event => updateItem(index, { type: event.target.value as Line["type"] })}><option value="product">Sản phẩm</option><option value="service">Dịch vụ</option></select></label>
                    <label className={s.label}>Chọn từ danh mục<select className={ui.field} value={item.referenceId} onChange={event => updateItem(index, { referenceId: event.target.value })} required><option value="">Chọn {item.type === "product" ? "sản phẩm" : "dịch vụ"}</option>{(item.type === "product" ? products : services).map(option => <option key={option.id} value={option.id}>{option.name}</option>)}</select></label>
                    <label className={s.label}>Thuế VAT<select className={ui.field} value={item.taxRateMode === "custom" ? "custom" : item.taxRate} onChange={event => { if (event.target.value === "custom") updateItem(index, { taxRateMode: "custom" }); else updateItem(index, { taxRateMode: "preset", taxRate: event.target.value }); }}><option value="0">Không chịu thuế</option><option value="8">8%</option><option value="10">10%</option><option value="custom">Mức khác</option></select></label>
                    {item.taxRateMode === "custom" && <label className={s.label}>Mức VAT khác (%)<input className={ui.field} type="number" min="0" max="100" step="0.01" value={item.taxRate} onChange={event => updateItem(index, { taxRate: event.target.value })}/></label>}
                  </div>
                  <div className={s.tableWrap}><table className={s.quotationEntryTable}><thead><tr>{section.columns.map(column => <th key={column.key}>{column.label}</th>)}</tr></thead><tbody><tr>{section.columns.map(column => <td key={column.key}>
                    {column.key === "product" ? <div className={s.quotationProductCell}><input className={ui.field} aria-label={`Mã sản phẩm ${rowIndex + 1}`} placeholder="Mã sản phẩm" value={item.productCode} onChange={event => updateItem(index, { productCode: event.target.value })}/><input className={ui.field} aria-label={`Tên sản phẩm ${rowIndex + 1}`} placeholder="Tên sản phẩm" value={item.name} onChange={event => updateItem(index, { name: event.target.value })} maxLength={300} required/></div>
                    : column.key === "description" ? <textarea className={ui.field} aria-label={`${column.label}, hạng mục ${rowIndex + 1}`} rows={3} value={item.description} onChange={event => updateItem(index, { description: event.target.value })} maxLength={2000}/>
                    : column.key === "unit" ? <input className={ui.field} aria-label={`${column.label}, hạng mục ${rowIndex + 1}`} value={item.unit} onChange={event => updateItem(index, { unit: event.target.value })} maxLength={50}/>
                    : column.key === "quantity" ? <input className={ui.field} aria-label={`${column.label}, hạng mục ${rowIndex + 1}`} type="number" inputMode="numeric" min="1" step="1" value={item.quantity} onInvalid={event => event.currentTarget.setCustomValidity("Số lượng phải là số nguyên từ 1 trở lên.")} onChange={event => { event.currentTarget.setCustomValidity(""); updateItem(index, { quantity: event.target.value }); }} required/>
                    : column.key === "unitPrice" ? <input className={ui.field} aria-label={`${column.label}, hạng mục ${rowIndex + 1}`} type="number" inputMode="numeric" min="0" step="1" value={item.unitPrice} onInvalid={event => event.currentTarget.setCustomValidity("Đơn giá VND phải là số nguyên.")} onChange={event => { event.currentTarget.setCustomValidity(""); updateItem(index, { unitPrice: event.target.value }); }} required/>
                    : column.key === "lineTotal" ? <output className={s.quotationLineTotal}>{moneyVnd(amount(item.quantity) * amount(item.unitPrice))} ₫</output>
                    : column.key === "taxRate" ? <output className={s.quotationLineTotal}>{amount(item.taxRate) === 0 ? "Không chịu thuế" : `${item.taxRate}%`}</output>
                    : column.key === "discountAmount" ? <output className={s.quotationLineTotal}>{moneyVnd(amount(item.quantity) * amount(item.unitPrice) * amount(discountRate) / 100)} ₫</output>
                    : <textarea className={ui.field} aria-label={`${column.label}, hạng mục ${rowIndex + 1}`} rows={column.key === "specifications" ? 4 : 2} value={item.columnValues[column.key] ?? ""} onChange={event => updateItem(index, { columnValues: { ...item.columnValues, [column.key]: event.target.value } })} maxLength={2000}/>}</td>)}</tr></tbody></table></div>
                  <p className={s.muted}>VAT và thành tiền được tính riêng cho từng hạng mục.</p>
                </div>)}
                <button type="button" className={ui.secondaryButton} onClick={() => setItems(current => [...current, blankLine(section.key, crypto.randomUUID())])}><Plus size={15}/> Thêm sản phẩm vào bảng</button>
              </article>;
            })}
          </div>
        </section>
      </div>
      <aside className={`${s.quotationSummary} grid content-start gap-5`}><section className={`${ui.card} ${s.section}`}><h2>Tổng giá trị</h2><p className={s.muted}>{items.length} hạng mục · Cập nhật tự động khi bạn chỉnh sửa</p><div className={s.totals} aria-live="polite"><div><span>Tạm tính</span><strong>{moneyVnd(totals.subtotal)} ₫</strong></div><div><span>Chiết khấu</span><strong>− {moneyVnd(totals.discount)} ₫</strong></div><div><span>Thuế</span><strong>{moneyVnd(totals.tax)} ₫</strong></div><div><span>Tổng cộng</span><strong>{moneyVnd(totals.total)} ₫</strong></div></div></section>
        <details className={`${ui.card} ${s.section} ${s.quotationOptional}`}><summary>Điều khoản và ghi chú <span>Không bắt buộc</span></summary><div className="mt-5"><label className={s.label}>Điều khoản gửi khách<textarea className={ui.field} rows={5} value={terms} onChange={e => setTerms(e.target.value)} maxLength={4000}/></label><label className={`${s.label} mt-4`}>Ghi chú nội bộ<textarea className={ui.field} rows={3} value={internalNotes} onChange={e => setInternalNotes(e.target.value)} maxLength={4000}/></label></div></details>
        <button type="submit" className={ui.primaryButton} disabled={busy}>{busy ? "Đang lưu…" : "Lưu bản nháp"}</button>
      </aside>
    </form>
    {showCustomerForm && <CustomerFormDialog customer={null} createUrl="/quotations/customers" onClose={() => setShowCustomerForm(false)}
      onSaved={row => {
        const customer = { id: row.id, name: row.name, phone: row.phone, email: row.email };
        setCustomers(current => [customer, ...current.filter(item => item.id !== customer.id)]);
        setCustomerId(customer.id); setSelectedCustomerName(customer.name); setCustomerSearch(""); setShowCustomerForm(false);
      }}/>}
  </main>;
}
