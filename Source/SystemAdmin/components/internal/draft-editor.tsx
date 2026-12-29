"use client";
import { isGroupedWordSection, wordDisplaySections } from "../../../Shared/word-display-sections";
import { sendIssues, focusIssue, fieldRequired, DEFAULT_PROVIDER_FIELDS } from "../../../Shared/draft-validation";
import { ruleFor } from "../../../Shared/document-rules";
import { onNotificationRefresh } from "../../../Shared/notification-navigation";
import { PartyEditor, PaymentEditor } from "./draft-details";
import { keepInView } from "./word-clause-form";
import { NumberInput } from "./number-input";
import NumberRule from "./number-rule";
import { customerCreateReady } from "./customer-create-fields";

import { Fragment, useCallback, useEffect, useRef, useState, type ReactNode } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { Panel, PanelGroup, PanelResizeHandle } from "react-resizable-panels";
import { ArrowLeft, ArrowDown, ArrowUp, Building2, FileText, Files, GripVertical, ListChecks, Plus, RefreshCw, Save, Trash2, Users } from "lucide-react";
import { completePartyFields, contentForServer, internalApi, InternalApiError, money, dateTime, documentStatusLabel, documentTypeLabel, type DraftRelations, type DependentSource, type DraftSummary, type DraftMilestone, type BusinessOption, type DraftContent, type DraftRecord, type TemplateDefinition, type CustomerOption, type CustomerLookupResult, type CustomerInput, type DraftItem } from "@/services/internal-api";
import { typeOptions, useDocumentCategories } from "@/components/internal/use-document-categories";
import { internalStyles as ui } from "./internal-theme";
import DraftPreview from "./draft-preview";
import WordDraftPreview from "./word-draft-preview";
import TemplateUpload, { type WordForSave } from "./template-upload";
import ReviewPanel from "./review-panel";
import SigningWorkflowGuide from "./signing-workflow-guide";
import ApprovalPanel from "./approval-panel";
import { useInternalUser } from "./internal-shell";
import { DependentDocumentButton } from "./dependent-document-dialog";
import s from "./workspace.module.css";
/** Company defaults only for the fields this template has: the server refuses any other key ("Trường nhập không thuộc mẫu"). */
const withTemplateDefaults = (template: TemplateDefinition | null | undefined) => template
  ? Object.fromEntries(Object.entries(DEFAULT_PROVIDER_FIELDS).filter(([key]) => completePartyFields(template).fields.some(f => f.key === key)))
  : DEFAULT_PROVIDER_FIELDS;
const blank = (): DraftContent => ({ formatVersion: 2, partyType: "", customerBusinessId: null, paymentMode: "PERCENT", milestones: [], templateId: "", customerId: "", name: "", fields: { ...DEFAULT_PROVIDER_FIELDS }, items: [], terms: [], vatPercent: 0, effectiveDate: null, expireDate: null, templateSnapshot: null, totals: { subtotal: 0, discount: 0, vat: 0, total: 0 }, missingFields: [] });
const taxKey = (value: string) => value.replace(/[\s-]/g, "").toUpperCase();
/** Same list as InternalDraftPolicy.EnglishFieldKeys: what reads differently in English; numbers and codes are shared. */
const ENGLISH_FIELDS = ["CUSTOMER_COMPANY", "CUSTOMER_ADDRESS", "CUSTOMER_CONTACT_TITLE", "CUSTOMER_BANK_NAME", "PROVIDER_LEGAL_NAME", "PROVIDER_ADDRESS", "PROVIDER_REPRESENTATIVE_TITLE", "PROVIDER_BANK_NAME"];
/** The contract's values a dependent document prints, as the server copied them (DependentDocuments.Keys). */
const PARENT_LABELS: [string, string][] = [["PARENT_CONTRACT_NUMBER", "Số hợp đồng"], ["PARENT_CONTRACT_NAME", "Tên hợp đồng"], ["PARENT_SIGN_DATE", "Ngày ký"],
  ["PARENT_TOTAL_AMOUNT", "Giá trị hợp đồng (VND)"], ["PARENT_TOTAL_AMOUNT_WORDS", "Giá trị bằng chữ"], ["MILESTONE_TITLE", "Đợt thanh toán"], ["MILESTONE_PERCENT", "Tỷ lệ đợt"]];
