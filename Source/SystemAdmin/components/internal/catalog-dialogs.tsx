"use client";
import { useEffect, useState, type ReactNode } from "react";
import {
  Dialog,
  DialogContent,
  DialogHeader,
  DialogTitle,
  DialogDescription,
  DialogFooter,
} from "@/components/ui/dialog";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import {
  internalApi,
  type BusinessOption,
  type CategoryOption,
  type CustomerPartyType,
  type CustomerRow,
  type DepartmentRow,
  type DocumentCategory,
  type ProductRow,
  type TemplateSummary,
} from "@/services/internal-api";
import { typeOptions, useDocumentCategories } from "@/components/internal/use-document-categories";
import type { DocumentRule } from "../../../Shared/document-rules";
import { cleanNumberText } from "../../../Shared/number-text";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import { CustomerCreateFields, customerCreateReady, newCustomer, PARTY_TYPE_LABELS } from "./customer-create-fields";

const field = "grid gap-2 text-sm font-medium";

/** Shared frame of the catalog dialogs: busy blocks closing, the server's message is shown under the form. */
function FormDialog({
  title,
  description,
  busy,
  error,
  ready,
  submit,
  onClose,
  onSubmit,
  children,
}: {
  title: string;
  description: string;
  busy: boolean;
  error: string;
  ready: boolean;
  submit: string;
  onClose: () => void;
  onSubmit: () => void;
  children: ReactNode;
}) {
  return (
    <Dialog
      open
      onOpenChange={(value) => {
        if (!busy && !value) onClose();
      }}
    >
      <DialogContent className="sm:max-w-xl max-h-[90vh] overflow-y-auto" onInteractOutside={(e) => e.preventDefault()}>
        <DialogHeader>
          <DialogTitle>{title}</DialogTitle>
          <DialogDescription>{description}</DialogDescription>
        </DialogHeader>
        {children}
        {error && (
          <p role="alert" className={ui.error}>
            {error}
          </p>
        )}
        <DialogFooter>
          <Button type="button" variant="outline" disabled={busy} onClick={onClose}>
            Hủy
          </Button>
          <Button type="button" disabled={busy || !ready} onClick={onSubmit}>
            {busy ? "Đang lưu…" : submit}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

function useSave<T>(onSaved: (result: T) => void) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  async function save(run: () => Promise<T>) {
    setBusy(true);
    setError("");
    try {
      onSaved(await run());
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return { busy, error, save };
}

const emptyCompany = {
  name: "",
  taxCode: "",
  address: "",
  representative: "",
  representativeTitle: "",
  phone: "",
  fax: "",
  email: "",
  bankAccountNumber: "",
  bankName: "",
};

export function CustomerFormDialog({
  customer,
  onClose,
  onSaved,
  createUrl = "/crm/customers",
}: {
  customer: CustomerRow | null;
  onClose: () => void;
  onSaved: (row: CustomerRow) => void;
  createUrl?: string;
}) {
  const [name, setName] = useState(customer?.name ?? "");
  const [phone, setPhone] = useState(customer?.phone ?? "");
  const [email, setEmail] = useState(customer?.email ?? "");
  const [address, setAddress] = useState(customer?.address ?? "");
  const [tax, setTax] = useState(customer?.taxIdentifier ?? "");
  const [partyType, setPartyType] = useState<CustomerPartyType>(
    customer?.partyType ?? (customer?.businessCount ? "BUSINESS" : "PERSON"),
  );
  const [groupName, setGroupName] = useState(customer?.groupName ?? "");
  const [contactTitle, setContactTitle] = useState(customer?.contactTitle ?? "");
  const [holder, setHolder] = useState({
    name: customer?.holder?.name ?? "",
    phone: customer?.holder?.phone ?? "",
    email: customer?.holder?.email ?? "",
    bankAccountNumber: customer?.holder?.bankAccountNumber ?? "",
    bankName: customer?.holder?.bankName ?? "",
  });
  const [createForm, setCreateForm] = useState(newCustomer);
  const [businesses, setBusinesses] = useState<BusinessOption[] | null>(null);
  const [adding, setAdding] = useState(false);
  const [addBusy, setAddBusy] = useState(false);
  const [addError, setAddError] = useState("");
  const [company, setCompany] = useState(emptyCompany);
  const { busy, error, save } = useSave(onSaved);
  const creating = customer === null;
  const business = partyType !== "PERSON";
  useEffect(() => {
    if (customer)
      void internalApi<BusinessOption[]>(`/crm/customers/${customer.id}/businesses`)
        .then(setBusinesses)
        .catch(() => setBusinesses([]));
  }, [customer]);
  const ready = creating
    ? customerCreateReady(createForm)
    : !!name.trim() && !!phone.trim() && (partyType !== "GROUP" || !!groupName.trim());
  async function addCompany() {
    if (!customer) return;
    setAddBusy(true);
    setAddError("");
    try {
      const added = await internalApi<BusinessOption>(`/crm/customers/${customer.id}/businesses`, "POST", company);
      setBusinesses((list) => [...(list ?? []), added]);
      setAdding(false);
      setCompany(emptyCompany);
    } catch (e) {
      setAddError((e as Error).message);
    } finally {
      setAddBusy(false);
    }
  }
  return (
    <FormDialog
      title={creating ? "Thêm khách hàng" : `Sửa ${customer.name}`}
      busy={busy}
      error={error}
      ready={ready}
      submit={creating ? "Thêm khách hàng" : "Lưu thay đổi"}
      onClose={onClose}
      description={
        creating
          ? "Khách dùng số điện thoại này để đăng nhập cổng khách hàng. Có email thì khách nhận thư mời kèm nút đặt mật khẩu."
          : "Đổi số điện thoại hoặc email thì khách phải xác minh lại ở lần đăng nhập kế tiếp."
      }
      onSubmit={() =>
        void save(() =>
          creating
            ? internalApi<CustomerRow>(createUrl, "POST", createForm)
            : internalApi<CustomerRow>(`/crm/customers/${customer.id}`, "PUT", {
                name,
                phone,
                email,
                address,
                taxIdentifier: tax,
                partyType,
                groupName,
                contactTitle,
                holder: business ? null : holder,
              }),
        )
      }
    >
      {creating ? (
        <CustomerCreateFields value={createForm} onChange={setCreateForm} busy={busy} />
      ) : (
        <div className="grid gap-4 sm:grid-cols-2">
          <label className={`${field} sm:col-span-2`}>
            Loại khách hàng
            <select
              className={ui.field}
              value={partyType}
              disabled={busy}
              onChange={(e) => setPartyType(e.target.value as CustomerPartyType)}
            >
              {(Object.keys(PARTY_TYPE_LABELS) as CustomerPartyType[]).map((type) => (
                <option key={type} value={type}>
                  {PARTY_TYPE_LABELS[type]}
                </option>
              ))}
            </select>
          </label>
          {partyType === "GROUP" && (
            <label className={`${field} sm:col-span-2`}>
              Tên tổng công ty *
              <Input
                required
                maxLength={500}
                value={groupName}
                disabled={busy}
                onChange={(e) => setGroupName(e.target.value)}
              />
            </label>
          )}
          <strong className="text-sm sm:col-span-2">Người liên hệ</strong>
          <label className={field}>
            Họ tên người liên hệ *
            <Input required maxLength={200} value={name} disabled={busy} onChange={(e) => setName(e.target.value)} />
          </label>
          <label className={field}>
            Chức vụ
            <Input
              maxLength={200}
              value={contactTitle}
              disabled={busy}
              onChange={(e) => setContactTitle(e.target.value)}
            />
          </label>
          <label className={field}>
            Số điện thoại (đăng nhập) *
            <Input
              required
              type="tel"
              maxLength={20}
              value={phone}
              disabled={busy}
              placeholder="Số điện thoại"
              onChange={(e) => setPhone(e.target.value)}
            />
          </label>
          <label className={field}>
            Email
            <Input
              type="email"
              maxLength={255}
              value={email}
              disabled={busy}
              onChange={(e) => setEmail(e.target.value)}
            />
          </label>
          {business && (
            <label className={`${field} sm:col-span-2`}>
              Địa chỉ
              <Input maxLength={1000} value={address} disabled={busy} onChange={(e) => setAddress(e.target.value)} />
            </label>
          )}
          {!business && (
            <>
              <strong className="text-sm sm:col-span-2">Người đứng tên hợp đồng</strong>
              <label className={`${field} sm:col-span-2`}>
                Họ và tên người đứng tên
                <Input
                  maxLength={200}
                  value={holder.name}
                  disabled={busy}
                  onChange={(e) => setHolder({ ...holder, name: e.target.value })}
                />
              </label>
              <label className={`${field} sm:col-span-2`}>
                Địa chỉ
                <Input maxLength={1000} value={address} disabled={busy} onChange={(e) => setAddress(e.target.value)} />
              </label>
              <label className={field}>
                Điện thoại
                <Input
                  type="tel"
                  maxLength={20}
                  value={holder.phone}
                  disabled={busy}
                  onChange={(e) => setHolder({ ...holder, phone: e.target.value })}
                />
              </label>
              <label className={field}>
                Email
                <Input
                  type="email"
                  maxLength={255}
                  value={holder.email}
                  disabled={busy}
                  onChange={(e) => setHolder({ ...holder, email: e.target.value })}
                />
              </label>
              <label className={field}>
                Mã số thuế cá nhân
                <Input maxLength={20} value={tax} disabled={busy} onChange={(e) => setTax(e.target.value)} />
              </label>
              <label className={field}>
                Tài khoản số
                <Input
                  maxLength={50}
                  value={holder.bankAccountNumber}
                  disabled={busy}
                  onChange={(e) => setHolder({ ...holder, bankAccountNumber: e.target.value })}
                />
              </label>
              <label className={`${field} sm:col-span-2`}>
                Tại ngân hàng
                <Input
                  maxLength={500}
                  value={holder.bankName}
                  disabled={busy}
                  onChange={(e) => setHolder({ ...holder, bankName: e.target.value })}
                />
              </label>
            </>
          )}
        </div>
      )}
      {!creating && business && (
        <div className="grid gap-2 text-sm">
          <strong>{partyType === "GROUP" ? "Công ty con" : "Công ty"}</strong>
          {businesses === null ? (
            <span className="text-muted-foreground">Đang tải…</span>
          ) : businesses.length === 0 ? (
            <span className="text-muted-foreground">Chưa có công ty.</span>
          ) : (
            <ul className="grid gap-1">
              {businesses.map((b) => (
                <li key={b.id}>
                  {b.name}{" "}
                  <span className="text-muted-foreground">
                    · MST {b.taxCode}
                    {b.representative && ` · Đại diện: ${b.representative}`}
                  </span>
                </li>
              ))}
            </ul>
          )}
          {business && (
            <Button
              type="button"
              variant="outline"
              className="w-fit"
              disabled={busy || addBusy}
              onClick={() => setAdding((v) => !v)}
            >
              {adding ? "Đóng" : partyType === "GROUP" ? "Thêm công ty con" : "Thêm công ty"}
            </Button>
          )}
          {adding && (
            <div className="grid gap-3 rounded-md border p-3 sm:grid-cols-2">
              {(
                [
                  ["name", "Tên công ty *", 1000],
                  ["address", "Địa chỉ *", 1000],
                  ["phone", "SĐT công ty", 20],
                  ["fax", "Fax", 50],
                  ["taxCode", "Mã số thuế *", 20],
                  ["representative", "Người đại diện công ty *", 200],
                  ["representativeTitle", "Chức vụ người đại diện", 200],
                  ["bankAccountNumber", "Tài khoản số", 50],
                  ["bankName", "Tại ngân hàng", 500],
                  ["email", "Email công ty", 255],
                ] as const
              ).map(([key, label, max]) => (
                <label key={key} className={field}>
                  {label}
                  <Input
                    maxLength={max}
                    value={company[key]}
                    disabled={addBusy}
                    onChange={(e) => setCompany({ ...company, [key]: e.target.value })}
                  />
                </label>
              ))}
              {addError && (
                <p role="alert" className={`${ui.error} sm:col-span-2`}>
                  {addError}
                </p>
              )}
              <Button
                type="button"
                className="w-fit"
                disabled={
                  addBusy ||
                  !company.name.trim() ||
                  !company.taxCode.trim() ||
                  !company.representative.trim() ||
                  !company.address.trim()
                }
                onClick={() => void addCompany()}
              >
                {addBusy ? "Đang lưu…" : "Lưu công ty"}
              </Button>
            </div>
          )}
        </div>
      )}
    </FormDialog>
  );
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
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [outcome, setOutcome] = useState<{ phone: string | null; password: string | null } | null>(null);

  const handleSend = async (reset: boolean) => {
    setBusy(true);
    setError("");
    setOutcome(null);
    try {
      const res = await internalApi<{
        emailSent: boolean;
        emailMasked: string | null;
        developmentPhone: string | null;
        developmentPassword: string | null;
      }>(`/customers/${customer.id}/${reset ? "reset-temp-password" : "account"}`, "POST");
      if (res.emailSent) onSent(res.emailMasked ?? customer.email ?? "email khách hàng");
      else setOutcome({ phone: res.developmentPhone, password: res.developmentPassword });
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog
      open
      onOpenChange={(open) => {
        if (!busy && !open) onClose();
      }}
    >
      <DialogContent className="sm:max-w-lg" onInteractOutside={(e) => e.preventDefault()}>
        <DialogHeader>
          <DialogTitle>Gửi thông tin tài khoản khách hàng</DialogTitle>
          <DialogDescription>
            Hệ thống tự tạo mật khẩu tạm an toàn và gửi đến email nhận hợp đồng của khách hàng.
          </DialogDescription>
        </DialogHeader>

        <div className="grid gap-4 py-2 text-sm">
          <div className="grid gap-1">
            <span className="font-medium text-foreground">Khách hàng</span>
            <div className="rounded-md bg-muted px-3 py-2 font-semibold">{customer.name}</div>
          </div>

          <div className="grid gap-1">
            <span className="font-medium text-foreground">Email nhận thông tin</span>
            <div className="rounded-md bg-muted px-3 py-2 text-muted-foreground">
              {customer.email ?? "Chưa có email"}
            </div>
          </div>

          <div className="grid gap-1">
            <span className="font-medium text-foreground">Tên đăng nhập</span>
            <div className="rounded-md bg-muted px-3 py-2 text-muted-foreground">{customer.phone}</div>
          </div>

          <div className="rounded-md border-l-4 border-amber-500 bg-amber-50 p-3 text-xs text-amber-800 dark:bg-amber-950/40 dark:text-amber-300">
            Mật khẩu tạm chỉ gửi qua email và khách phải đổi mật khẩu sau lần đăng nhập đầu tiên. Chọn “Tạo tài khoản”
            lần đầu; nếu khách đã có tài khoản, chọn “Cấp lại mật khẩu tạm”.
          </div>
        </div>

        {error && (
          <p role="alert" className={ui.error}>
            {error}
          </p>
        )}
        {outcome && (
          <div role="alert" className={ui.error}>
            Không gửi được email đến khách hàng.{" "}
            {outcome.phone && outcome.password ? (
              <>
                Mật khẩu tạm (chỉ hiển thị trong môi trường phát triển): <strong>{outcome.phone}</strong> ·{" "}
                <strong>{outcome.password}</strong>
              </>
            ) : (
              "Mật khẩu tạm đã được cập nhật; cần xử lý cấu hình email trước khi gửi lại."
            )}
          </div>
        )}

        <DialogFooter>
          <Button type="button" variant="outline" disabled={busy} onClick={onClose}>
            Hủy
          </Button>
          <Button type="button" variant="outline" disabled={busy} onClick={() => void handleSend(true)}>
            {busy ? "Đang xử lý…" : "Cấp lại mật khẩu tạm"}
          </Button>
          <Button type="button" disabled={busy} onClick={() => void handleSend(false)}>
            {busy ? "Đang xử lý…" : "Tạo tài khoản"}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

export function ProductFormDialog({
  product,
  categories,
  onClose,
  onSaved,
}: {
  product: ProductRow | null;
  categories: CategoryOption[];
  onClose: () => void;
  onSaved: (row: ProductRow) => void;
}) {
  const [code, setCode] = useState(product?.code ?? "");
  const [name, setName] = useState(product?.name ?? "");
  const [unit, setUnit] = useState(product?.unit ?? "");
  const [categoryId, setCategoryId] = useState(product?.categoryId?.toString() ?? "");
  const [price, setPrice] = useState(product?.price?.toString() ?? "");
  const [description, setDescription] = useState(product?.description ?? "");
  const { busy, error, save } = useSave(onSaved);
  const creating = product === null;
  const body = () => ({
    code,
    name,
    unit,
    categoryId: categoryId ? Number(categoryId) : null,
    price: price === "" ? null : Number(price),
    description,
  });
  return (
    <FormDialog
      title={creating ? "Thêm sản phẩm" : `Sửa ${product.name}`}
      description="Giá đề xuất được gợi ý khi nhân viên thêm sản phẩm vào hợp đồng nháp."
      busy={busy}
      error={error}
      ready={!!name.trim() && (price === "" || Number(price) >= 0)}
      submit={creating ? "Thêm sản phẩm" : "Lưu thay đổi"}
      onClose={onClose}
      onSubmit={() =>
        void save(() =>
          creating
            ? internalApi<ProductRow>("/catalog/products", "POST", body())
            : internalApi<ProductRow>(`/catalog/products/${product.id}`, "PUT", body()),
        )
      }
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <label className={field}>
          Mã sản phẩm
          <Input maxLength={20} value={code} disabled={busy} onChange={(e) => setCode(e.target.value.toUpperCase())} />
        </label>
        <label className={field}>
          Danh mục
          <select
            className={ui.field}
            value={categoryId}
            disabled={busy}
            onChange={(e) => setCategoryId(e.target.value)}
          >
            <option value="">Không phân loại</option>
            {categories.map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
        </label>
        <label className={`${field} sm:col-span-2`}>
          Tên sản phẩm *
          <Input required maxLength={500} value={name} disabled={busy} onChange={(e) => setName(e.target.value)} />
        </label>
        <label className={field}>
          Đơn vị tính
          <Input
            maxLength={100}
            value={unit}
            disabled={busy}
            placeholder="Đơn vị tính"
            onChange={(e) => setUnit(e.target.value)}
          />
        </label>
        <label className={field}>
          Giá đề xuất (VND)
          <Input
            type="text"
            inputMode="decimal"
            autoComplete="off"
            value={price}
            disabled={busy}
            onChange={(e) => setPrice(cleanNumberText(e.target.value, { decimals: 2 }))}
          />
        </label>
        <label className={`${field} sm:col-span-2`}>
          Mô tả ngắn
          <textarea
            className={ui.field}
            rows={3}
            maxLength={2000}
            value={description}
            disabled={busy}
            onChange={(e) => setDescription(e.target.value)}
          />
        </label>
      </div>
    </FormDialog>
  );
}

/** Name, document type and parent of a template; its Word content is replaced through the Word editor. */
export function TemplateInfoDialog({
  template,
  parents,
  onClose,
  onSaved,
}: {
  template: TemplateSummary;
  parents: TemplateSummary[];
  onClose: () => void;
  onSaved: (row: TemplateSummary) => void;
}) {
  const [name, setName] = useState(template.name);
  const [documentType, setDocumentType] = useState(template.documentType);
  const categories = useDocumentCategories();
  const [parentId, setParentId] = useState(template.parentTemplateId ?? "");
  // Fields a document made from this template must fill before it is sent; the type's own rules (dates, items…) come on top.
  const [required, setRequired] = useState(
    () => new Set((template.fields ?? []).filter((f) => f.required).map((f) => f.key)),
  );
  const { busy, error, save } = useSave(onSaved);
  // A contract template is never a child; a child hangs under an active contract template other than itself.
  const choices = parents.filter((p) => p.active && p.documentType === 1 && p.id !== template.id);
  return (
    <FormDialog
      title={`Sửa ${template.name}`}
      description="Nội dung Word được thay ở nút Thay file Word; văn bản đã tạo giữ nguyên nội dung cũ."
      busy={busy}
      error={error}
      ready={!!name.trim()}
      submit="Lưu thay đổi"
      onClose={onClose}
      onSubmit={() =>
        void save(() =>
          internalApi<TemplateSummary>(`/contract-templates/${template.id}`, "PUT", {
            name,
            documentType,
            parentTemplateId: documentType === 1 || !parentId ? null : parentId,
            requiredFields: template.fields ? [...required] : null,
          }),
        )
      }
    >
      <label className={field}>
        Tên mẫu *
        <Input required maxLength={500} value={name} disabled={busy} onChange={(e) => setName(e.target.value)} />
      </label>
      <div className="grid gap-4 sm:grid-cols-2">
        <label className={field}>
          Loại văn bản *
          <select
            className={ui.field}
            value={documentType}
            disabled={busy || template.childCount > 0}
            onChange={(e) => setDocumentType(Number(e.target.value))}
          >
            {typeOptions(categories, template.documentType).map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
          {template.childCount > 0 && (
            <span className="text-xs font-normal text-muted-foreground">
              Mẫu đang có {template.childCount} mẫu con nên giữ loại Hợp đồng.
            </span>
          )}
        </label>
        <label className={field}>
          Mẫu hợp đồng cha
          <select
            className={ui.field}
            value={documentType === 1 ? "" : parentId}
            disabled={busy || documentType === 1}
            onChange={(e) => setParentId(e.target.value)}
          >
            <option value="">Không gắn mẫu cha</option>
            {choices.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        </label>
      </div>
      {!!template.fields?.length && (
        <fieldset className={field} disabled={busy}>
          <legend>Trường bắt buộc trước khi gửi khách</legend>
          <span className="text-xs font-normal text-muted-foreground">
            Văn bản tạo từ mẫu này phải điền đủ các trường được chọn. Văn bản đã tạo giữ quy định cũ.
          </span>
          <div className="grid gap-2 sm:grid-cols-2">
            {template.fields.map((f) => (
              <label key={f.key} className="flex items-center gap-2 text-sm font-normal">
                <input
                  type="checkbox"
                  checked={required.has(f.key)}
                  onChange={(e) =>
                    setRequired((old) => {
                      const next = new Set(old);
                      if (e.target.checked) next.add(f.key);
                      else next.delete(f.key);
                      return next;
                    })
                  }
                />
                {f.label}
              </label>
            ))}
          </div>
        </fieldset>
      )}
    </FormDialog>
  );
}

export function DepartmentFormDialog({
  department,
  onClose,
  onSaved,
}: {
  department: DepartmentRow;
  onClose: () => void;
  onSaved: (row: DepartmentRow) => void;
}) {
  const [name, setName] = useState(department.name);
  const [description, setDescription] = useState(department.description ?? "");
  const { busy, error, save } = useSave(onSaved);
  return (
    <FormDialog
      title={`Sửa ${department.name}`}
      description={`Mã ${department.code} và màn hình của phòng được cố định; quản lý và nhân viên đổi ở trang Nhân viên & phân quyền.`}
      busy={busy}
      error={error}
      ready={!!name.trim()}
      submit="Lưu thay đổi"
      onClose={onClose}
      onSubmit={() =>
        void save(() => internalApi<DepartmentRow>(`/org/departments/${department.id}`, "PUT", { name, description }))
      }
    >
      <label className={field}>
        Tên phòng ban *
        <Input required maxLength={500} value={name} disabled={busy} onChange={(e) => setName(e.target.value)} />
      </label>
      <label className={field}>
        Mô tả
        <textarea
          className={ui.field}
          rows={3}
          maxLength={2000}
          value={description}
          disabled={busy}
          onChange={(e) => setDescription(e.target.value)}
        />
      </label>
    </FormDialog>
  );
}

/** Add or change a document type (Loại văn bản) and what a document of it needs before it is sent. */
export function DocumentCategoryDialog({
  category,
  onClose,
  onSaved,
}: {
  category: DocumentCategory | null;
  onClose: () => void;
  onSaved: (row: DocumentCategory) => void;
}) {
  const start: Omit<DocumentRule, "type" | "name"> = category?.rule ?? {
    effectiveLabel: "Ngày lập",
    effectiveRequired: true,
    expireShown: false,
    expireLabel: "",
    expireRequired: false,
    itemsLabel: "Nội dung",
    itemsRequired: false,
    itemPrices: false,
    amountRequired: false,
    milestones: false,
    milestonesRequired: false,
    parentMilestone: false,
  };
  const [name, setName] = useState(category?.name ?? "");
  const [active, setActive] = useState(category?.active ?? true);
  const [rule, setRule] = useState<Omit<DocumentRule, "type" | "name">>({ ...start });
  const [numberCode, setNumberCode] = useState(category?.numberCode ?? "");
  const code = numberCode.trim().toUpperCase();
  const codeValid = /^[A-Z0-9Đ]{1,10}$/.test(code);
  const set = (patch: Partial<typeof rule>) => setRule((old) => ({ ...old, ...patch }));
  const { busy, error, save } = useSave(onSaved);
  const check = (label: string, value: boolean, onChange: (value: boolean) => void, disabled = false) => (
    <label className="flex items-center gap-2 text-sm font-normal">
      <input type="checkbox" checked={value} disabled={busy || disabled} onChange={(e) => onChange(e.target.checked)} />
      {label}
    </label>
  );
  return (
    <FormDialog
      title={category ? `Sửa ${category.name}` : "Thêm loại văn bản"}
      description="Quy tắc áp dụng cho văn bản tạo mới từ các mẫu thuộc loại này; văn bản đã tạo giữ quy tắc cũ."
      busy={busy}
      error={error}
      ready={
        !!name.trim() &&
        codeValid &&
        !!rule.effectiveLabel.trim() &&
        !!rule.itemsLabel.trim() &&
        (!rule.expireShown || !!rule.expireLabel.trim())
      }
      submit={category ? "Lưu thay đổi" : "Thêm loại văn bản"}
      onClose={onClose}
      onSubmit={() =>
        void save(() =>
          internalApi<DocumentCategory>(
            category ? `/document-categories/${category.id}` : "/document-categories",
            category ? "PUT" : "POST",
            { name, active, numberCode: code, ...rule },
          ),
        )
      }
    >
      <label className={field}>
        Tên loại văn bản *
        <Input
          required
          maxLength={200}
          value={name}
          disabled={busy}
          placeholder="Tên loại văn bản"
          onChange={(e) => setName(e.target.value)}
        />
      </label>
      <label className={field}>
        Mã loại trong số hợp đồng *
        <Input
          required
          maxLength={10}
          value={numberCode}
          disabled={busy}
          placeholder="Mã loại văn bản"
          aria-invalid={!!numberCode && !codeValid}
          onChange={(e) => setNumberCode(e.target.value.toUpperCase())}
        />
        <span className="text-xs font-normal text-muted-foreground">
          Tối đa 10 chữ cái A–Z, Đ hoặc chữ số. Số văn bản sẽ có dạng DTC-{code || "NT"}-ngày-số thứ tự.
        </span>
      </label>
      <fieldset className="grid gap-3" disabled={busy}>
        <legend className="mb-2 text-sm font-semibold">Ngày trên văn bản</legend>
        <div className="grid items-start gap-4 sm:grid-cols-2">
          <label className={field}>
            Tên ngày thứ nhất *
            <Input
              maxLength={100}
              value={rule.effectiveLabel}
              placeholder="Ngày hiệu lực, Ngày bàn giao…"
              onChange={(e) => set({ effectiveLabel: e.target.value })}
            />
            {check("Bắt buộc", rule.effectiveRequired, (value) => set({ effectiveRequired: value }))}
          </label>
          <label className={field}>
            Tên ngày thứ hai
            <Input
              maxLength={100}
              value={rule.expireLabel}
              disabled={!rule.expireShown}
              placeholder="Ngày hết hạn, Hạn thanh toán…"
              onChange={(e) => set({ expireLabel: e.target.value })}
            />
            {check("Có ngày này", rule.expireShown, (value) =>
              set({ expireShown: value, expireRequired: value && rule.expireRequired }),
            )}
            {check("Bắt buộc", rule.expireRequired, (value) => set({ expireRequired: value }), !rule.expireShown)}
          </label>
        </div>
      </fieldset>
      <fieldset className="grid gap-3" disabled={busy}>
        <legend className="mb-2 text-sm font-semibold">Bảng nội dung</legend>
        <label className={field}>
          Tên bảng *
          <Input
            maxLength={100}
            value={rule.itemsLabel}
            placeholder="Danh mục bàn giao, Khoản thu…"
            onChange={(e) => set({ itemsLabel: e.target.value })}
          />
        </label>
        <div className="grid gap-2 sm:grid-cols-2">
          {check("Phải có ít nhất một dòng", rule.itemsRequired, (value) => set({ itemsRequired: value }))}
          {check("Có đơn giá và tổng tiền", rule.itemPrices, (value) =>
            set({
              itemPrices: value,
              amountRequired: value && rule.amountRequired,
              milestones: value && rule.milestones,
            }),
          )}
          {check(
            "Tổng tiền phải lớn hơn 0",
            rule.amountRequired,
            (value) => set({ amountRequired: value }),
            !rule.itemPrices,
          )}
        </div>
      </fieldset>
      <fieldset className="grid gap-3" disabled={busy}>
        <legend className="mb-2 text-sm font-semibold">Thanh toán</legend>
        <div className="grid gap-3">
          {check(
            "Có lịch thanh toán",
            rule.milestones,
            (value) => set({ milestones: value, milestonesRequired: value ? rule.milestonesRequired : false }),
            !rule.itemPrices,
          )}
          <label className={field}>
            Khi nào bắt buộc có lịch thanh toán
            <select
              className={ui.field}
              disabled={busy || !rule.milestones}
              value={rule.milestonesRequired === null ? "ITEMS" : rule.milestonesRequired ? "ALWAYS" : "NEVER"}
              onChange={(e) =>
                set({ milestonesRequired: e.target.value === "ITEMS" ? null : e.target.value === "ALWAYS" })
              }
            >
              <option value="ALWAYS">Luôn bắt buộc</option>
              <option value="ITEMS">Bắt buộc khi có dòng</option>
              <option value="NEVER">Không bắt buộc</option>
            </select>
          </label>
          {check("Phải chọn đợt thanh toán của hợp đồng", rule.parentMilestone, (value) =>
            set({ parentMilestone: value }),
          )}
        </div>
      </fieldset>
      {category && check("Đang dùng (bỏ chọn để ẩn khỏi danh sách chọn)", active, setActive)}
    </FormDialog>
  );
}
