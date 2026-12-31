"use client";
import { useEffect, useRef, useState, type RefObject } from "react";
import {
  internalApi,
  InternalApiError,
  type BusinessOption,
  type CustomerInput,
  type CustomerLookupResult,
  type CustomerOption,
  type DraftContent,
  type DraftRecord,
} from "@/services/internal-api";
import { focusIssue } from "../../../Shared/draft-validation";
import { customerCreateReady } from "./customer-create-fields";
import type { ChangeDraft } from "./draft-fields";

const taxKey = (value: string) => value.replace(/[\s-]/g, "").toUpperCase();

/** Bên A of a draft: finding a customer, creating one quickly, its legal entity, and refilling from the customer record. */
export function useDraftCustomer({
  id,
  content,
  record,
  change,
  dirtyRef,
}: {
  id?: string;
  content: DraftContent;
  record: DraftRecord | null;
  change: ChangeDraft;
  dirtyRef: RefObject<boolean>;
}) {
  const [customers, setCustomers] = useState<CustomerLookupResult[]>([]);
  const [customerSearch, setCustomerSearch] = useState("");
  const [searching, setSearching] = useState(false);
  const [lookupError, setLookupError] = useState("");
  const [creatingCustomer, setCreatingCustomer] = useState(false);
  /** Quick-create only: a tổng công ty is a business customer with a group name (its contracts still name one company). */
  const [groupName, setGroupName] = useState("");
  const [groupCustomer, setGroupCustomer] = useState(false);
  const [customerBusy, setCustomerBusy] = useState(false);
  const [customerCreateError, setCustomerCreateError] = useState("");
  /** Result of refilling Bên A from the customer record (shown in the Bên A section). */
  const [customerNotice, setCustomerNotice] = useState("");
  const [numberSetup, setNumberSetup] = useState({ busy: false, error: "", businessId: "" });
  const refilled = useRef("");

  useEffect(() => {
    const search = customerSearch.trim();
    if (id || !search) return;
    let active = true;
    const timer = setTimeout(() => {
      void internalApi<CustomerLookupResult[]>(`/customers/lookup?search=${encodeURIComponent(search)}`)
        .then((results) => {
          if (active) setCustomers(results);
        })
        .catch((error) => {
          if (active) setLookupError(error.message);
        })
        .finally(() => {
          if (active) setSearching(false);
        });
    }, 300);
    return () => {
      active = false;
      clearTimeout(timer);
    };
  }, [customerSearch, id]);

  function selectCustomer(customer: CustomerOption, businessId: string | null = null, justCreated = false) {
    setCreatingCustomer(false);
    change((current) => {
      // The contact person (CUSTOMER_LIAISON_*) belongs to the customer chosen now, or to nobody.
      const mergedFields = Object.fromEntries(
        Object.entries(current.fields).filter(([key]) => !key.startsWith("CUSTOMER_LIAISON_")),
      );
      for (const [key, val] of Object.entries(customer.fields)) {
        // A just-created customer keeps what was typed in the form; otherwise only non-empty values overwrite.
        if (justCreated && mergedFields[key]?.trim()) continue;
        if (val?.trim() || !mergedFields[key]?.trim()) mergedFields[key] = val;
      }
      return {
        ...current,
        customerId: customer.id,
        partyType: businessId ? "BUSINESS" : "PERSON",
        customerBusinessId: businessId,
        fields: mergedFields,
        fieldsEn:
          current.fieldsEn &&
          Object.fromEntries(Object.entries(current.fieldsEn).filter(([key]) => !key.startsWith("CUSTOMER_"))),
      };
    });
    setCustomerSearch("");
    setCustomers([]);
    setLookupError("");
    setSearching(false);
    setNumberSetup((current) => ({ ...current, error: "", businessId: "" }));
  }
  async function setupCustomerNumber() {
    const { customerId, partyType, fields } = content;
    if (!customerId || partyType !== "BUSINESS") {
      focusIssue("partyType");
      return;
    }
    const input = {
      name: fields.CUSTOMER_COMPANY?.trim() ?? "",
      taxCode: fields.CUSTOMER_TAX_CODE?.trim() ?? "",
      address: fields.CUSTOMER_ADDRESS?.trim() ?? "",
      representative: fields.CUSTOMER_CONTACT_NAME?.trim() ?? "",
    };
    const key = taxKey(input.taxCode);
    if (!key) {
      setNumberSetup({ busy: false, error: "Điền mã số thuế ở mục Khách hàng · Bên A.", businessId: "" });
      focusIssue("fields.CUSTOMER_TAX_CODE");
      return;
    }

    setNumberSetup({ busy: true, error: "", businessId: "" });
    const path = `/customers/${encodeURIComponent(customerId)}/businesses`;
    const findBusiness = async () => {
      const matches = (await internalApi<BusinessOption[]>(path)).filter((b) => taxKey(b.taxCode) === key);
      if (matches.length > 1)
        throw new Error("Có nhiều pháp nhân trùng mã số thuế. Hãy chọn đúng pháp nhân ở mục Bên A.");
      return matches[0];
    };
    try {
      let business = await findBusiness();
      if (!business) {
        const missing = [
          [input.name, "tên pháp lý"],
          [input.address, "địa chỉ"],
          [input.representative, "người đại diện"],
        ]
          .filter(([value]) => !value)
          .map(([, label]) => label);
        if (missing.length)
          throw new Error(`Bổ sung ${missing.join(", ")} trong mục Khách hàng · Bên A để tạo pháp nhân.`);
        try {
          business = await internalApi<BusinessOption>(path, "POST", input);
        } catch (e) {
          if (!(e instanceof InternalApiError && e.status === 409)) throw e;
          const existing = await findBusiness();
          if (!existing) throw e;
          business = existing;
        }
      }
      const businessId = business.id;
      change((c) =>
        c.customerId === customerId &&
        c.partyType === "BUSINESS" &&
        !c.customerBusinessId &&
        taxKey(c.fields.CUSTOMER_TAX_CODE ?? "") === key
          ? { ...c, customerBusinessId: businessId }
          : c,
      );
      setNumberSetup({ busy: false, error: "", businessId });
      return { businessId, customerId };
    } catch (e) {
      setNumberSetup({ busy: false, error: (e as Error).message, businessId: "" });
    }
  }
  /**
   * Bên A of a saved, editable version refilled from the customer record (the person or the legal entity of the draft).
   * A new version copies Bên A from the previous one, which may be outdated or wrongly read from the Word file.
   */
  async function refillCustomer(auto: boolean) {
    if (!content.customerId) return;
    try {
      const profile = await internalApi<CustomerLookupResult>(
        `/customers/${encodeURIComponent(content.customerId)}/profile` +
          (content.customerBusinessId ? `?businessId=${encodeURIComponent(content.customerBusinessId)}` : ""),
      );
      if (!auto) {
        selectCustomer(profile.customer, profile.businessId);
        setCustomerNotice("Đã lấy lại thông tin Bên A theo hồ sơ khách hàng. Kiểm tra rồi bấm Lưu nháp.");
        return;
      }
      const emptyKeys = Object.entries(profile.customer.fields).filter(
        ([k, v]) => Boolean(v?.trim()) && !content.fields[k]?.trim(),
      );
      if (emptyKeys.length > 0) {
        change((current) => ({
          ...current,
          fields: {
            ...current.fields,
            ...Object.fromEntries(emptyKeys),
          },
        }));
        setCustomerNotice("Đã điền thông tin Bên A còn trống theo hồ sơ khách hàng. Kiểm tra rồi bấm Lưu nháp.");
      }
    } catch (e) {
      if (!auto) setCustomerNotice("Chưa lấy được thông tin khách hàng: " + (e as Error).message);
    }
  }
  // Opening an editable version (e.g. the one created after the customer asked for changes) refills Bên A once.
  useEffect(() => {
    if (!record?.canEdit || dirtyRef.current) return;
    const key = `${record.id}:${record.versionNo}`;
    if (refilled.current === key) return;
    refilled.current = key;
    void refillCustomer(true);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [record]);
  async function createCustomer() {
    const f = content.fields;
    const business = content.partyType === "BUSINESS";
    // A business: the account is the contact person; the company, its representative, phone and email are Bên A.
    const customerForm: CustomerInput = business
      ? {
          partyType: groupCustomer ? "GROUP" : "BUSINESS",
          groupName: groupCustomer ? groupName : "",
          name: f.CUSTOMER_LIAISON_NAME || "",
          phone: f.CUSTOMER_LIAISON_PHONE || "",
          email: f.CUSTOMER_LIAISON_EMAIL || "",
          contactTitle: f.CUSTOMER_LIAISON_TITLE || "",
          company: f.CUSTOMER_COMPANY || "",
          taxCode: f.CUSTOMER_TAX_CODE || "",
          address: f.CUSTOMER_ADDRESS || "",
          representative: f.CUSTOMER_CONTACT_NAME || "",
          companyPhone: f.CUSTOMER_CONTACT_PHONE || "",
          companyEmail: f.CUSTOMER_EMAIL || "",
          representativeTitle: f.CUSTOMER_CONTACT_TITLE || "",
          fax: f.CUSTOMER_FAX || "",
          bankAccountNumber: f.CUSTOMER_BANK_ACCOUNT_NUMBER || "",
          bankName: f.CUSTOMER_BANK_NAME || "",
        }
      : // A person too: the account is the contact person; who the contract names (Bên A) is the holder.
        {
          partyType: "PERSON",
          name: f.CUSTOMER_LIAISON_NAME || "",
          phone: f.CUSTOMER_LIAISON_PHONE || "",
          email: f.CUSTOMER_LIAISON_EMAIL || "",
          contactTitle: f.CUSTOMER_LIAISON_TITLE || "",
          company: "",
          taxCode: f.CUSTOMER_TAX_CODE || "",
          address: f.CUSTOMER_ADDRESS || "",
          representative: f.CUSTOMER_CONTACT_NAME || f.CUSTOMER_COMPANY || "",
          companyPhone: f.CUSTOMER_CONTACT_PHONE || "",
          companyEmail: f.CUSTOMER_EMAIL || "",
          bankAccountNumber: f.CUSTOMER_BANK_ACCOUNT_NUMBER || "",
          bankName: f.CUSTOMER_BANK_NAME || "",
        };
    if (customerBusy) return;
    if (!customerCreateReady(customerForm)) {
      setCustomerCreateError(
        business
          ? `Điền ${groupCustomer ? "tên tổng công ty, " : ""}tên công ty, mã số thuế, người đại diện công ty, họ tên và SĐT người liên hệ.`
          : "Điền họ và tên người đứng tên ở Bên A, họ tên và SĐT người liên hệ.",
      );
      return;
    }
    if (business && !customerForm.address?.trim()) {
      setCustomerCreateError("Điền địa chỉ công ty.");
      return;
    }
    if (!business && !(customerForm.address?.trim() && customerForm.companyPhone?.trim())) {
      setCustomerCreateError("Điền địa chỉ và số điện thoại của khách hàng cá nhân.");
      return;
    }
    setCustomerBusy(true);
    setCustomerCreateError("");
    try {
      const customer = await internalApi<CustomerOption>("/customers", "POST", customerForm);
      selectCustomer(customer, customer.businessId ?? null, true);
      if (customer.businessId) return { businessId: customer.businessId, customerId: customer.id };
    } catch (error) {
      setCustomerCreateError((error as Error).message);
    } finally {
      setCustomerBusy(false);
    }
  }
  /** A version just saved here already has the Bên A it should have. */
  const markRefilled = (saved: DraftRecord) => {
    refilled.current = `${saved.id}:${saved.versionNo}`;
  };

  return {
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
    customerCreateError,
    setCustomerCreateError,
    customerNotice,
    numberSetup,
    selectCustomer,
    setupCustomerNumber,
    refillCustomer,
    createCustomer,
    markRefilled,
  };
}

export type DraftCustomer = ReturnType<typeof useDraftCustomer>;