/** A payment request prints the instalment it asks for; the server sets the same values when it saves. */
function withMilestone(values: Record<string, string> | null | undefined, m: DraftMilestone | undefined) {
  const next = { ...(values ?? {}) }; delete next.MILESTONE_TITLE; delete next.MILESTONE_PERCENT;
  if (m) { next.MILESTONE_TITLE = m.title; if (m.percent > 0) next.MILESTONE_PERCENT = `${m.percent.toLocaleString("vi-VN", { maximumFractionDigits: 2 })}%`; }
  return next;
}
function Field({ label, required, children }: { label: string; required?: boolean; children: ReactNode }) { return <label className={s.label}><span>{label}{required && <span className="text-destructive" aria-hidden> *</span>}</span>{children}</label>; }
export default function DraftEditor({ id }: { id?: string }) {
  const user = useInternalUser(); const categories = useDocumentCategories(); const router = useRouter(); const [content, setContent] = useState<DraftContent>(blank); const [record, setRecord] = useState<DraftRecord | null>(null);
  const [templates, setTemplates] = useState<TemplateDefinition[]>([]); const [customers, setCustomers] = useState<CustomerLookupResult[]>([]);
  const [busy, setBusy] = useState(false); const [loading, setLoading] = useState(true); const [error, setError] = useState(""); const [success, setSuccess] = useState(""); const [conflict, setConflict] = useState(false);
  const [dirty, setDirty] = useState(false); const dirtyRef = useRef(false); const form = useRef<HTMLFormElement>(null);
  const [mobile, setMobile] = useState(false); const [tab, setTab] = useState("edit"); const [creatingCustomer, setCreatingCustomer] = useState(false);
  /** Quick-create only: a tổng công ty is a business customer with a group name (its contracts still name one company). */
  const [groupName, setGroupName] = useState(""); const [groupCustomer, setGroupCustomer] = useState(false); const [customerBusy, setCustomerBusy] = useState(false);
  const [customerSearch, setCustomerSearch] = useState(""); const [searching, setSearching] = useState(false); const [lookupError, setLookupError] = useState(""); const [loadAttempt, setLoadAttempt] = useState(0);
  const [wordInfo, setWordInfo] = useState("");
  /** Paper copies typed here and not saved yet; null = as saved, or 2 printed / 1 returned for a new contract. */
  const [copiesEdit, setCopiesEdit] = useState<{ printed: number; expected: number } | null>(null);
  const copies = copiesEdit ?? (record ? { printed: record.printedCopies, expected: record.expectedReturnCopies } : { printed: 2, expected: 1 });
  const editCopies = (printed: number, expected: number) => { setCopiesEdit({ printed, expected }); setDirty(true); dirtyRef.current = true; setSuccess(""); };
  /** A new document attached to this contract (?parent=…&template=…): made from one of its child templates, for its customer. */
  const [renewal, setRenewal] = useState<DraftRecord | null>(null);
  /** The Word content has an items table: the items, amounts and VAT are typed in that table, not in a separate box. */
  const [parent, setParent] = useState<{ record: DraftRecord; relations: DraftRelations } | null>(null);
  /** The contract this saved document belongs to, and the documents attached to it. */
  const [related, setRelated] = useState<{ id: string; data: DraftRelations } | null>(null);
  const [typeFilter, setTypeFilter] = useState("");
  /** Result of refilling Bên A from the customer record (shown in the Bên A section). */
  const [customerNotice, setCustomerNotice] = useState("");
  const [customerCreateError, setCustomerCreateError] = useState("");
  const [numberSetup, setNumberSetup] = useState({ busy: false, error: "", businessId: "" });
  const refilled = useRef("");
  const receipt = useRef<string|null|undefined>(undefined);
  const prepareWord = useRef<(() => Promise<WordForSave | null>) | null>(null);
  const wordReadVersion = useRef(0);
  const retryLoad = (next: (v: number) => number) => { setLoading(true); setError(""); setLoadAttempt(next); };
  useEffect(() => { const mq = window.matchMedia("(max-width: 850px)"); const update = () => setMobile(mq.matches); update(); mq.addEventListener("change", update); return () => mq.removeEventListener("change", update); }, []);
  useEffect(() => { let active = true;
    const query = id ? null : new URLSearchParams(window.location.search); const parentId = query?.get("parent") ?? null;
    const prefillCustomerId = !parentId && !query?.get("renew") ? query?.get("customerId") : null;
    void Promise.all([internalApi<TemplateDefinition[]>("/contract-templates"), id ? internalApi<DraftRecord>(`/contract-drafts/${id}`) : Promise.resolve(null),
      parentId ? Promise.all([internalApi<DraftRecord>(`/contract-drafts/${parentId}`), internalApi<DraftRelations>(`/contract-drafts/${parentId}/related`),
        internalApi<DependentSource>(`/contract-drafts/${parentId}/dependent-templates`)]) : Promise.resolve(null), query?.get("renew") ? internalApi<DraftRecord>(`/contract-drafts/${encodeURIComponent(query.get("renew")!)}/renewal-source`) : Promise.resolve(null),
      prefillCustomerId ? internalApi<CustomerLookupResult>(`/customers/${encodeURIComponent(prefillCustomerId)}/profile`) : Promise.resolve(null),
      ]).then(([ts, draft, attached, source, customerProfile]) => {
      if (!active) return; let started: TemplateDefinition | null = null; ts = ts.map(completePartyFields); setTemplates(ts); setRecord(draft);
      setRenewal(source);
      if (source) {
        const next = new Date(source.content.expireDate! + "T00:00:00Z");
        next.setUTCDate(next.getUTCDate() + 1);
        const today = new Date(Date.now() + 7 * 3600000).toISOString().slice(0,10);
        const after = next.toISOString().slice(0,10);
        setContent({...source.content, contractNumber: null, officeOrigin: undefined, directorOrigin: undefined, effectiveDate: after > today ? after : today, expireDate: null});
      } else if (attached) {
        const [contract, related, dependent] = attached;
        // Any template of a dependent type (appendix, handover, acceptance, payment request…), the contract's own child templates first.
        const allowed = dependent.templates.map(o => ts.find(t => String(t.id) === o.id)).filter((t): t is TemplateDefinition => !!t);
        const chosen = allowed.find(t => String(t.id) === query?.get("template")) ?? allowed[0];
        if (!chosen) throw new Error("Chưa có mẫu văn bản phụ thuộc. Tạo mẫu phụ lục, biên bản hoặc đề nghị thanh toán ở trang Quản lý văn bản trước.");
        // Same customer and the same Bên A / Bên B as the contract; the rest comes from the child template.
        // Only the fields the child template has: the server refuses any other key ("Trường nhập không thuộc mẫu").
        const party = Object.fromEntries(Object.entries({ ...DEFAULT_PROVIDER_FIELDS, ...contract.content.fields })
          .filter(([key]) => (key.startsWith("CUSTOMER_") || key.startsWith("PROVIDER_")) && chosen.fields.some(f => f.key === key)));
        setParent({ record: contract, relations: related }); started = chosen;
        setContent({ ...blank(), templateId: String(chosen.id), templateSnapshot: chosen, terms: structuredClone(chosen.terms), name: chosen.name,
          customerId: contract.content.customerId, partyType: contract.content.partyType, customerBusinessId: contract.content.customerBusinessId,
          fields: party, parentValues: dependent.parentValues });
      } else if (customerProfile) {
        const template = ts.find(candidate => candidate.documentType === 1) ?? null; started = template;
        const customerFields = Object.fromEntries(Object.entries(customerProfile.customer.fields)
          .filter(([key]) => template?.fields.some(field => field.key === key)));
        setContent({
          ...blank(),
          templateId: template?.id ?? "",
          templateSnapshot: template,
          terms: structuredClone(template?.terms ?? []),
          customerId: customerProfile.customer.id,
          partyType: customerProfile.businessId ? "BUSINESS" : "PERSON",
          customerBusinessId: customerProfile.businessId,
          fields: { ...withTemplateDefaults(template), ...customerFields },
        });
      } else { if (!draft?.content) started = ts[0] ?? null; setContent(draft?.content
        ? { ...draft.content, fields: { ...withTemplateDefaults(draft.content.templateSnapshot), ...draft.content.fields } }
        // Only the Bên B defaults the template has: the server refuses any other key ("Trường nhập không thuộc mẫu").
        : { ...blank(), templateId: ts[0]?.id ?? "", templateSnapshot: ts[0] ?? null, terms: structuredClone(ts[0]?.terms ?? []), fields: withTemplateDefaults(ts[0]) }); }
      receipt.current = undefined; setCopiesEdit(null); setDirty(false); dirtyRef.current = false;
      // A new draft starts on a template nobody picked from the list: read its Word file as picking it would (the schedule in its text included).
      if (started?.wordStorageKey) void readWordDetails(started);
    }).catch(e => { if (active) setError(e.message); }).finally(() => { if (active) setLoading(false); }); return () => { active = false; };
  }, [id, loadAttempt]);
  const recordId = record?.id;
  useEffect(() => { if (!recordId) return; let active = true;
    void internalApi<DraftRelations>(`/contract-drafts/${recordId}/related`).then(r => { if (active) setRelated({ id: recordId, data: r }); }).catch(() => undefined);
    return () => { active = false; }; }, [recordId]);
  // Only the relations of the record on screen: a stale answer for another record is never shown.
  const relations = related && related.id === recordId ? related.data : null;
  /** Contracts a new attached document (biên bản, phụ lục…) can belong to; loaded once a non-contract type is chosen. */
  const [contracts, setContracts] = useState<DraftSummary[] | null>(null);
  const pickingParent = !id && !parent && !loading && (content.templateSnapshot?.documentType ?? 1) !== 1;
  useEffect(() => { if (!pickingParent || contracts) return; let active = true;
    void internalApi<DraftSummary[]>("/contract-drafts").then(list => { if (active) setContracts(list.filter(c => c.documentType === 1)); }).catch(() => { if (active) setContracts([]); });
    return () => { active = false; }; }, [pickingParent, contracts]);
  /** Re-opens this form as a document attached to the chosen contract: its customer and both parties come from the contract. */
  function attachTo(contractId: string, templateId: string) {
    if (!contractId || (dirty && !window.confirm("Lấy khách hàng từ hợp đồng sẽ bỏ nội dung đang soạn. Tiếp tục?"))) return;
    dirtyRef.current = false;
    window.history.replaceState(null, "", `/workspace/contracts/drafts/new?parent=${encodeURIComponent(contractId)}&template=${encodeURIComponent(templateId)}`);
    retryLoad(v => v + 1);
  }
  useEffect(() => {
    let generation = 0;
    const unsubscribe = onNotificationRefresh(() => {
      if (!id || !record || busy || loading || dirtyRef.current) return;
      const request = ++generation;
      void internalApi<DraftRecord>(`/contract-drafts/${id}`).then(latest => {
        if (request !== generation || dirtyRef.current) return;
        setRecord(latest);
        if (latest.rowVersion !== record.rowVersion || latest.versionRowVersion !== record.versionRowVersion) {
          receipt.current = undefined;
          setContent(latest.content);
        }
      }).catch(e => { if (request === generation) setError(e.message); });
    });
    return () => { generation++; unsubscribe(); };
  }, [id, record, busy, loading]);
  useEffect(() => {
    const search = customerSearch.trim();
    if (id || !search) return;
    let active = true;
    const timer = setTimeout(() => {
      void internalApi<CustomerLookupResult[]>(`/customers/lookup?search=${encodeURIComponent(search)}`)
        .then(results => { if (active) setCustomers(results); })
        .catch(error => { if (active) setLookupError(error.message); })
        .finally(() => { if (active) setSearching(false); });
    }, 300);
    return () => { active = false; clearTimeout(timer); };
  }, [customerSearch, id]);
  useEffect(() => {
    const unload = (e: BeforeUnloadEvent) => { if (dirtyRef.current) { e.preventDefault(); e.returnValue = ""; } };
    const click = (e: MouseEvent) => { const target = (e.target as HTMLElement).closest("a[href],button[data-leave-workspace]"); if (target && dirtyRef.current && !window.confirm("Bạn có thay đổi chưa lưu. Rời trang và bỏ các thay đổi này?")) { e.preventDefault(); e.stopPropagation(); } };
    // Navigation API handles browser Back/Forward before a same-document traversal.
    // Full page departures remain covered by beforeunload.
    const navigation = (window as Window & { navigation?: EventTarget }).navigation;
    const traverse = (event: Event) => { if ((event as Event & { navigationType?: string }).navigationType === "traverse" && event.cancelable && dirtyRef.current
      && !window.confirm("Bạn có thay đổi chưa lưu. Rời trang và bỏ các thay đổi này?")) event.preventDefault(); };
    navigation?.addEventListener("navigate", traverse);
    window.addEventListener("beforeunload", unload); document.addEventListener("click", click, true);
    return () => { window.removeEventListener("beforeunload", unload); document.removeEventListener("click", click, true); navigation?.removeEventListener("navigate", traverse); };
  }, []);
  const change = useCallback((update: (old: DraftContent) => DraftContent) => {
    if (receipt.current !== undefined) receipt.current = null;
    setContent(old => {
      const next = update(old);
      return old.customerId !== next.customerId || old.customerBusinessId !== next.customerBusinessId || old.partyType !== next.partyType
        ? { ...next, numberingBusinessId: null } : next;
    });
    setDirty(true); dirtyRef.current = true; setSuccess("");
  }, []);
  const setField = (key: string, value: string) => change(c => ({ ...c, fields: { ...c.fields, [key]: value } }));
  const bilingual = content.languageMode === "VI_EN";
  // A party field, plus its English wording for a bilingual contract (names, addresses, positions, banks).
  const partyField = (field: TemplateDefinition["fields"][number]) => { const f = { ...field, label: partyLabel(field.key, content.partyType === "BUSINESS") ?? field.label, required: fieldRequired(field, content.partyType) }; return <Fragment key={f.key}>
    <Field required={f.required} label={f.label + (f.required && !content.fields[f.key]?.trim() ? " · cần hoàn thiện" : "")}><input maxLength={4000} className={ui.field} value={content.fields[f.key] ?? ""} onChange={e => setField(f.key, e.target.value)}/></Field>
    {bilingual && ENGLISH_FIELDS.includes(f.key) && <Field label={`${f.label} (tiếng Anh)`}><input maxLength={4000} className={ui.field} lang="en" value={content.fieldsEn?.[f.key] ?? ""} onChange={e => { const value = e.target.value; change(c => ({ ...c, fieldsEn: { ...c.fieldsEn, [f.key]: value } })); }}/></Field>}
  </Fragment>; };
  const sourceTemplate = content.templateSnapshot ?? templates.find(t => t.id === content.templateId);
  const template = sourceTemplate && (!record?.locked ? completePartyFields(sourceTemplate) : sourceTemplate);
  /** What this document type needs: its dates, whether it has prices and a payment schedule (Shared/document-rules). */
  const rule = ruleFor(template);
  // A payment request names one instalment of its contract: the contract is the one it was opened from, or the one it is attached to.
  const parentDocId = parent?.record.id ?? relations?.parent?.id ?? null;
  // Documents that follow a contract (appendix, handover, acceptance, payment request) are made once it is signed.
  const signedContract = !!record && (record.status === 4 || record.status === 5) && (content.templateSnapshot?.documentType ?? 1) === 1;
  const canAttach = signedContract && (user.canWrite || user.canCheck);
  const [parentDraft, setParentDraft] = useState<{ id: string; milestones: DraftMilestone[] } | null>(null);
  useEffect(() => { if (!rule.parentMilestone || !parentDocId || parent) return; let active = true;
    void internalApi<DraftRecord>(`/contract-drafts/${parentDocId}`).then(r => { if (active) setParentDraft({ id: parentDocId, milestones: r.content.milestones ?? [] }); }).catch(() => undefined);
    return () => { active = false; }; }, [rule.parentMilestone, parentDocId, parent]);
  const parentMilestones = parent ? parent.record.content.milestones ?? [] : parentDraft?.id === parentDocId ? parentDraft.milestones : null;
  const issues = sendIssues({...content, templateSnapshot: template ?? null});
  const missing = issues.map(i => i.message);
  function selectCustomer(customer: CustomerOption, businessId: string | null = null, justCreated = false) {
    setCreatingCustomer(false);
    change(current => {
      // The contact person (CUSTOMER_LIAISON_*) belongs to the customer chosen now, or to nobody.
      const mergedFields = Object.fromEntries(Object.entries(current.fields).filter(([key]) => !key.startsWith("CUSTOMER_LIAISON_")));
      for (const [key, val] of Object.entries(customer.fields)) {
        // A just-created customer keeps what was typed in the form; otherwise only non-empty values overwrite.
        if (justCreated && mergedFields[key]?.trim()) continue;
        if (val?.trim() || !mergedFields[key]?.trim()) mergedFields[key] = val;
      }
      return {
        ...current, customerId: customer.id, partyType: businessId ? "BUSINESS" : "PERSON", customerBusinessId: businessId,
        fields: mergedFields,
        fieldsEn: current.fieldsEn && Object.fromEntries(Object.entries(current.fieldsEn).filter(([key]) => !key.startsWith("CUSTOMER_")))
      };
    });
    setCustomerSearch("");
    setCustomers([]);
    setLookupError("");
    setSearching(false);
    setNumberSetup(current => ({ ...current, error: "", businessId: "" }));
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
      const matches = (await internalApi<BusinessOption[]>(path)).filter(b => taxKey(b.taxCode) === key);
      if (matches.length > 1) throw new Error("Có nhiều pháp nhân trùng mã số thuế. Hãy chọn đúng pháp nhân ở mục Bên A.");
      return matches[0];
    };
    try {
      let business = await findBusiness();
      if (!business) {
        const missing = [[input.name, "tên pháp lý"], [input.address, "địa chỉ"], [input.representative, "người đại diện"]]
          .filter(([value]) => !value).map(([, label]) => label);
        if (missing.length) throw new Error(`Bổ sung ${missing.join(", ")} trong mục Khách hàng · Bên A để tạo pháp nhân.`);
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
      change(c => c.customerId === customerId && c.partyType === "BUSINESS" && !c.customerBusinessId &&
        taxKey(c.fields.CUSTOMER_TAX_CODE ?? "") === key ? { ...c, customerBusinessId: businessId } : c);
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
      const profile = await internalApi<CustomerLookupResult>(`/customers/${encodeURIComponent(content.customerId)}/profile`
        + (content.customerBusinessId ? `?businessId=${encodeURIComponent(content.customerBusinessId)}` : ""));
      if (!auto) {
        selectCustomer(profile.customer, profile.businessId);
        setCustomerNotice("Đã lấy lại thông tin Bên A theo hồ sơ khách hàng. Kiểm tra rồi bấm Lưu nháp.");
        return;
      }
      const emptyKeys = Object.entries(profile.customer.fields).filter(([k, v]) => Boolean(v?.trim()) && !content.fields[k]?.trim());
      if (emptyKeys.length > 0) {
        change(current => ({
          ...current,
          fields: {
            ...current.fields,
            ...Object.fromEntries(emptyKeys)
          }
        }));
      }
    } catch (e) { if (!auto) setCustomerNotice("Chưa lấy được thông tin khách hàng: " + (e as Error).message); }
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
  async function selectWordTemplate(t: TemplateDefinition) {
    receipt.current = undefined;
    const version = ++wordReadVersion.current;
    change(c => ({...c, ...(t.wordStorageKey ? {name:"",fields:Object.fromEntries(Object.entries(c.fields).filter(([key]) => c.customerId && key.startsWith("CUSTOMER_"))),items:[],milestones:[],effectiveDate:null,expireDate:null} : {fields:Object.fromEntries(Object.entries(c.fields).filter(([key]) => t.fields.some(f => f.key === key)))}), templateId:String(t.id), templateSnapshot:t, terms:structuredClone(t.terms)}));
    setWordInfo("");
    if (t.wordStorageKey) await readWordDetails(t, version);
  }
  /** Fills what the template's Word file says (name, dates, Bên A/B, items, the payment schedule "Đợt 1: 50% …") into the empty parts of the draft. */
  async function readWordDetails(t: TemplateDefinition, version = ++wordReadVersion.current) {
    setWordInfo("Đang đọc thông tin từ bản Word đã lưu…");
    try {
      const details = await internalApi<{name:string;fields:Record<string,string>;effectiveDate:string|null;expireDate:string|null;totalAmount:number|null;items:DraftItem[];notes:string[];milestones?:DraftMilestone[];paymentMode?:"PERCENT"|"AMOUNT"|null}>(`/contract-templates/${encodeURIComponent(String(t.id))}/word-details`);
      if (version !== wordReadVersion.current) return;
      // The instalments the text writes out ("Đợt 1: 40% …") become the schedule, unless one was typed already.
      const schedule = details.milestones?.length && details.paymentMode ? details.milestones : [];
      change(c => String(c.templateId) !== String(t.id) ? c : {...c,
        name:c.name.trim() ? c.name : details.name,
        effectiveDate:c.effectiveDate || details.effectiveDate, expireDate:c.expireDate || details.expireDate,
        fields:{...c.fields,...Object.fromEntries(Object.entries(details.fields).filter(([key]) => !(c.customerId && key.startsWith("CUSTOMER_")) && !c.fields[key]?.trim() && t.fields.some(f => f.key === key)))},
        items:c.items.length ? c.items : details.items,
        ...(schedule.length && !c.milestones?.length ? { paymentMode: details.paymentMode!, milestones: schedule.map(m => ({ ...m, key: crypto.randomUUID() })) } : {})});
      const scheduleInfo = schedule.length ? `Đã nhận diện ${schedule.length} đợt thanh toán từ văn bản (${schedule.map(m => details.paymentMode === "PERCENT" ? `${m.percent}%` : money(m.amount)).join(" + ")}), kiểm tra lại ở phần Lịch thanh toán. ` : "";
      setWordInfo(`Đã điền thông tin nhận diện từ Word. ${details.totalAmount != null ? `Tổng tiền ghi trong tài liệu: ${money(details.totalAmount)}. ` : ""}${scheduleInfo}Hãy đối chiếu và chọn khách nhận hợp đồng. ${details.notes.join(" ")}`);
    } catch(e) {if(version === wordReadVersion.current) setWordInfo("Chưa đọc được thông tin tự động: " + (e as Error).message);}
  }
  async function createCustomer() {
    const f = content.fields;
    const business = content.partyType === "BUSINESS";
    // A business: the account is the contact person; the company, its representative, phone and email are Bên A.
    const customerForm: CustomerInput = business ? { partyType: groupCustomer ? "GROUP" : "BUSINESS", groupName: groupCustomer ? groupName : "",
      name: f.CUSTOMER_LIAISON_NAME || "", phone: f.CUSTOMER_LIAISON_PHONE || "", email: f.CUSTOMER_LIAISON_EMAIL || "", contactTitle: f.CUSTOMER_LIAISON_TITLE || "",
      company: f.CUSTOMER_COMPANY || "", taxCode: f.CUSTOMER_TAX_CODE || "", address: f.CUSTOMER_ADDRESS || "",
      representative: f.CUSTOMER_CONTACT_NAME || "", companyPhone: f.CUSTOMER_CONTACT_PHONE || "", companyEmail: f.CUSTOMER_EMAIL || "",
      representativeTitle: f.CUSTOMER_CONTACT_TITLE || "", fax: f.CUSTOMER_FAX || "", bankAccountNumber: f.CUSTOMER_BANK_ACCOUNT_NUMBER || "", bankName: f.CUSTOMER_BANK_NAME || "" }
      // A person too: the account is the contact person; who the contract names (Bên A) is the holder.
      : { partyType: "PERSON", name: f.CUSTOMER_LIAISON_NAME || "", phone: f.CUSTOMER_LIAISON_PHONE || "", email: f.CUSTOMER_LIAISON_EMAIL || "",
        contactTitle: f.CUSTOMER_LIAISON_TITLE || "", company: "", taxCode: f.CUSTOMER_TAX_CODE || "", address: f.CUSTOMER_ADDRESS || "",
        representative: f.CUSTOMER_CONTACT_NAME || f.CUSTOMER_COMPANY || "", companyPhone: f.CUSTOMER_CONTACT_PHONE || "", companyEmail: f.CUSTOMER_EMAIL || "",
        bankAccountNumber: f.CUSTOMER_BANK_ACCOUNT_NUMBER || "", bankName: f.CUSTOMER_BANK_NAME || "" };
    if (customerBusy) return;
    if (!customerCreateReady(customerForm)) { setCustomerCreateError(business ? `Điền ${groupCustomer ? "tên tổng công ty, " : ""}tên công ty, mã số thuế, người đại diện công ty, họ tên và SĐT người liên hệ.` : "Điền họ và tên người đứng tên ở Bên A, họ tên và SĐT người liên hệ."); return; }
    if (business && !customerForm.address?.trim()) { setCustomerCreateError("Điền địa chỉ công ty."); return; }
    if (!business && !(customerForm.address?.trim() && customerForm.companyPhone?.trim())) { setCustomerCreateError("Điền địa chỉ và số điện thoại của khách hàng cá nhân."); return; }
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
  async function save() { if (!form.current?.reportValidity()) return;
    if (!content.customerId) { setError("Tìm và chọn khách hàng trước khi lưu nháp."); focusIssue("partyType"); return; } setBusy(true); setError(""); setSuccess(""); setConflict(false);
    try {
      // The Word as edited now, with the form's values filled in, is what gets saved; its items go with it (the token covers them).
      const word = await prepareWord.current?.();
      if (!word && receipt.current === null) throw new Error("Văn bản Word chưa mở xong. Thử lại sau giây lát.");
      const latest = word ? { ...content, wordItemsTable: !!word.items, items: word.items ?? [], vatPercent: word.items ? word.vatPercent : content.vatPercent } : content;
      const payload = { content: contentForServer(latest), wordPreviewToken: word?.token ?? receipt.current, renewalSourceId: renewal?.id, rowVersion: record?.rowVersion, versionRowVersion: record?.versionRowVersion, parentDocumentId: id ? null : parent?.record.id ?? null, printedCopies: copies.printed, expectedReturnCopies: copies.expected };
      const saved = await internalApi<DraftRecord>(id ? `/contract-drafts/${id}` : "/contract-drafts", id ? "PUT" : "POST", payload);
      receipt.current = undefined;
      refilled.current = `${saved.id}:${saved.versionNo}`;
      setRecord(saved); setCopiesEdit(null);
      setContent({ ...saved.content, fields: { ...DEFAULT_PROVIDER_FIELDS, ...saved.content.fields } });
      setDirty(false); dirtyRef.current = false; setSuccess("Đã lưu bản nháp thành công." + (word?.unfilled.length ? ` Văn bản Word không còn dòng để điền: ${word.unfilled.join(", ")}. Hãy tự thêm vào Word nếu cần.` : "")); if (!id) router.replace(`/workspace/contracts/drafts/${saved.id}`);
    } catch (e) { setError((e as Error).message); if(e instanceof InternalApiError && e.issues.length) focusIssue(e.issues[0].path); setConflict(e instanceof InternalApiError && e.status === 409); } finally { setBusy(false); }
  }
  async function reload() { if (dirty && !window.confirm("Tải lại sẽ bỏ nội dung chưa lưu của bạn. Tiếp tục?")) return; retryLoad(v => v + 1); setConflict(false); }
  function moveTerm(index: number, offset: number) { keepInView(`contract-term-${content.terms[index].key}`, offset < 0 ? `Đưa điều ${index + offset + 1} lên` : `Đưa điều ${index + offset + 1} xuống`); change(c => { const terms = [...c.terms]; [terms[index], terms[index + offset]] = [terms[index + offset], terms[index]]; return { ...c, terms }; }); }
  /** The Sếp drafts only renewals: one they are making now, or one they made. */
  const directorDraft = user.canApprove && !user.canCheck && (record ? record.content.directorOrigin === true && String(record.employeeId) === String(user.id) : !!renewal);
  const readOnly = !user.canWrite && !user.canCheck && !directorDraft || !!record && !record.canEdit;
  if (loading) return <div className={s.empty}>Đang chuẩn bị không gian soạn thảo…</div>;
  if (!template || (id && !record)) return <div className={s.empty}><p role="alert">{error || "Chưa có mẫu hợp đồng hoạt động. Liên hệ quản trị để khởi tạo mẫu."}</p><button className={ui.secondaryButton} onClick={() => retryLoad(v => v + 1)}>Thử lại</button><Link href="/workspace/contracts/drafts">Về danh sách nháp</Link></div>;
  const canEditTerms = user.canCheck || directorDraft || (user.canWrite && (!record || String(record.employeeId) === String(user.id)));
  const showWordSections = !!template.wordStorageKey || content.terms.some(isGroupedWordSection);
  const inlineWord = !!template.wordStorageKey && canEditTerms && !readOnly;
  const editor = <div className={s.formPane}><form ref={form} onSubmit={e => { e.preventDefault(); void save(); }}><fieldset disabled={busy || readOnly} style={{ border: 0, padding: 0, minWidth: 0 }}>
    <section id="contract-info" tabIndex={-1} className={s.section}><h2><FileText/>Thông tin hợp đồng</h2><div className={s.fields}>
      {record?.renewalSourceId && <p>Gia hạn từ <Link href={`/workspace/contracts/drafts/${record.renewalSourceId}`}>{record.renewalSourceCode}</Link></p>}
      {renewal && <div className={ui.notice}>Gia hạn từ <Link href={`/workspace/contracts/drafts/${renewal.id}`}>{renewal.code}</Link></div>}
      <Field label="Loại văn bản"><select className={ui.field} value={id || parent ? String(template.documentType ?? 1) : typeFilter} disabled={!!id || !!parent || !!renewal} onChange={e => {
        const next = e.target.value; setTypeFilter(next);
        const first = templates.find(t => !next || (t.documentType ?? 1) === Number(next));
        if (!first || (next && (template.documentType ?? 1) === Number(next))) return;
        if (dirty && !window.confirm("Đổi loại văn bản sẽ chọn mẫu khác và thay nội dung theo mẫu đó. Tiếp tục?")) return;
        void selectWordTemplate(first); }}>{!id && !parent && <option value="">Tất cả loại văn bản</option>}{typeOptions(categories, template.documentType ?? 1).map(c => <option key={c.id} value={c.id}>{c.name}</option>)}</select></Field>
      <Field label="Mẫu văn bản" required><select required className={ui.field} value={content.templateId} disabled={!!id || !!renewal} onChange={e => { const t = templates.find(t => String(t.id) === e.target.value)!; if (dirty && !window.confirm("Đổi mẫu sẽ thay nội dung theo mẫu mới. Tiếp tục?")) return; void selectWordTemplate(t); }}>{templates.filter(t => parent ? parent.relations.childTemplates.some(c => c.id === String(t.id)) : !typeFilter || (t.documentType ?? 1) === Number(typeFilter)).map(t => <option value={t.id} key={t.id}>{t.name}</option>)}{!templates.some(t => t.id === template.id) && <option value={template.id}>{template.name}</option>}</select></Field>
      {parent && <Field label="Thuộc hợp đồng"><p><Link href={`/workspace/contracts/drafts/${parent.record.id}`}>{parent.record.code} · {parent.record.content.name}</Link></p><span className={s.muted} style={{ fontWeight: 400 }}>Cùng khách hàng và thông tin hai bên với hợp đồng; chỉ chọn được mẫu con của mẫu hợp đồng này.</span></Field>}
      {pickingParent && (() => {
        const parentTemplateId = template.parentTemplateId ? String(template.parentTemplateId) : "";
        const options = (contracts ?? []).filter(c => String(c.templateId) === parentTemplateId);
        return <Field label="Thuộc hợp đồng">{parentTemplateId && <select className={ui.field} value="" disabled={!contracts || options.length === 0} onChange={e => attachTo(e.target.value, String(template.id))}>
            <option value="">{!contracts ? "Đang tải hợp đồng…" : options.length ? "Chọn hợp đồng để lấy khách hàng…" : "Chưa có hợp đồng dùng mẫu cha của mẫu này"}</option>
            {options.map(c => <option key={c.id} value={c.id}>{c.code} · {c.name} · {c.customerName}</option>)}</select>}
          <span className={s.muted} style={{ fontWeight: 400 }}>{parentTemplateId ? "Chọn hợp đồng để lấy khách hàng và thông tin hai bên từ hợp đồng, khỏi phải nhập lại." : "Mẫu này chưa gắn mẫu hợp đồng cha nên phải nhập khách hàng. Gắn mẫu cha ở trang Quản lý văn bản để lấy khách hàng từ hợp đồng."}</span></Field>;
      })()}
      {relations?.parent && <Field label="Thuộc hợp đồng"><p><Link href={`/workspace/contracts/drafts/${relations.parent.id}`}>{relations.parent.code} · {relations.parent.name}</Link></p></Field>}
      {!id && !parent && user.canManageTemplates && <TemplateUpload disabled={busy} onImported={t => { setTemplates(old => [t, ...old]); if (!dirty || window.confirm("Dùng mẫu vừa tải và bỏ thay đổi đang soạn?")) void selectWordTemplate(t); }}/>}
      {wordInfo && <p role="status" className={s.muted}>{wordInfo}</p>}
      <p className={s.muted}>{template.manualWordContent ? "Đối chiếu thông tin đã điền từ Word. Bạn có thể sửa văn bản, bảng và ảnh trong phần Nội dung hợp đồng." : template.isImported ? "Mẫu tải lên chưa được phê duyệt. Sửa nội dung file tại phần Nội dung hợp đồng; thông tin khách hàng không tự thay vào văn bản." : "Mẫu minh họa, chưa được công ty phê duyệt. Nội dung trống cần được người soạn bổ sung."}</p>
      <Field label="Ngôn ngữ hợp đồng"><select className={ui.field} value={bilingual ? "VI_EN" : "VI"} disabled={!!template.wordStorageKey} title={template.wordStorageKey ? "Mẫu Word giữ nguyên nội dung của file" : undefined}
        onChange={e => { const mode = e.target.value === "VI_EN" ? "VI_EN" : null; change(c => ({ ...c, languageMode: mode })); }}>
        <option value="VI">Tiếng Việt</option><option value="VI_EN">Song ngữ Anh – Việt (tiếng Anh trước, tiếng Việt in nghiêng)</option></select></Field>
      <Field label="Tên hợp đồng" required><input required maxLength={1000} className={ui.field} placeholder="Ví dụ: Hợp đồng cung cấp phần mềm…" value={content.name} onChange={e => change(c => ({ ...c, name: e.target.value }))}/></Field>
      {/* A div, not Field's label: the rule below has its own button and inputs. */}
      <div className={s.label}><span>Số hợp đồng</span><p>{content.contractNumber || record?.code || "Cấp khi lưu hợp đồng mới"}</p>{template.wordStorageKey && <span className={s.muted} style={{ fontWeight: 400 }}>Hệ thống tự sinh và tự điền vào dòng “Số: …” đầu văn bản; không cần nhập tay.</span>}
        {/* Every contract takes the company's number (Bên B); numbering by Bên A's rule is no longer offered. */}
        {!id && <NumberRule owner="0" compact/>}</div>
      {content.partyType === "BUSINESS" && <div className={s.columns}>
        <Field label="Số bản in giấy"><NumberInput className={ui.field} min={1} value={copies.printed} onValueChange={n => editCopies(n ?? 1, copies.expected ?? 1)}/></Field>
        <Field label="Số bản khách gửi lại"><NumberInput className={ui.field} min={0} max={copies.printed ?? undefined} disabled={copies.printed == null} value={copies.expected} onValueChange={n => editCopies(copies.printed ?? 1, n ?? 0)}/></Field>
      </div>}
      <Field label="Phương thức thanh toán"><select className={ui.field} value={content.paymentMethod ?? ""} onChange={e => change(c => ({ ...c, paymentMethod: (e.target.value || null) as DraftContent["paymentMethod"] }))}>
        <option value="">Chọn phương thức</option>
        <option value="BANK_TRANSFER">Chuyển khoản</option>
        <option value="CASH">Tiền mặt</option>
        <option value="CASH_OR_TRANSFER">Tiền mặt hoặc chuyển khoản</option>
      </select></Field>
      {bilingual && <Field label="Tên hợp đồng tiếng Anh" required><input maxLength={1000} className={ui.field} lang="en" placeholder="Ví dụ: Supply and installation contract" value={content.nameEn ?? ""} onChange={e => { const value = e.target.value; change(c => ({ ...c, nameEn: value })); }}/></Field>}
      <div className={s.columns}><Field label={rule.effectiveLabel} required={rule.effectiveRequired}><input type="date" aria-label={rule.effectiveLabel} className={ui.field} value={content.effectiveDate ?? ""} onChange={e => change(c => ({ ...c, effectiveDate: e.target.value || null }))}/></Field>{rule.expireShown && <Field label={rule.expireLabel} required={rule.expireRequired}><input required={rule.expireRequired} aria-label={rule.expireLabel} type="date" className={ui.field} min={content.effectiveDate ?? undefined} value={content.expireDate ?? ""} onChange={e => change(c => ({ ...c, expireDate: e.target.value || null }))}/></Field>}</div>
      {rule.parentMilestone && parentMilestones && parentMilestones.length > 0 && <Field label="Đợt thanh toán của hợp đồng" required><select id="parentMilestoneKey" className={ui.field} value={content.parentMilestoneKey ?? ""} onChange={e => { const m = parentMilestones.find(x => x.key === e.target.value);
        change(c => ({ ...c, parentMilestoneKey: m?.key ?? null, parentValues: withMilestone(c.parentValues, m), items: m && !c.items.length ? [{ productId: null, name: `Thanh toán ${m.title}`, quantity: 1, unitPrice: m.amount, discountPercent: 0, discountAmount: 0 }] : c.items })); }}>
        <option value="">Chọn đợt cần thanh toán…</option>{parentMilestones.map(m => <option key={m.key} value={m.key}>{m.title} — {money(m.amount)} ₫</option>)}</select></Field>}
    </div></section>
    {content.parentValues && Object.keys(content.parentValues).length > 0 && <section id="parent-contract" tabIndex={-1} className={s.section}><h2><Files/>Hợp đồng chính</h2>
      <p className={s.muted} style={{ marginBottom: 12 }}>Lấy từ hợp đồng đã ký, không sửa ở đây. Văn bản in các giá trị này ở chỗ mẫu có trường {"{{PARENT_…}}"}; kiểm tra lại trong văn bản Word.
        {parentDocId && <> <Link href={`/workspace/contracts/drafts/${parentDocId}`}>Mở hợp đồng chính</Link></>}</p>
      <div className={s.fields}>{PARENT_LABELS.filter(([key]) => content.parentValues?.[key]).map(([key, label]) => <Field key={key} label={label}>
        <input className={ui.field} value={content.parentValues?.[key] ?? ""} readOnly/></Field>)}
        {content.parentValues.PARENT_ITEM_LIST && <Field label="Hạng mục của hợp đồng"><textarea className={ui.field} rows={3} value={content.parentValues.PARENT_ITEM_LIST} readOnly/></Field>}</div>
    </section>}
    {relations && (relations.childTemplates.length > 0 || relations.children.length > 0 || canAttach) && <section id="attached-documents" tabIndex={-1} className={s.section}>
      <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: 12, flexWrap: "wrap" }}><h2><Files/>Văn bản đi kèm</h2>
        {canAttach && record && <DependentDocumentButton contractId={record.id} contractName={content.name}/>}</div>
      {!signedContract && relations.childTemplates.length > 0 && <p className={s.muted} style={{ marginBottom: 12 }}>Tạo văn bản đi kèm sau khi hợp đồng được ký.</p>}
      {(relations.childTemplates.length > 0 || relations.children.length > 0) && <div className={s.tableWrap}><table className={s.table}><thead><tr><th>Mẫu con</th><th>Văn bản</th><th>Trạng thái</th><th><span className="sr-only">Thao tác</span></th></tr></thead>
        <tbody>{[...relations.childTemplates.map(t => ({ template: t, documents: relations.children.filter(d => d.templateId === t.id) })),
          // A document whose template was hidden or detached later still shows, under its own type.
          ...relations.children.filter(d => !relations.childTemplates.some(t => t.id === d.templateId)).map(d => ({ template: null, documents: [d] }))]
          .map(({ template: child, documents }) => <tr key={child?.id ?? documents[0].id}>
            <td><strong>{child?.name ?? documentTypeLabel(documents[0].documentType)}</strong><div className={s.muted} style={{ fontSize: 13, marginTop: 4 }}>{documentTypeLabel(child?.documentType ?? documents[0].documentType)}</div></td>
            <td>{documents.length ? documents.map(d => <div key={d.id}><Link href={`/workspace/contracts/drafts/${d.id}`}>{d.code ?? `#${d.id}`} · {d.name}</Link></div>) : <span className={s.muted}>Chưa tạo</span>}</td>
            <td>{documents.length ? documents.map(d => <div key={d.id}><span className={s.badge}>{documentStatusLabel[d.status] ?? `Trạng thái ${d.status}`}</span></div>) : <span className={s.muted}>—</span>}</td>
            <td><div style={{ display: "flex", gap: 8, justifyContent: "flex-end" }}>{child && record && canAttach && <Link className={ui.secondaryButton} aria-label={`Tạo ${documentTypeLabel(child.documentType).toLowerCase()}`} href={`/workspace/contracts/drafts/new?parent=${record.id}&template=${child.id}`}><Plus size={15}/>Tạo</Link>}</div></td>
          </tr>)}</tbody></table></div>}
    </section>}
    <section id="customer-fields" tabIndex={-1} className={s.section}><h2><Users/>Khách hàng · Bên A</h2><div className={s.fields}>
      {!id && !parent && !renewal && <><Field label="Tìm khách hàng"><input type="search" className={ui.field} placeholder="Nhập email, mã số thuế hoặc số điện thoại…" value={customerSearch}
          onChange={event => {
            setCustomerSearch(event.target.value);
            setCustomers([]);
            setLookupError("");
            setSearching(Boolean(event.target.value.trim()));
          }}/></Field>
        {content.customerId && <p role="status">Đã chọn {content.partyType === "BUSINESS" ? content.fields.CUSTOMER_COMPANY : content.fields.CUSTOMER_CONTACT_NAME}</p>}
        {!customerSearch.trim() && !content.customerId && <p className={s.muted}>Nhập email, mã số thuế hoặc số điện thoại để tìm khách có sẵn.</p>}
        {lookupError ? <p role="alert" className={ui.error}>{lookupError}</p> : searching ?
          <p role="status">Đang tìm khách hàng…</p> : customerSearch.trim() && (customers.length ?
          <ul className={s.fields} aria-label="Kết quả tìm khách hàng">{customers.map(result => <li key={result.businessId ? `business-${result.businessId}` : `customer-${result.customer.id}`}>
            <button type="button" className={ui.secondaryButton} onClick={() => selectCustomer(result.customer, result.businessId)}>
              {result.businessName || result.customer.name} · {result.businessId ? "Doanh nghiệp" : "Cá nhân"}
              {["CUSTOMER_TAX_CODE", "CUSTOMER_CONTACT_PHONE", "CUSTOMER_EMAIL"].map(key => result.customer.fields[key]).filter(Boolean).map((value, index) => <span key={index}> · {value}</span>)}
            </button>
          </li>)}</ul> : <p role="status">Không tìm thấy khách hàng phù hợp.</p>)}
        <button type="button" className={ui.secondaryButton} disabled={customerBusy} onClick={() => {
          setCustomerCreateError("");
          setCreatingCustomer(!creatingCustomer);
          if (!creatingCustomer) {
            change(c => ({ ...c, customerId: "", customerBusinessId: null, partyType: "PERSON",
              fields: c.customerId ? Object.fromEntries(Object.entries(c.fields).filter(([k]) => !k.startsWith("CUSTOMER_"))) : c.fields }));
          }
        }}><Plus size={16}/>{creatingCustomer ? "Đóng tạo khách hàng" : "Tạo nhanh khách hàng"}</button>
      </>}
      {id && record?.canEdit && !!content.customerId && <button type="button" className={ui.secondaryButton} onClick={() => void refillCustomer(false)}><RefreshCw size={16}/>Lấy lại thông tin khách hàng</button>}
      {customerNotice && <p role="status" className={ui.notice}>{customerNotice}</p>}
      {creatingCustomer ? <><Field label="Loại khách hàng"><select className={ui.field} value={groupCustomer ? "GROUP" : content.partyType} onChange={e => {
        const type = e.target.value; setGroupCustomer(type === "GROUP"); change(c => ({ ...c, partyType: type === "GROUP" ? "BUSINESS" : type }));
      }}><option value="PERSON">Cá nhân</option><option value="BUSINESS">Doanh nghiệp</option><option value="GROUP">Tổng công ty</option></select></Field>
        {groupCustomer && <Field label="Tên tổng công ty" required><input className={ui.field} maxLength={500} value={groupName} onChange={e => setGroupName(e.target.value)}/></Field>}</>
        : renewal ? <p>{renewal.customerName}</p> : <PartyEditor key={numberSetup.businessId || "customer-party"} content={content} change={change} useDraftFields={!id}/>}
      {content.partyType && <ContactPerson content={content} editing={creatingCustomer} setField={setField}/>}
    </div></section>
    {/* What Bên A of the contract says: the company and its representative (or the person), apart from who we work with. */}
    <section id="customer-party-fields" tabIndex={-1} className={s.section}>
      <h2>{content.partyType === "BUSINESS" ? "Công ty và người đại diện · ghi vào hợp đồng" : "Thông tin khách hàng · ghi vào hợp đồng"}</h2><div className={s.fields}>
      {template.fields.filter(f => f.key.startsWith("CUSTOMER_") && !f.key.startsWith("CUSTOMER_LIAISON_")
        // The company comes from the Tên công ty dropdown once one is chosen.
        && !(f.key === "CUSTOMER_COMPANY" && content.partyType === "BUSINESS" && content.customerBusinessId && !creatingCustomer)
        && !(COMPANY_ONLY.includes(f.key) && content.partyType !== "BUSINESS" && !creatingCustomer && !content.fields[f.key]?.trim()))
        .sort((a, b) => partyRank(a.key) - partyRank(b.key)).map(partyField)}
      {(!id && (creatingCustomer || content.partyType === "BUSINESS")) && [
        { key: "CUSTOMER_CONTACT_NAME", label: content.partyType === "BUSINESS" ? "Người đại diện công ty" : "Họ và tên" },
        { key: "CUSTOMER_TAX_CODE", label: "Mã số thuế" }, { key: "CUSTOMER_EMAIL", label: "Email" }
      ].filter(f => !template.fields.some(existing => existing.key === f.key)).map(f => partyField({...f, required:false}))}
      {creatingCustomer && <button type="button" disabled={customerBusy} className={ui.secondaryButton} onClick={createCustomer}>Tạo và chọn khách hàng</button>}
      {creatingCustomer && customerCreateError && <p className={ui.error} role="alert">{customerCreateError}</p>}
      {!creatingCustomer && !id && content.customerId && content.partyType === "BUSINESS" && !content.customerBusinessId &&
        <button type="button" className={ui.secondaryButton} disabled={numberSetup.busy} onClick={setupCustomerNumber}>Dùng thông tin Bên A cho pháp nhân</button>}
      {numberSetup.error && <p className={ui.error} role="alert">{numberSetup.error}</p>}
    </div></section>
    <section id="provider-fields" tabIndex={-1} className={s.section}><details open={!template.wordStorageKey || undefined}><summary><Building2/> Công ty mình · Bên B</summary><div className={s.fields}>{template.fields.filter(f => f.key.startsWith("PROVIDER_")).map(partyField)}</div></details></section>
    <section id="contract-terms" tabIndex={-1} className={s.section}><h2><ListChecks/>{showWordSections ? "Nội dung hợp đồng" : "Điều khoản hợp đồng"}</h2>
      {/* The items table sits in the contract's content: the Word table itself when the Word file has one, otherwise this table. */}
      {/* Items and prices are only the price table written in the Word text; there is no separate items table to fill. */}
      {template.wordStorageKey && <TemplateUpload key={String(template.id) + ":" + template.wordStorageKey} draft={record ?? undefined} onImported={() => {}}
        inline={{readOnly:!inlineWord,content,saved:record?.content,templateId:String(template.id),renewalId:renewal?.id,receipt,prepareSave:prepareWord,saving:busy,changed:() => {setDirty(true); dirtyRef.current=true;setSuccess("");},
          onItems: value => {
            if (readOnly) return;
            // No items table in the Word: no items, and none required (the server decides the same when it opens the Word).
            if (!value) { if (content.wordItemsTable !== false || content.items.length) change(c => ({ ...c, wordItemsTable: false, items: [] })); return; }
            if (content.wordItemsTable === true && JSON.stringify(value.items) === JSON.stringify(content.items) && value.vatPercent === content.vatPercent) return;
            change(c => ({ ...c, wordItemsTable: true, items: value.items, vatPercent: value.vatPercent }));
          }}}/>}
      <fieldset hidden={!!template.wordStorageKey} disabled={!canEditTerms || showWordSections} style={{border:0,padding:0}}>
      {!template.isImported && <Field label="Căn cứ hợp đồng"><textarea className={`${ui.field} ${s.termContent}`} maxLength={4000} value={content.fields.CONTRACT_LEGAL_BASES ?? ""} onChange={e => setField("CONTRACT_LEGAL_BASES", e.target.value)}/></Field>}
      <div style={{ marginTop: 18 }}>{showWordSections
        ? wordDisplaySections(content.terms).map(section => (
          <div className={s.lineItem} id={`contract-term-${section.key}`} tabIndex={-1} key={section.key}>
            <h3>{section.title}</h3>
            {section.content && <p style={{ whiteSpace: "pre-wrap", overflowWrap: "anywhere" }}>{section.content}</p>}
          </div>
        ))
        : content.terms.map((term, index) => <div className={s.lineItem} id={`contract-term-${term.key}`} tabIndex={-1} key={term.key}><header><strong style={{ fontSize: 13 }}>Điều {index + 1}{!term.editable ? " · Cố định theo mẫu" : ""}</strong><div><button type="button" className={s.iconButton} disabled={!!content.templateSnapshot?.wordStorageKey || index === 0} aria-label={`Đưa điều ${index + 1} lên`} onClick={() => moveTerm(index, -1)}><ArrowUp size={15}/></button><button type="button" className={s.iconButton} disabled={!!content.templateSnapshot?.wordStorageKey || index === content.terms.length - 1} aria-label={`Đưa điều ${index + 1} xuống`} onClick={() => moveTerm(index, 1)}><ArrowDown size={15}/></button><button type="button" className={s.iconButton} disabled={!canEditTerms} aria-label={`Xóa điều ${index + 1}`} onClick={() => change(c => ({ ...c, terms: c.terms.filter(t => t.key !== term.key) }))}><Trash2 size={15}/></button></div></header>
        <Field label="Tiêu đề điều khoản" required><input required disabled={!canEditTerms} maxLength={500} className={ui.field} value={term.title} onChange={e => change(c => ({ ...c, terms: c.terms.map(t => t.key === term.key ? { ...t, title: e.target.value } : t) }))}/></Field>
        <Field label="Nội dung"><textarea disabled={!canEditTerms} maxLength={20000} className={`${ui.field} ${s.termContent}`} placeholder="Nhập nội dung điều khoản…" value={term.content} onChange={e => change(c => ({ ...c, terms: c.terms.map(t => t.key === term.key ? { ...t, content: e.target.value } : t) }))}/></Field>
      </div>)}</div>{!showWordSections && <select aria-label="Thêm mục" className={ui.field} value="" onChange={e => {
        const title = e.target.value;
        if (title) change(c => ({ ...c, terms: [...c.terms, { key: crypto.randomUUID(), title, content: "", editable: true }] }));
      }}>
        <option value="">Thêm mục</option>
        <option>Điều khoản bổ sung</option>
        <option>Định nghĩa</option>
        <option>Phụ lục</option>
      </select>}
    </fieldset></section>{rule.milestones && <PaymentEditor content={content} change={change}/>}<section className={s.section}><h2>Thông tin bổ sung theo mẫu</h2>{template.fields.filter(f => !f.key.startsWith("CUSTOMER_") && !f.key.startsWith("PROVIDER_") && f.key !== "CONTRACT_LEGAL_BASES").map(f => <Field key={f.key} label={f.label} required={f.required} >{f.dataType === "SELECT" ? <select className={ui.field} value={content.fields[f.key] ?? ""} onChange={e => setField(f.key,e.target.value)}><option value="">Chọn giá trị</option>{f.options?.map(o => <option key={o}>{o}</option>)}</select> : <input className={ui.field} type={f.dataType === "DATE" ? "date" : f.dataType === "NUMBER" ? "number" : "text"} step="any" min={f.min ?? undefined} max={f.max ?? undefined} value={content.fields[f.key] ?? ""} onChange={e => setField(f.key,e.target.value)}/>}</Field>)}</section><section className={ui.notice}><strong>Nháp có thể lưu khi chưa hoàn thiện</strong>{issues.length > 0 && <ul>{issues.map((issue,i) => <li key={i}><button type="button" className={ui.secondaryButton} onClick={() => focusIssue(issue.path)}>{issue.message}</button></li>)}</ul>}<p className={s.muted} style={{ marginTop: 6 }}>{missing.length ? `Cần bổ sung: ${missing.join(", ")}.` : "Đã đủ các trường thông tin của mẫu. Hợp đồng vẫn là bản nháp, chưa được duyệt hoặc ký."}</p></section>
  </fieldset></form></div>;
  return <><div className={s.editorHeader}><Link href="/workspace/contracts/drafts" className={s.iconButton} aria-label="Về danh sách"><ArrowLeft size={20}/></Link><div><h1>{readOnly ? `Xem ${documentTypeLabel(template.documentType).toLowerCase()}` : id ? `Chỉnh sửa ${documentTypeLabel(template.documentType).toLowerCase()}` : parent ? "Tạo văn bản đi kèm" : "Tạo hợp đồng"}</h1>{record && <p className={s.muted}>{`${record.employeeName} · Cập nhật ${dateTime(record.updatedAt)}`}</p>}</div><div className={s.actions}><span className={`${s.badge} ${dirty ? s.warning : ""}`}>{dirty ? "Chưa lưu thay đổi" : record ? "Đã lưu" : "Nháp mới"}</span>{!readOnly && <button disabled={busy || customerBusy} className={ui.primaryButton} onClick={save}><Save size={17}/>{busy ? "Đang lưu…" : "Lưu nháp"}</button>}</div></div>
    {(error || success) && <div className={s.messages}>{error && <div role="alert" className={ui.error}>{error}{conflict && <button className={ui.secondaryButton} style={{ marginLeft: 12 }} onClick={reload}>Tải lại bản mới</button>}</div>}{success && <div role="status" className={ui.notice}>{success}</div>}</div>}
    <div className={s.messages}>
      {record ? <ReviewPanel record={record} dirty={dirty} onChanged={() => retryLoad(v => v + 1)}
        onLocate={path => { setTab("edit"); requestAnimationFrame(() => focusIssue(path)); }}
        beforeReview={!record.content.officeOrigin && !record.content.directorOrigin && <ApprovalPanel record={record} dirty={dirty} onChanged={() => retryLoad(v => v + 1)}/>}/>
        : <SigningWorkflowGuide direct={directorDraft || (user.canCheck && !user.canWrite)} director={directorDraft} business={content.partyType === "BUSINESS"}/>}
    </div>
    {/* A Word draft is edited full width: its PDF is updated and opened from the Word toolbar, no preview pane. */}
    {inlineWord ? <div className={s.editorBody} style={{display:"block",height:"auto"}}>{editor}<WordDraftPreview downloadOnly content={content} draftId={record?.id} dirty={dirty}/></div> : <>
    <div className={s.mobileTabs}><button type="button" className={tab === "edit" ? ui.primaryButton : ui.secondaryButton} onClick={() => setTab("edit")}>Soạn thảo</button><button type="button" className={tab === "preview" ? ui.primaryButton : ui.secondaryButton} onClick={() => setTab("preview")}>Xem trước</button></div>
    <div className={s.editorBody} style={mobile ? {height:"calc(100dvh - 140px)",minHeight:480}:undefined}><PanelGroup direction="horizontal">
      <Panel defaultSize={50} minSize={30} style={mobile ? {display:tab==="edit"?"block":"none",flexGrow:1}:undefined}>{editor}</Panel>
      {!mobile && <PanelResizeHandle aria-label="Điều chỉnh chiều rộng vùng soạn thảo" style={{width:10,display:"grid",placeItems:"center"}}><GripVertical size={14}/></PanelResizeHandle>}
      <Panel defaultSize={50} minSize={30} style={mobile ? {display:tab==="preview"?"block":"none",flexGrow:1}:undefined}>
        {content.templateSnapshot?.wordStorageKey ? <WordDraftPreview content={content} draftId={record?.id} dirty={dirty}/> : <DraftPreview content={content} code={record?.code} signed={record?.status === 4 || record?.status === 5}/>}
      </Panel></PanelGroup></div></>}
  </>;
}

