"use client";
import { useEffect, useState, type ReactNode } from "react";
import { Eye, EyeOff, Sparkles } from "lucide-react";
import { Dialog, DialogContent, DialogHeader, DialogTitle, DialogDescription, DialogFooter } from "@/components/ui/dialog";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { internalApi, type BusinessOption, type CategoryOption, type CustomerRow, type DepartmentRow, type DocumentCategory, type ProductRow, type TemplateSummary } from "@/services/internal-api";
import { typeOptions, useDocumentCategories } from "@/components/internal/use-document-categories";
import type { DocumentRule } from "../../../Shared/document-rules";
import { cleanNumberText } from "../../../Shared/number-text";
import { internalStyles as ui } from "./internal-theme";
import { CustomerCreateFields, customerCreateReady, newCustomer } from "./customer-create-fields";

const field = "grid gap-2 text-sm font-medium";

/** Shared frame of the catalog dialogs: busy blocks closing, the server's message is shown under the form. */
function FormDialog({ title, description, busy, error, ready, submit, onClose, onSubmit, children }: { title: string; description: string; busy: boolean; error: string; ready: boolean;
  submit: string; onClose: () => void; onSubmit: () => void; children: ReactNode }) {
  return <Dialog open onOpenChange={value => { if (!busy && !value) onClose(); }}><DialogContent className="sm:max-w-xl max-h-[90vh] overflow-y-auto" onInteractOutside={e => e.preventDefault()}>
    <DialogHeader><DialogTitle>{title}</DialogTitle><DialogDescription>{description}</DialogDescription></DialogHeader>
    {children}
    {error && <p role="alert" className={ui.error}>{error}</p>}
    <DialogFooter><Button type="button" variant="outline" disabled={busy} onClick={onClose}>Hủy</Button><Button type="button" disabled={busy || !ready} onClick={onSubmit}>{busy ? "Đang lưu…" : submit}</Button></DialogFooter>
  </DialogContent></Dialog>;
}

function useSave<T>(onSaved: (result: T) => void) {
  const [busy, setBusy] = useState(false); const [error, setError] = useState("");
  async function save(run: () => Promise<T>) { setBusy(true); setError(""); try { onSaved(await run()); } catch (e) { setError((e as Error).message); } finally { setBusy(false); } }
  return { busy, error, save };
}

