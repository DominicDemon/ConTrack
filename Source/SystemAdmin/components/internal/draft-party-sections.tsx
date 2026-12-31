"use client";
import { Building2, Plus, RefreshCw, Users } from "lucide-react";
import type { DraftContent, DraftRecord, TemplateDefinition } from "@/services/internal-api";
import { fieldRequired } from "../../../Shared/draft-validation";
import { PartyEditor } from "./draft-details";
import { Field, type ChangeDraft } from "./draft-fields";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import type { DraftCustomer } from "./use-draft-customer";
import s from "./workspace.module.css";

/** Same list as InternalDraftPolicy.EnglishFieldKeys: what reads differently in English; numbers and codes are shared. */
const ENGLISH_FIELDS = [
  "CUSTOMER_COMPANY",
  "CUSTOMER_ADDRESS",
  "CUSTOMER_CONTACT_TITLE",
  "CUSTOMER_BANK_NAME",
  "PROVIDER_LEGAL_NAME",
  "PROVIDER_ADDRESS",
  "PROVIDER_REPRESENTATIVE_TITLE",
  "PROVIDER_BANK_NAME",
];
/** An address, and the company name above it, are long. */
const isWide = (key: string) => key.endsWith("_ADDRESS") || key.endsWith("_COMPANY");
/** Bên A in the order a contract's party block lists it; a key not listed keeps its place after these. */
const PARTY_ORDER = [
  "CUSTOMER_COMPANY",
  "CUSTOMER_ADDRESS",
  "CUSTOMER_CONTACT_PHONE",
  "CUSTOMER_FAX",
  "CUSTOMER_TAX_CODE",
  "CUSTOMER_CONTACT_NAME",
  "CUSTOMER_CONTACT_TITLE",
  "CUSTOMER_BANK_ACCOUNT_NUMBER",
  "CUSTOMER_BANK_NAME",
  "CUSTOMER_EMAIL",
];
const partyRank = (key: string) => {
  const i = PARTY_ORDER.indexOf(key);
  return i < 0 ? PARTY_ORDER.length : i;
};
/** A company's fax and representative's title mean nothing for a person, unless the draft already has them. */
const COMPANY_ONLY = ["CUSTOMER_FAX", "CUSTOMER_CONTACT_TITLE"];

/** Bên A labels by party: a business names its company and representative; old templates still carry "Tên bên khách hàng". */
function partyLabel(key: string, business: boolean): string | undefined {
  const labels: Record<string, [string, string]> = {
    CUSTOMER_COMPANY: ["Tên công ty", "Tên khách hàng"],
    CUSTOMER_CONTACT_NAME: ["Người đại diện công ty", "Họ và tên"],
    CUSTOMER_CONTACT_PHONE: ["SĐT công ty", "Số điện thoại"],
    CUSTOMER_EMAIL: ["Email công ty", "Email"],
    CUSTOMER_ADDRESS: ["Địa chỉ công ty", "Địa chỉ"],
    CUSTOMER_CONTACT_TITLE: ["Chức vụ người đại diện", "Chức vụ"],
    CUSTOMER_FAX: ["Fax", "Fax"],
    CUSTOMER_BANK_ACCOUNT_NUMBER: ["Tài khoản số", "Tài khoản số"],
    CUSTOMER_BANK_NAME: ["Tại ngân hàng", "Tại ngân hàng"],
  };
  return labels[key]?.[business ? 0 : 1];
}

/** The contact person of a business or a person: works with us, gets the review link and the OTP, never in the contract.
 * Typed only while quick-creating the customer; otherwise read from the customer account. */
