"use client";
import { useEffect, useRef, useState } from "react";
import {
  money,
  internalApi,
  type BusinessOption,
  type CustomerOption,
  type DraftContent,
  type DraftMilestone,
} from "@/services/internal-api";
import { DateInput } from "@/components/ui/custom/date-input";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "./workspace.module.css";
import { NumberInput } from "./number-input";
import { paymentSummary, convertPayments, roundMoney } from "../../../Shared/draft-validation";
type Props = { content: DraftContent; change: (fn: (old: DraftContent) => DraftContent) => void };
export function PartyEditor({ content, change, useDraftFields }: Props & { useDraftFields?: boolean }) {
  const currentCustomer = useRef(content.customerId);
  currentCustomer.current = content.customerId;
  const [retry, setRetry] = useState(0);
  const [partyError, setPartyError] = useState("");
  const [businesses, setBusinesses] = useState<BusinessOption[]>([]),
    [error, setError] = useState("");
  const [form, setForm] = useState({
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
    }),
    [adding, setAdding] = useState(false),
    [busy, setBusy] = useState(false);
  // Auto-picks the only company once; later picks ask first (select).
  useEffect(() => {
    let active = true;
    setBusinesses([]);
    setAdding(false);
    setError("");
    if (!content.customerId || content.partyType !== "BUSINESS") return;
    internalApi<BusinessOption[]>(`/customers/${content.customerId}/businesses`)
      .then((x) => {
        if (active) {
          setBusinesses(x);
          setError("");
          if (x.length === 1 && !content.customerBusinessId) apply(x[0]);
        }
      })
      .catch((e) => {
        if (active) setError(e.message);
      });
    return () => {
      active = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [content.customerId, content.partyType, retry]);
  /** Bên A becomes the chosen company: its name, tax code, address, representative, phone and email (the contact person stays). */
  function apply(b: BusinessOption) {
    change((c) => ({
      ...c,
      partyType: "BUSINESS",
      customerBusinessId: b.id,
      fields: {
        ...c.fields,
        CUSTOMER_COMPANY: b.name,
        CUSTOMER_TAX_CODE: b.taxCode,
        CUSTOMER_ADDRESS: b.address,
        CUSTOMER_CONTACT_NAME: b.representative,
        CUSTOMER_CONTACT_PHONE: b.phone ?? "",
        CUSTOMER_EMAIL: b.email ?? "",
        CUSTOMER_CONTACT_TITLE: b.representativeTitle ?? "",
        CUSTOMER_FAX: b.fax ?? "",
        CUSTOMER_BANK_ACCOUNT_NUMBER: b.bankAccountNumber ?? "",
        CUSTOMER_BANK_NAME: b.bankName ?? "",
      },
    }));
  }
  function select(b: BusinessOption) {
    if (
      content.customerBusinessId &&
      !window.confirm("Đổi sang công ty đã chọn? Nội dung điều khoản viết cố định cần được kiểm tra lại.")
    )
      return;
    apply(b);
  }
  async function chooseType(partyType: string) {
    if (!window.confirm("Đổi loại bên giao dịch và cập nhật thông tin khách?")) return;
    setPartyError("");
    if (partyType === "PERSON") {
      try {
        const customers = await internalApi<CustomerOption[]>(
          `/customers?search=${encodeURIComponent(content.fields.CUSTOMER_CONTACT_PHONE || "")}`,
        );
        const customer = customers.find((c) => c.id === content.customerId);
        change((c) =>
          c.customerId !== content.customerId
            ? c
            : {
                ...c,
                partyType,
                customerBusinessId: null,
                fields: {
                  ...Object.fromEntries(Object.entries(c.fields).filter(([k]) => !k.startsWith("CUSTOMER_LIAISON_"))),
                  ...(customer?.fields ?? {}),
                },
              },
        );
      } catch (e) {
        if (currentCustomer.current === content.customerId) setPartyError((e as Error).message);
      }
    } else
      change((c) => ({
        ...c,
        partyType,
        customerBusinessId: null,
        fields: c.fields.CUSTOMER_LIAISON_PHONE
          ? c.fields
          : {
              ...c.fields,
              // The person chosen so far becomes the contact person of the company.
              CUSTOMER_LIAISON_NAME: c.fields.CUSTOMER_CONTACT_NAME ?? "",
              CUSTOMER_LIAISON_PHONE: c.fields.CUSTOMER_CONTACT_PHONE ?? "",
              CUSTOMER_LIAISON_EMAIL: c.fields.CUSTOMER_EMAIL ?? "",
            },
      }));
  }
  async function create() {
    const customerId = content.customerId;
    setBusy(true);
    setError("");
    try {
      const b = await internalApi<BusinessOption>(`/customers/${content.customerId}/businesses`, "POST", form);
      if (currentCustomer.current !== customerId) return;
      setBusinesses((bs) => [...bs, b]);
      setAdding(false);
      select(b);
    } catch (e) {
      if (currentCustomer.current === customerId) setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <div className={s.lineItem}>
      <label className={s.label}>
        Bên giao dịch
        <select
          aria-label="Loại bên giao dịch"
          className={ui.field}
          disabled={!content.customerId || busy}
          value={content.partyType ?? ""}
          onChange={(e) => void chooseType(e.target.value)}
        >
          <option value="">Chọn cá nhân hoặc doanh nghiệp</option>
          <option value="PERSON">Cá nhân</option>
          <option value="BUSINESS">Doanh nghiệp</option>
        </select>
      </label>
      {content.partyType === "BUSINESS" && (!useDraftFields || businesses.length > 0) && (
        <>
          <label className={s.label}>
            Tên công ty
            <select
              className={ui.field}
              value={content.customerBusinessId ?? ""}
              onChange={(e) => {
                const b = businesses.find((x) => x.id === e.target.value);
                if (b) select(b);
              }}
            >
              <option value="">Chọn công ty</option>
              {businesses.map((b) => (
                <option key={b.id} value={b.id}>
                  {b.name} — {b.taxCode}
                </option>
              ))}
            </select>
          </label>
          <button type="button" className={ui.secondaryButton} onClick={() => setAdding(!adding)}>
            Thêm công ty
          </button>
          {adding && (
            <div className={s.fields}>
              {(
                [
                  ["name", "Tên công ty"],
                  ["address", "Địa chỉ"],
                  ["phone", "SĐT công ty"],
                  ["fax", "Fax"],
                  ["taxCode", "Mã số thuế"],
                  ["representative", "Người đại diện công ty"],
                  ["representativeTitle", "Chức vụ người đại diện"],
                  ["bankAccountNumber", "Tài khoản số"],
                  ["bankName", "Tại ngân hàng"],
                  ["email", "Email công ty"],
                ] as const
              ).map(([key, label]) => (
                <label className={s.label} key={key}>
                  {label}
                  <input
                    className={ui.field}
                    value={form[key]}
                    onChange={(e) => setForm({ ...form, [key]: e.target.value })}
                  />
                </label>
              ))}
              <button type="button" className={ui.primaryButton} disabled={busy} onClick={() => void create()}>
                Lưu công ty
              </button>
            </div>
          )}
        </>
      )}
      {partyError && (
        <div role="alert" className={ui.error}>
          {partyError}
        </div>
      )}
      {content.partyType === "BUSINESS" && error && (
        <div role="alert" className={ui.error}>
          {error}
          <button type="button" className={ui.secondaryButton} onClick={() => setRetry((n) => n + 1)}>
            Tải lại danh sách công ty
          </button>
        </div>
      )}
    </div>
  );
}
export function PaymentEditor({ content, change }: Props) {
  const rows = content.milestones ?? [];
  const summary = paymentSummary(content);
  function switchMode(mode: "PERCENT" | "AMOUNT") {
    const converted = convertPayments(content, mode);
    if (
      rows.length &&
      !window.confirm(
        `Đổi sang ${mode === "AMOUNT" ? "số tiền" : "tỷ lệ"} theo tổng ${money(summary.total)} ₫? Kết quả: ${converted.map((m) => `${m.title}: ${mode === "AMOUNT" ? money(m.amount) + " ₫" : m.percent + "%"}`).join("; ")}`,
      )
    )
      return;
    change((c) => ({ ...c, paymentMode: mode, milestones: converted }));
  }
  function allocate(i: number) {
    const remaining =
      content.paymentMode === "AMOUNT"
        ? roundMoney(summary.total - rows.reduce((sum, m, j) => sum + (j === i ? 0 : m.amount), 0))
        : roundMoney(100 - rows.reduce((sum, m, j) => sum + (j === i ? 0 : m.percent), 0));
    if (remaining < 0 || (content.paymentMode !== "AMOUNT" && remaining > 100)) {
      window.alert("Các đợt khác đang vượt tổng; hãy giảm trước khi phân bổ.");
      return;
    }
    patch(i, content.paymentMode === "AMOUNT" ? { amount: remaining } : { percent: remaining });
  }
  const patch = (i: number, value: Partial<DraftMilestone>) =>
    change((c) => ({ ...c, milestones: (c.milestones ?? []).map((m, j) => (i === j ? { ...m, ...value } : m)) }));
  const add = (single = false) =>
    change((c) => ({
      ...c,
      paymentMode: single ? "PERCENT" : (c.paymentMode ?? "PERCENT"),
      milestones: [
        ...(single ? [] : (c.milestones ?? [])),
        {
          key: crypto.randomUUID(),
          title: single ? "Thanh toán toàn bộ" : `Đợt ${(c.milestones?.length ?? 0) + 1}`,
          termKey: c.terms.find((t) => /thanh toán/i.test(t.title))?.key ?? "",
          percent: single ? 100 : 0,
          amount: 0,
          anchor: "SIGNED",
          offsetDays: 0,
          dueDate: null,
          condition: "",
        },
      ],
    }));
  return (
    <section id="payment-schedule" tabIndex={-1} className={s.section}>
      <h2>Lịch thanh toán</h2>
      <div className={ui.notice} aria-live="polite">
        <p>
          Tổng giá trị hợp đồng: <strong>{money(summary.total)} ₫</strong>
        </p>
        <p>
          Đã phân bổ: {money(summary.allocated)} ₫{content.paymentMode !== "AMOUNT" ? ` (${summary.percent}%)` : ""}
        </p>
        <p>
          {summary.remaining > 0
            ? `Còn thiếu ${money(summary.remaining)} ₫`
            : summary.remaining < 0
              ? `Đang thừa ${money(-summary.remaining)} ₫`
              : "Đã phân bổ đủ số tiền"}
        </p>
      </div>
      <label className={s.label}>
        Cách phân bổ
        <select
          className={ui.field}
          value={content.paymentMode ?? "PERCENT"}
          onChange={(e) => switchMode(e.target.value as "PERCENT" | "AMOUNT")}
        >
          <option value="PERCENT">Theo tỷ lệ (%)</option>
          <option value="AMOUNT">Theo số tiền (VND)</option>
        </select>
      </label>
      {rows.map((m, i) => (
        <div key={m.key} className={`${s.lineItem} ${s.fieldsPair}`}>
          <label className={s.label}>
            Tên đợt
            <input className={ui.field} value={m.title} onChange={(e) => patch(i, { title: e.target.value })} />
          </label>
          <label className={s.label}>
            {content.paymentMode === "AMOUNT" ? "Số tiền" : "Tỷ lệ (%)"}
            <NumberInput
              className={ui.field}
              min={0}
              step={0.01}
              placeholder="0"
              zeroAsEmpty
              value={content.paymentMode === "AMOUNT" ? m.amount : m.percent}
              onValueChange={(v) =>
                patch(i, content.paymentMode === "AMOUNT" ? { amount: v ?? 0 } : { percent: v ?? 0 })
              }
            />
          </label>
          <label className={s.label}>
            Căn cứ tính hạn
            <select
              className={ui.field}
              value={m.anchor}
              onChange={(e) => patch(i, { anchor: e.target.value as DraftMilestone["anchor"], dueDate: null })}
            >
              <option value="SIGNED">Sau ngày ký đủ</option>
              <option value="HANDOVER">Sau ngày bàn giao</option>
              <option value="DATE">Ngày cụ thể</option>
            </select>
          </label>
          {m.anchor === "DATE" ? (
            <label className={s.label}>
              Ngày đến hạn
              <DateInput
                className={ui.field}
                value={m.dueDate ?? ""}
                onChange={(v) => patch(i, { dueDate: v || null })}
              />
            </label>
          ) : (
            <label className={s.label}>
              Số ngày lịch sau sự kiện
              <NumberInput
                className={ui.field}
                min={0}
                step={1}
                value={m.offsetDays}
                onValueChange={(v) => patch(i, { offsetDays: v ?? 0 })}
              />
            </label>
          )}
          <label className={s.label}>
            Điều kiện bổ sung
            <textarea
              className={ui.field}
              value={m.condition}
              onChange={(e) => patch(i, { condition: e.target.value })}
            />
          </label>
          <div className="flex flex-wrap gap-2">
            <button type="button" className={ui.secondaryButton} onClick={() => allocate(i)}>
              Phân bổ phần còn lại vào đợt này
            </button>
            <button
              type="button"
              className={ui.secondaryButton}
              onClick={() => change((c) => ({ ...c, milestones: (c.milestones ?? []).filter((_, j) => i !== j) }))}
            >
              Xóa đợt
            </button>
          </div>
        </div>
      ))}
      <button type="button" className={ui.secondaryButton} onClick={() => add()}>
        Thêm đợt thanh toán
      </button>
      {!rows.length && (
        <button type="button" className={ui.secondaryButton} onClick={() => add(true)}>
          Tạo một đợt 100%
        </button>
      )}
    </section>
  );
}