/** Bên A labels by party: a business names its company and representative; old templates still carry "Tên bên khách hàng". */
/** Bên A in the order a contract's party block lists it; a key not listed keeps its place after these. */
const PARTY_ORDER = ["CUSTOMER_COMPANY", "CUSTOMER_ADDRESS", "CUSTOMER_CONTACT_PHONE", "CUSTOMER_FAX", "CUSTOMER_TAX_CODE", "CUSTOMER_CONTACT_NAME",
  "CUSTOMER_CONTACT_TITLE", "CUSTOMER_BANK_ACCOUNT_NUMBER", "CUSTOMER_BANK_NAME", "CUSTOMER_EMAIL"];
const partyRank = (key: string) => { const i = PARTY_ORDER.indexOf(key); return i < 0 ? PARTY_ORDER.length : i; };
/** A company's fax and representative's title mean nothing for a person, unless the draft already has them. */
const COMPANY_ONLY = ["CUSTOMER_FAX", "CUSTOMER_CONTACT_TITLE"];

function partyLabel(key: string, business: boolean): string | undefined {
  const labels: Record<string, [string, string]> = {
    CUSTOMER_COMPANY: ["Tên công ty", "Tên khách hàng"], CUSTOMER_CONTACT_NAME: ["Người đại diện công ty", "Họ và tên"],
    CUSTOMER_CONTACT_PHONE: ["SĐT công ty", "Số điện thoại"], CUSTOMER_EMAIL: ["Email công ty", "Email"], CUSTOMER_ADDRESS: ["Địa chỉ công ty", "Địa chỉ"],
    CUSTOMER_CONTACT_TITLE: ["Chức vụ người đại diện", "Chức vụ"], CUSTOMER_FAX: ["Fax", "Fax"],
    CUSTOMER_BANK_ACCOUNT_NUMBER: ["Tài khoản số", "Tài khoản số"], CUSTOMER_BANK_NAME: ["Tại ngân hàng", "Tại ngân hàng"],
  };
  return labels[key]?.[business ? 0 : 1];
}