function ContactPerson({
  content,
  editing,
  setField,
}: {
  content: DraftContent;
  editing: boolean;
  setField: (key: string, value: string) => void;
}) {
  const f = content.fields;
  const rows: [string, string, boolean][] = [
    ["CUSTOMER_LIAISON_NAME", "Họ tên", true],
    ["CUSTOMER_LIAISON_TITLE", "Chức vụ", false],
    ["CUSTOMER_LIAISON_PHONE", "SĐT (đăng nhập cổng khách hàng)", true],
    ["CUSTOMER_LIAISON_EMAIL", "Email", false],
  ];
  if (!editing && !rows.some(([key]) => f[key]?.trim())) return null;
  return (
    <div className={s.lineItem}>
      <strong>Người liên hệ</strong>
      {editing ? (
        rows.map(([key, label, required]) => (
          <Field key={key} label={label} required={required}>
            <input
              className={ui.field}
              maxLength={key.endsWith("EMAIL") ? 255 : 200}
              value={f[key] ?? ""}
              onChange={(e) => setField(key, e.target.value)}
            />
          </Field>
        ))
      ) : (
        <p>
          {[f.CUSTOMER_LIAISON_NAME, f.CUSTOMER_LIAISON_TITLE, f.CUSTOMER_LIAISON_PHONE, f.CUSTOMER_LIAISON_EMAIL]
            .filter((v) => v?.trim())
            .join(" · ")}
        </p>
      )}
    </div>
  );
}

type PartyProps = { content: DraftContent; change: ChangeDraft; setField: (key: string, value: string) => void };

/** A party field, plus its English wording for a bilingual contract (names, addresses, positions, banks). */
function PartyField({
  field,
  content,
  change,
  setField,
}: PartyProps & { field: TemplateDefinition["fields"][number] }) {
  const f = {
    ...field,
    label: partyLabel(field.key, content.partyType === "BUSINESS") ?? field.label,
    required: fieldRequired(field, content.partyType),
  };
  return (
    <>
      <Field
        wide={isWide(f.key)}
        required={f.required}
        label={f.label + (f.required && !content.fields[f.key]?.trim() ? " · cần hoàn thiện" : "")}
      >
        <input
          maxLength={4000}
          className={ui.field}
          value={content.fields[f.key] ?? ""}
          onChange={(e) => setField(f.key, e.target.value)}
        />
      </Field>
      {content.languageMode === "VI_EN" && ENGLISH_FIELDS.includes(f.key) && (
        <Field wide={isWide(f.key)} label={`${f.label} (tiếng Anh)`}>
          <input
            maxLength={4000}
            className={ui.field}
            lang="en"
            value={content.fieldsEn?.[f.key] ?? ""}
            onChange={(e) => {
              const value = e.target.value;
              change((c) => ({ ...c, fieldsEn: { ...c.fieldsEn, [f.key]: value } }));
            }}
          />
        </Field>
      )}
    </>
  );
}