export function CustomerFormDialog({ customer, onClose, onSaved }: { customer: CustomerRow | null; onClose: () => void; onSaved: (row: CustomerRow) => void }) {
  const [name, setName] = useState(customer?.name ?? ""); const [phone, setPhone] = useState(customer?.phone ?? ""); const [email, setEmail] = useState(customer?.email ?? "");
  const [address, setAddress] = useState(customer?.address ?? ""); const [tax, setTax] = useState(customer?.taxIdentifier ?? "");
  const [createForm, setCreateForm] = useState(newCustomer);
  const [businesses, setBusinesses] = useState<BusinessOption[] | null>(null);
  const { busy, error, save } = useSave(onSaved);
  const creating = customer === null;
  useEffect(() => { if (customer) void internalApi<BusinessOption[]>(`/crm/customers/${customer.id}/businesses`).then(setBusinesses).catch(() => setBusinesses([])); }, [customer]);
  const ready = creating ? customerCreateReady(createForm) : !!name.trim() && !!phone.trim();
  return <FormDialog title={creating ? "Thêm khách hàng" : `Sửa ${customer.name}`} busy={busy} error={error} ready={ready} submit={creating ? "Thêm khách hàng" : "Lưu thay đổi"} onClose={onClose}
    description={creating ? "Khách dùng số điện thoại này để đăng nhập cổng khách hàng. Có email thì khách nhận thư mời kèm nút đặt mật khẩu." : "Đổi số điện thoại hoặc email thì khách phải xác minh lại ở lần đăng nhập kế tiếp."}
    onSubmit={() => void save(() => creating
      ? internalApi<CustomerRow>("/crm/customers", "POST", createForm)
      : internalApi<CustomerRow>(`/crm/customers/${customer.id}`, "PUT", { name, phone, email, address, taxIdentifier: tax }))}>
    {creating ? <CustomerCreateFields value={createForm} onChange={setCreateForm} busy={busy}/> : <div className="grid gap-4 sm:grid-cols-2">
      <label className={`${field} sm:col-span-2`}>Tên khách hàng *<Input required maxLength={200} value={name} disabled={busy} onChange={e => setName(e.target.value)}/></label>
      <label className={field}>Số điện thoại *<Input required type="tel" maxLength={20} value={phone} disabled={busy} placeholder="VD: 0912345678" onChange={e => setPhone(e.target.value)}/></label>
      <label className={field}>Email<Input type="email" maxLength={255} value={email} disabled={busy} onChange={e => setEmail(e.target.value)}/></label>
      <label className={`${field} sm:col-span-2`}>Địa chỉ<Input maxLength={1000} value={address} disabled={busy} onChange={e => setAddress(e.target.value)}/></label>
      <label className={field}>Mã số thuế cá nhân<Input maxLength={20} value={tax} disabled={busy} onChange={e => setTax(e.target.value)}/></label>
    </div>}
    {!creating && <div className="grid gap-2 text-sm"><strong>Pháp nhân</strong>{businesses === null ? <span className="text-muted-foreground">Đang tải…</span>
      : businesses.length === 0 ? <span className="text-muted-foreground">Chưa có pháp nhân. Có thể thêm khi soạn hợp đồng cho khách này.</span>
      : <ul className="grid gap-1">{businesses.map(b => <li key={b.id}>{b.name} <span className="text-muted-foreground">· MST {b.taxCode}</span></li>)}</ul>}</div>}
  </FormDialog>;
}