/** The contact person of a business or a person: works with us, gets the review link and the OTP, never in the contract.
 * Typed only while quick-creating the customer; otherwise read from the customer account. */
function ContactPerson({ content, editing, setField }: { content: DraftContent; editing: boolean; setField: (key: string, value: string) => void }) {
  const f = content.fields;
  const rows: [string, string, boolean][] = [["CUSTOMER_LIAISON_NAME", "Họ tên", true], ["CUSTOMER_LIAISON_TITLE", "Chức vụ", false],
    ["CUSTOMER_LIAISON_PHONE", "SĐT (đăng nhập cổng khách hàng)", true], ["CUSTOMER_LIAISON_EMAIL", "Email", false]];
  if (!editing && !rows.some(([key]) => f[key]?.trim())) return null;
  return <div className={s.lineItem}><strong>Người liên hệ</strong>
    {editing ? rows.map(([key, label, required]) => <Field key={key} label={label} required={required}>
        <input className={ui.field} maxLength={key.endsWith("EMAIL") ? 255 : 200} value={f[key] ?? ""} onChange={e => setField(key, e.target.value)}/></Field>)
      : <p>{[f.CUSTOMER_LIAISON_NAME, f.CUSTOMER_LIAISON_TITLE, f.CUSTOMER_LIAISON_PHONE, f.CUSTOMER_LIAISON_EMAIL].filter(v => v?.trim()).join(" · ")}</p>}
  </div>;
}