/** Khách hàng · Bên A: find, choose or quickly create the customer. */
export function CustomerSection({
  id,
  content,
  change,
  setField,
  customer,
  record,
  renewal,
  attached,
}: PartyProps & {
  id?: string;
  customer: DraftCustomer;
  record: DraftRecord | null;
  renewal: DraftRecord | null;
  /** Its customer comes from the contract it is attached to. */ attached: boolean;
}) {
  const {
    customers,
    setCustomers,
    customerSearch,
    setCustomerSearch,
    searching,
    setSearching,
    lookupError,
    setLookupError,
    creatingCustomer,
    setCreatingCustomer,
    groupName,
    setGroupName,
    groupCustomer,
    setGroupCustomer,
    customerBusy,
    setCustomerCreateError,
    customerNotice,
    numberSetup,
    selectCustomer,
    refillCustomer,
  } = customer;
  return (
    <section id="customer-fields" tabIndex={-1} className={s.section}>
      <h2>
        <Users />
        Khách hàng · Bên A
      </h2>
      <div className={s.fields}>
        {!id && !attached && !renewal && (
          <>
            <Field label="Tìm khách hàng">
              <input
                type="search"
                className={ui.field}
                placeholder="Nhập email, mã số thuế hoặc số điện thoại…"
                value={customerSearch}
                onChange={(event) => {
                  setCustomerSearch(event.target.value);
                  setCustomers([]);
                  setLookupError("");
                  setSearching(Boolean(event.target.value.trim()));
                }}
              />
            </Field>
            {content.customerId && (
              <p role="status">
                Đã chọn{" "}
                {content.partyType === "BUSINESS"
                  ? content.fields.CUSTOMER_COMPANY
                  : content.fields.CUSTOMER_CONTACT_NAME}
              </p>
            )}
            {!customerSearch.trim() && !content.customerId && (
              <p className={s.muted}>Nhập email, mã số thuế hoặc số điện thoại để tìm khách có sẵn.</p>
            )}
            {lookupError ? (
              <p role="alert" className={ui.error}>
                {lookupError}
              </p>
            ) : searching ? (
              <p role="status">Đang tìm khách hàng…</p>
            ) : (
              customerSearch.trim() &&
              (customers.length ? (
                <ul className={s.fields} aria-label="Kết quả tìm khách hàng">
                  {customers.map((result) => (
                    <li key={result.businessId ? `business-${result.businessId}` : `customer-${result.customer.id}`}>
                      <button
                        type="button"
                        className={ui.secondaryButton}
                        onClick={() => selectCustomer(result.customer, result.businessId)}
                      >
                        {result.businessName || result.customer.name} · {result.businessId ? "Doanh nghiệp" : "Cá nhân"}
                        {["CUSTOMER_TAX_CODE", "CUSTOMER_CONTACT_PHONE", "CUSTOMER_EMAIL"]
                          .map((key) => result.customer.fields[key])
                          .filter(Boolean)
                          .map((value, index) => (
                            <span key={index}> · {value}</span>
                          ))}
                      </button>
                    </li>
                  ))}
                </ul>
              ) : (
                <p role="status">Không tìm thấy khách hàng phù hợp.</p>
              ))
            )}
            <button
              type="button"
              className={ui.secondaryButton}
              disabled={customerBusy}
              onClick={() => {
                setCustomerCreateError("");
                setCreatingCustomer(!creatingCustomer);
                if (!creatingCustomer) {
                  change((c) => ({
                    ...c,
                    customerId: "",
                    customerBusinessId: null,
                    partyType: "PERSON",
                    fields: c.customerId
                      ? Object.fromEntries(Object.entries(c.fields).filter(([k]) => !k.startsWith("CUSTOMER_")))
                      : c.fields,
                  }));
                }
              }}
            >
              <Plus size={16} />
              {creatingCustomer ? "Đóng tạo khách hàng" : "Tạo nhanh khách hàng"}
            </button>
          </>
        )}
        {id && record?.canEdit && !!content.customerId && (
          <button type="button" className={ui.secondaryButton} onClick={() => void refillCustomer(false)}>
            <RefreshCw size={16} />
            Lấy lại thông tin khách hàng
          </button>
        )}
        {customerNotice && (
          <p role="status" className={ui.notice}>
            {customerNotice}
          </p>
        )}
        {creatingCustomer ? (
          <>
            <Field label="Loại khách hàng">
              <select
                className={ui.field}
                value={groupCustomer ? "GROUP" : content.partyType}
                onChange={(e) => {
                  const type = e.target.value;
                  setGroupCustomer(type === "GROUP");
                  change((c) => ({ ...c, partyType: type === "GROUP" ? "BUSINESS" : type }));
                }}
              >
                <option value="PERSON">Cá nhân</option>
                <option value="BUSINESS">Doanh nghiệp</option>
                <option value="GROUP">Tổng công ty</option>
              </select>
            </Field>
            {groupCustomer && (
              <Field label="Tên tổng công ty" required>
                <input
                  className={ui.field}
                  maxLength={500}
                  value={groupName}
                  onChange={(e) => setGroupName(e.target.value)}
                />
              </Field>
            )}
          </>
        ) : renewal ? (
          <p>{renewal.customerName}</p>
        ) : (
          <PartyEditor
            key={numberSetup.businessId || "customer-party"}
            content={content}
            change={change}
            useDraftFields={!id}
          />
        )}
        {content.partyType && <ContactPerson content={content} editing={creatingCustomer} setField={setField} />}
      </div>
    </section>
  );
}