export function CustomerCredentialsDialog({
  customer,
  onClose,
  onSent,
}: {
  customer: CustomerRow;
  onClose: () => void;
  onSent: (sentTo: string) => void;
}) {
  const [phone, setPhone] = useState(customer.phone ?? "");
  const [password, setPassword] = useState("");
  const [show, setShow] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  const generatePassword = () => {
    const chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789!@#$%";
    let res = "";
    for (let i = 0; i < 10; i++) res += chars.charAt(Math.floor(Math.random() * chars.length));
    setPassword(res);
  };

  const handleSend = async () => {
    if (!password.trim() || password.length < 6) {
      setError("Mật khẩu phải có ít nhất 6 ký tự.");
      return;
    }
    setBusy(true);
    setError("");
    try {
      const res = await internalApi<{ sentTo: string }>(
        `/crm/customers/${customer.id}/credentials`,
        "POST",
        { password: password.trim(), phone: phone.trim() }
      );
      onSent(res.sentTo);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open onOpenChange={open => { if (!busy && !open) onClose(); }}>
      <DialogContent className="sm:max-w-lg" onInteractOutside={e => e.preventDefault()}>
        <DialogHeader>
          <DialogTitle>Gửi thông tin tài khoản khách hàng</DialogTitle>
          <DialogDescription>
            Cấp tài khoản và gửi thông tin đăng nhập trực tiếp đến email của khách hàng.
          </DialogDescription>
        </DialogHeader>

        <div className="grid gap-4 py-2 text-sm">
          <div className="grid gap-1">
            <span className="font-medium text-foreground">Khách hàng</span>
            <div className="rounded-md bg-muted px-3 py-2 font-semibold">
              {customer.name}
            </div>
          </div>

          <div className="grid gap-1">
            <span className="font-medium text-foreground">Email nhận thông tin</span>
            <div className="rounded-md bg-muted px-3 py-2 text-muted-foreground">
              {customer.email}
            </div>
          </div>

          <label className={field}>
            Tên đăng nhập (Số điện thoại) *
            <Input
              required
              type="tel"
              value={phone}
              disabled={busy}
              placeholder="VD: 0912345678"
              onChange={e => setPhone(e.target.value)}
            />
          </label>

          <div className="grid gap-2">
            <div className="flex items-center justify-between">
              <label className="font-medium">Mật khẩu ban đầu *</label>
              <Button
                type="button"
                variant="outline"
                size="sm"
                className="h-7 text-xs"
                disabled={busy}
                onClick={generatePassword}
              >
                <Sparkles size={13} className="mr-1" /> Tạo ngẫu nhiên
              </Button>
            </div>
            <div className="flex gap-2">
              <Input
                required
                minLength={6}
                type={show ? "text" : "password"}
                value={password}
                disabled={busy}
                placeholder="Nhập hoặc bấm Tạo ngẫu nhiên"
                onChange={e => setPassword(e.target.value)}
              />
              <Button
                type="button"
                variant="outline"
                size="icon"
                disabled={busy}
                onClick={() => setShow(!show)}
                title={show ? "Ẩn" : "Hiện"}
              >
                {show ? <EyeOff size={16} /> : <Eye size={16} />}
              </Button>
            </div>
          </div>

          <div className="rounded-md border-l-4 border-amber-500 bg-amber-50 p-3 text-xs text-amber-800 dark:bg-amber-950/40 dark:text-amber-300">
            <strong>Bắt buộc đổi mật khẩu:</strong> Sau khi đăng nhập bằng mật khẩu trên, hệ thống sẽ yêu cầu khách hàng <strong>đổi mật khẩu mới ngay lập tức</strong> để kích hoạt tài khoản và bảo mật thông tin.
          </div>
        </div>

        {error && <p role="alert" className={ui.error}>{error}</p>}

        <DialogFooter>
          <Button type="button" variant="outline" disabled={busy} onClick={onClose}>
            Hủy
          </Button>
          <Button
            type="button"
            disabled={busy || !password.trim() || password.length < 6}
            onClick={handleSend}
          >
            {busy ? "Đang gửi email…" : "Gửi email"}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

export function ProductFormDialog({ product, categories, onClose, onSaved }: { product: ProductRow | null; categories: CategoryOption[]; onClose: () => void; onSaved: (row: ProductRow) => void }) {
  const [code, setCode] = useState(product?.code ?? ""); const [name, setName] = useState(product?.name ?? ""); const [unit, setUnit] = useState(product?.unit ?? "");
  const [categoryId, setCategoryId] = useState(product?.categoryId?.toString() ?? ""); const [price, setPrice] = useState(product?.price?.toString() ?? ""); const [description, setDescription] = useState(product?.description ?? "");
  const { busy, error, save } = useSave(onSaved);
  const creating = product === null;
  const body = () => ({ code, name, unit, categoryId: categoryId ? Number(categoryId) : null, price: price === "" ? null : Number(price), description });
  return <FormDialog title={creating ? "Thêm sản phẩm" : `Sửa ${product.name}`} description="Giá đề xuất được gợi ý khi nhân viên thêm sản phẩm vào hợp đồng nháp." busy={busy} error={error}
    ready={!!name.trim() && (price === "" || Number(price) >= 0)} submit={creating ? "Thêm sản phẩm" : "Lưu thay đổi"} onClose={onClose}
    onSubmit={() => void save(() => creating ? internalApi<ProductRow>("/catalog/products", "POST", body()) : internalApi<ProductRow>(`/catalog/products/${product.id}`, "PUT", body()))}>
    <div className="grid gap-4 sm:grid-cols-2">
      <label className={field}>Mã sản phẩm<Input maxLength={20} value={code} disabled={busy} onChange={e => setCode(e.target.value.toUpperCase())}/></label>
      <label className={field}>Danh mục<select className={ui.field} value={categoryId} disabled={busy} onChange={e => setCategoryId(e.target.value)}><option value="">Không phân loại</option>{categories.map(c => <option key={c.id} value={c.id}>{c.name}</option>)}</select></label>
      <label className={`${field} sm:col-span-2`}>Tên sản phẩm *<Input required maxLength={500} value={name} disabled={busy} onChange={e => setName(e.target.value)}/></label>
      <label className={field}>Đơn vị tính<Input maxLength={100} value={unit} disabled={busy} placeholder="VD: Gói, Tháng" onChange={e => setUnit(e.target.value)}/></label>
      <label className={field}>Giá đề xuất (VND)<Input type="text" inputMode="decimal" autoComplete="off" value={price} disabled={busy} onChange={e => setPrice(cleanNumberText(e.target.value, { decimals: 2 }))}/></label>
      <label className={`${field} sm:col-span-2`}>Mô tả ngắn<textarea className={ui.field} rows={3} maxLength={2000} value={description} disabled={busy} onChange={e => setDescription(e.target.value)}/></label>
    </div>
  </FormDialog>;
}

/** Name, document type and parent of a template; its Word content is replaced through the Word editor. */
export function TemplateInfoDialog({ template, parents, onClose, onSaved }: { template: TemplateSummary; parents: TemplateSummary[]; onClose: () => void; onSaved: (row: TemplateSummary) => void }) {
  const [name, setName] = useState(template.name); const [documentType, setDocumentType] = useState(template.documentType); const categories = useDocumentCategories();
  const [parentId, setParentId] = useState(template.parentTemplateId ?? "");
  // Fields a document made from this template must fill before it is sent; the type's own rules (dates, items…) come on top.
  const [required, setRequired] = useState(() => new Set((template.fields ?? []).filter(f => f.required).map(f => f.key)));
  const { busy, error, save } = useSave(onSaved);
  // A contract template is never a child; a child hangs under an active contract template other than itself.
  const choices = parents.filter(p => p.active && p.documentType === 1 && p.id !== template.id);
  return <FormDialog title={`Sửa ${template.name}`} description="Nội dung Word được thay ở nút Thay file Word; văn bản đã tạo giữ nguyên nội dung cũ."
    busy={busy} error={error} ready={!!name.trim()} submit="Lưu thay đổi" onClose={onClose}
    onSubmit={() => void save(() => internalApi<TemplateSummary>(`/contract-templates/${template.id}`, "PUT",
      { name, documentType, parentTemplateId: documentType === 1 || !parentId ? null : parentId, requiredFields: template.fields ? [...required] : null }))}>
    <label className={field}>Tên mẫu *<Input required maxLength={500} value={name} disabled={busy} onChange={e => setName(e.target.value)}/></label>
    <div className="grid gap-4 sm:grid-cols-2">
      <label className={field}>Loại văn bản *<select className={ui.field} value={documentType} disabled={busy || template.childCount > 0}
        onChange={e => setDocumentType(Number(e.target.value))}>{typeOptions(categories, template.documentType).map(c => <option key={c.id} value={c.id}>{c.name}</option>)}</select>
        {template.childCount > 0 && <span className="text-xs font-normal text-muted-foreground">Mẫu đang có {template.childCount} mẫu con nên giữ loại Hợp đồng.</span>}</label>
      <label className={field}>Mẫu hợp đồng cha<select className={ui.field} value={documentType === 1 ? "" : parentId} disabled={busy || documentType === 1}
        onChange={e => setParentId(e.target.value)}><option value="">Không gắn mẫu cha</option>{choices.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}</select></label>
    </div>
    {!!template.fields?.length && <fieldset className={field} disabled={busy}><legend>Trường bắt buộc trước khi gửi khách</legend>
      <span className="text-xs font-normal text-muted-foreground">Văn bản tạo từ mẫu này phải điền đủ các trường được chọn. Văn bản đã tạo giữ quy định cũ.</span>
      <div className="grid gap-2 sm:grid-cols-2">{template.fields.map(f => <label key={f.key} className="flex items-center gap-2 text-sm font-normal">
        <input type="checkbox" checked={required.has(f.key)} onChange={e => setRequired(old => { const next = new Set(old); if (e.target.checked) next.add(f.key); else next.delete(f.key); return next; })}/>{f.label}</label>)}</div>
    </fieldset>}
  </FormDialog>;
}

export function DepartmentFormDialog({ department, onClose, onSaved }: { department: DepartmentRow; onClose: () => void; onSaved: (row: DepartmentRow) => void }) {
  const [name, setName] = useState(department.name); const [description, setDescription] = useState(department.description ?? "");
  const { busy, error, save } = useSave(onSaved);
  return <FormDialog title={`Sửa ${department.name}`} description={`Mã ${department.code} và màn hình của phòng được cố định; quản lý và nhân viên đổi ở trang Nhân viên & phân quyền.`}
    busy={busy} error={error} ready={!!name.trim()} submit="Lưu thay đổi" onClose={onClose}
    onSubmit={() => void save(() => internalApi<DepartmentRow>(`/org/departments/${department.id}`, "PUT", { name, description }))}>
    <label className={field}>Tên phòng ban *<Input required maxLength={500} value={name} disabled={busy} onChange={e => setName(e.target.value)}/></label>
    <label className={field}>Mô tả<textarea className={ui.field} rows={3} maxLength={2000} value={description} disabled={busy} onChange={e => setDescription(e.target.value)}/></label>
  </FormDialog>;
}

/** Add or change a document type (Loại văn bản) and what a document of it needs before it is sent. */
export function DocumentCategoryDialog({ category, onClose, onSaved }: { category: DocumentCategory | null; onClose: () => void; onSaved: (row: DocumentCategory) => void }) {
  const start: Omit<DocumentRule, "type" | "name"> = category?.rule ?? { effectiveLabel: "Ngày lập", effectiveRequired: true, expireShown: false, expireLabel: "", expireRequired: false,
    itemsLabel: "Nội dung", itemsRequired: false, itemPrices: false, amountRequired: false, milestones: false, milestonesRequired: false, parentMilestone: false };
  const [name, setName] = useState(category?.name ?? ""); const [active, setActive] = useState(category?.active ?? true);
  const [rule, setRule] = useState<Omit<DocumentRule, "type" | "name">>({ ...start });
  const [numberCode, setNumberCode] = useState(category?.numberCode ?? "");
  const code = numberCode.trim().toUpperCase(); const codeValid = /^[A-Z0-9]{1,10}$/.test(code);
  const set = (patch: Partial<typeof rule>) => setRule(old => ({ ...old, ...patch }));
  const { busy, error, save } = useSave(onSaved);
  const check = (label: string, value: boolean, onChange: (value: boolean) => void, disabled = false) =>
    <label className="flex items-center gap-2 text-sm font-normal"><input type="checkbox" checked={value} disabled={busy || disabled} onChange={e => onChange(e.target.checked)}/>{label}</label>;
  return <FormDialog title={category ? `Sửa ${category.name}` : "Thêm loại văn bản"}
    description="Quy tắc áp dụng cho văn bản tạo mới từ các mẫu thuộc loại này; văn bản đã tạo giữ quy tắc cũ."
    busy={busy} error={error} ready={!!name.trim() && codeValid && !!rule.effectiveLabel.trim() && !!rule.itemsLabel.trim() && (!rule.expireShown || !!rule.expireLabel.trim())}
    submit={category ? "Lưu thay đổi" : "Thêm loại văn bản"} onClose={onClose}
    onSubmit={() => void save(() => internalApi<DocumentCategory>(category ? `/document-categories/${category.id}` : "/document-categories", category ? "PUT" : "POST",
      { name, active, numberCode: code, ...rule }))}>
    <label className={field}>Tên loại văn bản *<Input required maxLength={200} value={name} disabled={busy} placeholder="Ví dụ: Biên bản nghiệm thu" onChange={e => setName(e.target.value)}/></label>
    <label className={field}>Mã loại trong số hợp đồng *<Input required maxLength={10} value={numberCode} disabled={busy} placeholder="Ví dụ: NT"
      aria-invalid={!!numberCode && !codeValid} onChange={e => setNumberCode(e.target.value.toUpperCase())}/>
      <span className="text-xs font-normal text-muted-foreground">Tối đa 10 chữ cái A–Z hoặc chữ số. Số văn bản sẽ có dạng DTC-{code || "NT"}-ngày-số thứ tự.</span></label>
    <fieldset className={field} disabled={busy}><legend>Ngày trên văn bản</legend>
      <div className="grid gap-4 sm:grid-cols-2">
        <label className={field}>Tên ngày thứ nhất *<Input maxLength={100} value={rule.effectiveLabel} placeholder="Ngày hiệu lực, Ngày bàn giao…" onChange={e => set({ effectiveLabel: e.target.value })}/>
          {check("Bắt buộc", rule.effectiveRequired, value => set({ effectiveRequired: value }))}</label>
        <label className={field}>Tên ngày thứ hai<Input maxLength={100} value={rule.expireLabel} disabled={!rule.expireShown} placeholder="Ngày hết hạn, Hạn thanh toán…" onChange={e => set({ expireLabel: e.target.value })}/>
          {check("Có ngày này", rule.expireShown, value => set({ expireShown: value, expireRequired: value && rule.expireRequired }))}
          {check("Bắt buộc", rule.expireRequired, value => set({ expireRequired: value }), !rule.expireShown)}</label>
      </div></fieldset>
    <fieldset className={field} disabled={busy}><legend>Bảng nội dung</legend>
      <label className={field}>Tên bảng *<Input maxLength={100} value={rule.itemsLabel} placeholder="Danh mục bàn giao, Khoản thu…" onChange={e => set({ itemsLabel: e.target.value })}/></label>
      <div className="grid gap-2 sm:grid-cols-2">
        {check("Phải có ít nhất một dòng", rule.itemsRequired, value => set({ itemsRequired: value }))}
        {check("Có đơn giá và tổng tiền", rule.itemPrices, value => set({ itemPrices: value, amountRequired: value && rule.amountRequired, milestones: value && rule.milestones }))}
        {check("Tổng tiền phải lớn hơn 0", rule.amountRequired, value => set({ amountRequired: value }), !rule.itemPrices)}
      </div></fieldset>
    <fieldset className={field} disabled={busy}><legend>Thanh toán</legend>
      <div className="grid gap-2 sm:grid-cols-2">
        {check("Có lịch thanh toán", rule.milestones, value => set({ milestones: value, milestonesRequired: value ? rule.milestonesRequired : false }), !rule.itemPrices)}
        <label className="flex items-center gap-2 text-sm font-normal">Lịch thanh toán<select className={ui.field} disabled={busy || !rule.milestones}
          value={rule.milestonesRequired === null ? "ITEMS" : rule.milestonesRequired ? "ALWAYS" : "NEVER"}
          onChange={e => set({ milestonesRequired: e.target.value === "ITEMS" ? null : e.target.value === "ALWAYS" })}>
          <option value="ALWAYS">Luôn bắt buộc</option><option value="ITEMS">Bắt buộc khi có dòng</option><option value="NEVER">Không bắt buộc</option></select></label>
        {check("Phải chọn đợt thanh toán của hợp đồng", rule.parentMilestone, value => set({ parentMilestone: value }))}
      </div></fieldset>
    {category && check("Đang dùng (bỏ chọn để ẩn khỏi danh sách chọn)", active, setActive)}
  </FormDialog>;
}
