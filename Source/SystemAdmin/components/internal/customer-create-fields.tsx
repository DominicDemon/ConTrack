import { useId } from "react";
import type { CustomerInput, CustomerPartyType } from "@/services/internal-api";
import { internalStyles as ui } from "@/components/internal/internal-theme";

const field = "grid gap-2 text-sm font-medium";

export const newCustomer = (): CustomerInput => ({
  name: "",
  phone: "",
  email: "",
  company: "",
  taxCode: "",
  address: "",
  groupName: "",
  contactTitle: "",
  representative: "",
  companyPhone: "",
  companyEmail: "",
  representativeTitle: "",
  fax: "",
  bankAccountNumber: "",
  bankName: "",
});

export const PARTY_TYPE_LABELS: Record<CustomerPartyType, string> = {
  PERSON: "Cá nhân",
  BUSINESS: "Doanh nghiệp",
  GROUP: "Tổng công ty",
};

export function customerCreateReady(value: CustomerInput) {
  if (!value.partyType || !value.name.trim() || !value.phone.trim()) return false;
  if (value.partyType === "PERSON") return Boolean(value.representative?.trim());
  return Boolean(
    value.company.trim() &&
    value.taxCode.trim() &&
    value.representative?.trim() &&
    (value.partyType !== "GROUP" || value.groupName?.trim()),
  );
}

/** Every type: the account is the contact person, who works with us, gets the link and the OTP and is never named in the contract.
 * Bên A is the company and its representative, or for a person the holder the contract names. */