/** What Bên A of the contract says: the company and its representative (or the person), apart from who we work with. */
export function CustomerPartySection({
  id,
  content,
  change,
  setField,
  customer,
  template,
}: PartyProps & { id?: string; customer: DraftCustomer; template: TemplateDefinition }) {
  const { creatingCustomer, customerBusy, customerCreateError, numberSetup, createCustomer, setupCustomerNumber } =
    customer;
  const party = { content, change, setField };
  return (
    <section id="customer-party-fields" tabIndex={-1} className={s.section}>
      <h2>
        {content.partyType === "BUSINESS"
          ? "Công ty và người đại diện · ghi vào hợp đồng"
          : "Thông tin khách hàng · ghi vào hợp đồng"}
      </h2>
      <div className={s.fieldsPair}>
        {template.fields
          .filter(
            (f) =>
              f.key.startsWith("CUSTOMER_") &&
              !f.key.startsWith("CUSTOMER_LIAISON_") &&
              // The company comes from the Tên công ty dropdown once one is chosen.
              !(
                f.key === "CUSTOMER_COMPANY" &&
                content.partyType === "BUSINESS" &&
                content.customerBusinessId &&
                !creatingCustomer
              ) &&
              !(
                COMPANY_ONLY.includes(f.key) &&
                content.partyType !== "BUSINESS" &&
                !creatingCustomer &&
                !content.fields[f.key]?.trim()
              ),
          )
          .sort((a, b) => partyRank(a.key) - partyRank(b.key))
          .map((f) => (
            <PartyField key={f.key} field={f} {...party} />
          ))}
        {!id &&
          (creatingCustomer || content.partyType === "BUSINESS") &&
          [
            {
              key: "CUSTOMER_CONTACT_NAME",
              label: content.partyType === "BUSINESS" ? "Người đại diện công ty" : "Họ và tên",
            },
            { key: "CUSTOMER_TAX_CODE", label: "Mã số thuế" },
            { key: "CUSTOMER_EMAIL", label: "Email" },
          ]
            .filter((f) => !template.fields.some((existing) => existing.key === f.key))
            .map((f) => <PartyField key={f.key} field={{ ...f, required: false }} {...party} />)}
        {creatingCustomer && (
          <button type="button" disabled={customerBusy} className={ui.secondaryButton} onClick={createCustomer}>
            Tạo và chọn khách hàng
          </button>
        )}
        {creatingCustomer && customerCreateError && (
          <p className={ui.error} role="alert">
            {customerCreateError}
          </p>
        )}
        {!creatingCustomer &&
          !id &&
          content.customerId &&
          content.partyType === "BUSINESS" &&
          !content.customerBusinessId && (
            <button
              type="button"
              className={ui.secondaryButton}
              disabled={numberSetup.busy}
              onClick={setupCustomerNumber}
            >
              Dùng thông tin Bên A cho pháp nhân
            </button>
          )}
        {numberSetup.error && (
          <p className={ui.error} role="alert">
            {numberSetup.error}
          </p>
        )}
      </div>
    </section>
  );
}

/** Công ty mình · Bên B. */
export function ProviderSection({ template, ...party }: PartyProps & { template: TemplateDefinition }) {
  return (
    <section id="provider-fields" tabIndex={-1} className={s.section}>
      <details open={!template.wordStorageKey || undefined}>
        <summary>
          <Building2 /> Công ty mình · Bên B
        </summary>
        <div className={s.fieldsPair}>
          {template.fields
            .filter((f) => f.key.startsWith("PROVIDER_"))
            .map((f) => (
              <PartyField key={f.key} field={f} {...party} />
            ))}
        </div>
      </details>
    </section>
  );
}