export function CustomerCreateFields({
  value,
  onChange,
  busy,
  emailRequired = false,
}: {
  value: CustomerInput;
  onChange: (value: CustomerInput) => void;
  busy: boolean;
  emailRequired?: boolean;
}) {
  const company = value.partyType === "BUSINESS" || value.partyType === "GROUP";
  const group = useId();
  const set = (patch: Partial<CustomerInput>) => onChange({ ...value, ...patch });

  return (
    <fieldset disabled={busy} className="grid min-w-0 gap-4">
      <legend className="mb-2 text-sm font-medium">Loại khách hàng</legend>
      <div className="flex flex-wrap gap-4">
        {(Object.keys(PARTY_TYPE_LABELS) as CustomerPartyType[]).map((type) => (
          <label key={type} className="flex items-center gap-2 text-sm">
            <input
              type="radio"
              name={group}
              checked={value.partyType === type}
              onChange={() => set(type === "PERSON" ? { partyType: type, company: "" } : { partyType: type })}
            />
            {PARTY_TYPE_LABELS[type]}
          </label>
        ))}
      </div>
      {value.partyType && (
        <>
          <strong className="text-sm">Người liên hệ</strong>
          <div className="grid gap-4 sm:grid-cols-2">
            <label className={field}>
              Họ tên người liên hệ *
              <input
                className={ui.field}
                maxLength={200}
                value={value.name}
                onChange={(e) => set({ name: e.target.value })}
              />
            </label>
            <label className={field}>
              Chức vụ
              <input
                className={ui.field}
                maxLength={200}
                value={value.contactTitle ?? ""}
                onChange={(e) => set({ contactTitle: e.target.value })}
              />
            </label>
            <label className={field}>
              Số điện thoại (đăng nhập) *
              <input
                className={ui.field}
                type="tel"
                maxLength={20}
                value={value.phone}
                onChange={(e) => set({ phone: e.target.value })}
              />
            </label>
            <label className={field}>
              {emailRequired ? "Email nhận báo giá *" : "Email"}
              <input
                className={ui.field}
                type="email"
                required={emailRequired}
                maxLength={255}
                value={value.email}
                onChange={(e) => set({ email: e.target.value })}
              />
            </label>
          </div>
          {!company && (
            <>
              <strong className="text-sm">Người đứng tên hợp đồng</strong>
              <div className="grid gap-4 sm:grid-cols-2">
                <label className={`${field} sm:col-span-2`}>
                  Họ và tên *
                  <input
                    className={ui.field}
                    maxLength={200}
                    value={value.representative ?? ""}
                    onChange={(e) => set({ representative: e.target.value })}
                  />
                </label>
                <label className={`${field} sm:col-span-2`}>
                  Địa chỉ
                  <input
                    className={ui.field}
                    maxLength={1000}
                    value={value.address}
                    onChange={(e) => set({ address: e.target.value })}
                  />
                </label>
                <label className={field}>
                  Điện thoại
                  <input
                    className={ui.field}
                    type="tel"
                    maxLength={20}
                    value={value.companyPhone ?? ""}
                    onChange={(e) => set({ companyPhone: e.target.value })}
                  />
                </label>
                <label className={field}>
                  Email
                  <input
                    className={ui.field}
                    type="email"
                    maxLength={255}
                    value={value.companyEmail ?? ""}
                    onChange={(e) => set({ companyEmail: e.target.value })}
                  />
                </label>
                <label className={field}>
                  Mã số thuế cá nhân
                  <input
                    className={ui.field}
                    maxLength={20}
                    value={value.taxCode}
                    onChange={(e) => set({ taxCode: e.target.value })}
                  />
                </label>
                <label className={field}>
                  Tài khoản số
                  <input
                    className={ui.field}
                    maxLength={50}
                    value={value.bankAccountNumber ?? ""}
                    onChange={(e) => set({ bankAccountNumber: e.target.value })}
                  />
                </label>
                <label className={`${field} sm:col-span-2`}>
                  Tại ngân hàng
                  <input
                    className={ui.field}
                    maxLength={500}
                    value={value.bankName ?? ""}
                    onChange={(e) => set({ bankName: e.target.value })}
                  />
                </label>
              </div>
            </>
          )}
          {company && (
            <>
              <strong className="text-sm">Công ty</strong>
              <div className="grid gap-4 sm:grid-cols-2">
                {value.partyType === "GROUP" && (
                  <label className={`${field} sm:col-span-2`}>
                    Tên tổng công ty *
                    <input
                      className={ui.field}
                      maxLength={500}
                      value={value.groupName ?? ""}
                      onChange={(e) => set({ groupName: e.target.value })}
                    />
                  </label>
                )}
                <label className={`${field} sm:col-span-2`}>
                  {value.partyType === "GROUP" ? "Tên công ty con *" : "Tên công ty *"}
                  <input
                    className={ui.field}
                    maxLength={1000}
                    value={value.company}
                    onChange={(e) => set({ company: e.target.value })}
                  />
                </label>
                <label className={`${field} sm:col-span-2`}>
                  Địa chỉ công ty
                  <input
                    className={ui.field}
                    maxLength={1000}
                    value={value.address}
                    onChange={(e) => set({ address: e.target.value })}
                  />
                </label>
                <label className={field}>
                  SĐT công ty
                  <input
                    className={ui.field}
                    type="tel"
                    maxLength={20}
                    value={value.companyPhone ?? ""}
                    onChange={(e) => set({ companyPhone: e.target.value })}
                  />
                </label>
                <label className={field}>
                  Fax
                  <input
                    className={ui.field}
                    maxLength={50}
                    value={value.fax ?? ""}
                    onChange={(e) => set({ fax: e.target.value })}
                  />
                </label>
                <label className={field}>
                  Mã số thuế *
                  <input
                    className={ui.field}
                    maxLength={20}
                    value={value.taxCode}
                    onChange={(e) => set({ taxCode: e.target.value })}
                  />
                </label>
                <label className={field}>
                  Email công ty
                  <input
                    className={ui.field}
                    type="email"
                    maxLength={255}
                    value={value.companyEmail ?? ""}
                    onChange={(e) => set({ companyEmail: e.target.value })}
                  />
                </label>
                <label className={field}>
                  Người đại diện công ty *
                  <input
                    className={ui.field}
                    maxLength={200}
                    value={value.representative ?? ""}
                    onChange={(e) => set({ representative: e.target.value })}
                  />
                </label>
                <label className={field}>
                  Chức vụ người đại diện
                  <input
                    className={ui.field}
                    maxLength={200}
                    value={value.representativeTitle ?? ""}
                    onChange={(e) => set({ representativeTitle: e.target.value })}
                  />
                </label>
                <label className={field}>
                  Tài khoản số
                  <input
                    className={ui.field}
                    maxLength={50}
                    value={value.bankAccountNumber ?? ""}
                    onChange={(e) => set({ bankAccountNumber: e.target.value })}
                  />
                </label>
                <label className={field}>
                  Tại ngân hàng
                  <input
                    className={ui.field}
                    maxLength={500}
                    value={value.bankName ?? ""}
                    onChange={(e) => set({ bankName: e.target.value })}
                  />
                </label>
              </div>
            </>
          )}
        </>
      )}
    </fieldset>
  );
}
