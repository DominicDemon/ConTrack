"use client";
import { sendIssues, focusIssue, DEFAULT_PROVIDER_FIELDS } from "../../../Shared/draft-validation";
import { ruleFor } from "../../../Shared/document-rules";
import { onNotificationRefresh } from "../../../Shared/notification-navigation";
import { PaymentEditor } from "./draft-details";

import { useCallback, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { ArrowLeft, Save } from "lucide-react";
import {
  completePartyFields,
  contentForServer,
  internalApi,
  InternalApiError,
  money,
  dateTime,
  documentTypeLabel,
  type DraftRelations,
  type DependentSource,
  type DraftMilestone,
  type DraftContent,
  type DraftRecord,
  type TemplateDefinition,
  type CustomerLookupResult,
  type DraftItem,
} from "@/services/internal-api";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import WordDraftPreview from "./word-draft-preview";
import TemplateUpload, { type WordForSave } from "./template-upload";
import ReviewPanel from "./review-panel";
import SigningWorkflowGuide from "./signing-workflow-guide";
import ApprovalPanel from "./approval-panel";
import { useInternalUser } from "./internal-shell";
import { useLeaveGuard } from "./use-leave-guard";
import { blankDraft, withTemplateDefaults, type ParentContract } from "./draft-fields";
import { ExtraFieldsSection, GeneralSection } from "./draft-general-section";
import { AttachedDocumentsSection, ParentContractSection } from "./draft-attached-sections";
import { CustomerPartySection, CustomerSection, ProviderSection } from "./draft-party-sections";
import { TermsSection } from "./draft-terms-section";
import { useDraftCustomer } from "./use-draft-customer";
import { useDraftRelations } from "./use-draft-relations";
import s from "./workspace.module.css";
export default function DraftEditor({ id }: { id?: string }) {
  const user = useInternalUser();
  const router = useRouter();
  const [content, setContent] = useState<DraftContent>(blankDraft);
  const [record, setRecord] = useState<DraftRecord | null>(null);
  const [templates, setTemplates] = useState<TemplateDefinition[]>([]);
  const [busy, setBusy] = useState(false);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [success, setSuccess] = useState("");
  const [conflict, setConflict] = useState(false);
  const [dirty, setDirty] = useState(false);
  const dirtyRef = useRef(false);
  const form = useRef<HTMLFormElement>(null);
  const [loadAttempt, setLoadAttempt] = useState(0);
  const [wordInfo, setWordInfo] = useState("");
  /** Paper copies typed here and not saved yet; null = as saved, or 2 printed / 1 returned for a new contract. */
  const [copiesEdit, setCopiesEdit] = useState<{ printed: number; expected: number } | null>(null);
  const copies =
    copiesEdit ??
    (record ? { printed: record.printedCopies, expected: record.expectedReturnCopies } : { printed: 2, expected: 1 });
  const editCopies = (printed: number, expected: number) => {
    setCopiesEdit({ printed, expected });
    setDirty(true);
    dirtyRef.current = true;
    setSuccess("");
  };
  /** A new document attached to this contract (?parent=…&template=…): made from any template of a dependent type (templateIds), for its customer. */
  const [renewal, setRenewal] = useState<DraftRecord | null>(null);
  const [parent, setParent] = useState<ParentContract | null>(null);
  const [typeFilter, setTypeFilter] = useState("");
  const receipt = useRef<string | null | undefined>(undefined);
  const prepareWord = useRef<(() => Promise<WordForSave | null>) | null>(null);
  const wordReadVersion = useRef(0);
  const retryLoad = (next: (v: number) => number) => {
    setLoading(true);
    setError("");
    setLoadAttempt(next);
  };
  useEffect(() => {
    let active = true;
    const query = id ? null : new URLSearchParams(window.location.search);
    const parentId = query?.get("parent") ?? null;
    const prefillCustomerId = !parentId && !query?.get("renew") ? query?.get("customerId") : null;
    void Promise.all([
      internalApi<TemplateDefinition[]>("/contract-templates"),
      id ? internalApi<DraftRecord>(`/contract-drafts/${id}`) : Promise.resolve(null),
      parentId
        ? Promise.all([
            internalApi<DraftRecord>(`/contract-drafts/${parentId}`),
            internalApi<DraftRelations>(`/contract-drafts/${parentId}/related`),
            internalApi<DependentSource>(`/contract-drafts/${parentId}/dependent-templates`),
          ])
        : Promise.resolve(null),
      query?.get("renew")
        ? internalApi<DraftRecord>(`/contract-drafts/${encodeURIComponent(query.get("renew")!)}/renewal-source`)
        : Promise.resolve(null),
      prefillCustomerId
        ? internalApi<CustomerLookupResult>(`/customers/${encodeURIComponent(prefillCustomerId)}/profile`)
        : Promise.resolve(null),
    ])
      .then(([ts, draft, attached, source, customerProfile]) => {
        if (!active) return;
        let started: TemplateDefinition | null = null;
        ts = ts.map(completePartyFields);
        setTemplates(ts);
        setRecord(draft);
        setRenewal(source);
        if (source) {
          const next = new Date(source.content.expireDate! + "T00:00:00Z");
          next.setUTCDate(next.getUTCDate() + 1);
          const today = new Date(Date.now() + 7 * 3600000).toISOString().slice(0, 10);
          const after = next.toISOString().slice(0, 10);
          setContent({
            ...source.content,
            contractNumber: null,
            officeOrigin: undefined,
            directorOrigin: undefined,
            effectiveDate: after > today ? after : today,
            expireDate: null,
          });
        } else if (attached) {
          const [contract, related, dependent] = attached;
          // Any template of a dependent type (appendix, handover, acceptance, payment request…), the contract's own child templates first.
          const allowed = dependent.templates
            .map((o) => ts.find((t) => String(t.id) === o.id))
            .filter((t): t is TemplateDefinition => !!t);
          const chosen = allowed.find((t) => String(t.id) === query?.get("template")) ?? allowed[0];
          if (!chosen)
            throw new Error(
              "Chưa có mẫu văn bản phụ thuộc. Tạo mẫu phụ lục, biên bản hoặc đề nghị thanh toán ở trang Quản lý văn bản trước.",
            );
          // Same customer and the same Bên A / Bên B as the contract; the rest comes from the child template.
          // Only the fields the child template has: the server refuses any other key ("Trường nhập không thuộc mẫu").
          const party = Object.fromEntries(
            Object.entries({ ...DEFAULT_PROVIDER_FIELDS, ...contract.content.fields }).filter(
              ([key]) =>
                (key.startsWith("CUSTOMER_") || key.startsWith("PROVIDER_")) &&
                chosen.fields.some((f) => f.key === key),
            ),
          );
          setParent({ record: contract, relations: related, templateIds: allowed.map((t) => String(t.id)) });
          started = chosen;
          setContent({
            ...blankDraft(),
            templateId: String(chosen.id),
            templateSnapshot: chosen,
            terms: structuredClone(chosen.terms),
            name: chosen.name,
            customerId: contract.content.customerId,
            partyType: contract.content.partyType,
            customerBusinessId: contract.content.customerBusinessId,
            fields: party,
            parentValues: dependent.parentValues,
          });
        } else if (customerProfile) {
          const template = ts.find((candidate) => candidate.documentType === 1) ?? null;
          started = template;
          const customerFields = Object.fromEntries(
            Object.entries(customerProfile.customer.fields).filter(([key]) =>
              template?.fields.some((field) => field.key === key),
            ),
          );
          setContent({
            ...blankDraft(),
            templateId: template?.id ?? "",
            templateSnapshot: template,
            terms: structuredClone(template?.terms ?? []),
            customerId: customerProfile.customer.id,
            partyType: customerProfile.businessId ? "BUSINESS" : "PERSON",
            customerBusinessId: customerProfile.businessId,
            fields: { ...withTemplateDefaults(template), ...customerFields },
          });
        } else {
          if (!draft?.content) started = ts[0] ?? null;
          setContent(
            draft?.content
              ? {
                  ...draft.content,
                  fields: { ...withTemplateDefaults(draft.content.templateSnapshot), ...draft.content.fields },
                }
              : // Only the Bên B defaults the template has: the server refuses any other key ("Trường nhập không thuộc mẫu").
                {
                  ...blankDraft(),
                  templateId: ts[0]?.id ?? "",
                  templateSnapshot: ts[0] ?? null,
                  terms: structuredClone(ts[0]?.terms ?? []),
                  fields: withTemplateDefaults(ts[0]),
                },
          );
        }
        receipt.current = undefined;
        setCopiesEdit(null);
        setDirty(false);
        dirtyRef.current = false;
        // A new draft starts on a template nobody picked from the list: read its Word file as picking it would (the schedule in its text included).
        if (started?.wordStorageKey) void readWordDetails(started);
      })
      .catch((e) => {
        if (active) setError(e.message);
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [id, loadAttempt]);
  /** Re-opens this form as a document attached to the chosen contract: its customer and both parties come from the contract. */
  function attachTo(contractId: string, templateId: string) {
    if (!contractId || (dirty && !window.confirm("Lấy khách hàng từ hợp đồng sẽ bỏ nội dung đang soạn. Tiếp tục?")))
      return;
    dirtyRef.current = false;
    window.history.replaceState(
      null,
      "",
      `/workspace/contracts/drafts/new?parent=${encodeURIComponent(contractId)}&template=${encodeURIComponent(templateId)}`,
    );
    retryLoad((v) => v + 1);
  }
  useEffect(() => {
    let generation = 0;
    const unsubscribe = onNotificationRefresh(() => {
      if (!id || !record || busy || loading || dirtyRef.current) return;
      const request = ++generation;
      void internalApi<DraftRecord>(`/contract-drafts/${id}`)
        .then((latest) => {
          if (request !== generation || dirtyRef.current) return;
          setRecord(latest);
          if (latest.rowVersion !== record.rowVersion || latest.versionRowVersion !== record.versionRowVersion) {
            receipt.current = undefined;
            setContent(latest.content);
          }
        })
        .catch((e) => {
          if (request === generation) setError(e.message);
        });
    });
    return () => {
      generation++;
      unsubscribe();
    };
  }, [id, record, busy, loading]);
  useLeaveGuard(dirtyRef);
  const change = useCallback((update: (old: DraftContent) => DraftContent) => {
    if (receipt.current !== undefined) receipt.current = null;
    setContent((old) => {
      const next = update(old);
      return old.customerId !== next.customerId ||
        old.customerBusinessId !== next.customerBusinessId ||
        old.partyType !== next.partyType
        ? { ...next, numberingBusinessId: null }
        : next;
    });
    setDirty(true);
    dirtyRef.current = true;
    setSuccess("");
  }, []);
  const setField = (key: string, value: string) => change((c) => ({ ...c, fields: { ...c.fields, [key]: value } }));
  const sourceTemplate = content.templateSnapshot ?? templates.find((t) => t.id === content.templateId);
  const template = sourceTemplate && (!record?.locked ? completePartyFields(sourceTemplate) : sourceTemplate);
  const extraFields = (template?.fields ?? []).filter(
    (f) => !f.key.startsWith("CUSTOMER_") && !f.key.startsWith("PROVIDER_") && f.key !== "CONTRACT_LEGAL_BASES",
  );
  /** What this document type needs: its dates, whether it has prices and a payment schedule (Shared/document-rules). */
  const rule = ruleFor(template);
  // Documents that follow a contract (appendix, handover, acceptance, payment request) are made once it is signed.
  const signedContract =
    !!record && (record.status === 4 || record.status === 5) && (content.templateSnapshot?.documentType ?? 1) === 1;
  const canAttach = signedContract && (user.canWrite || user.canCheck);
  const { relations, parentPicker, pickingParent, parentDocId, parentMilestones } = useDraftRelations({
    id,
    content,
    record,
    parent,
    loading,
    needsParentMilestone: rule.parentMilestone,
  });
  const issues = sendIssues({ ...content, templateSnapshot: template ?? null });
  const customer = useDraftCustomer({ id, content, record, change, dirtyRef });
  const party = { content, change, setField };
  async function selectWordTemplate(t: TemplateDefinition) {
    receipt.current = undefined;
    const version = ++wordReadVersion.current;
    change((c) => ({
      ...c,
      ...(t.wordStorageKey
        ? {
            name: "",
            fields: Object.fromEntries(
              Object.entries(c.fields).filter(([key]) => c.customerId && key.startsWith("CUSTOMER_")),
            ),
            items: [],
            milestones: [],
            effectiveDate: null,
            expireDate: null,
          }
        : {
            fields: Object.fromEntries(Object.entries(c.fields).filter(([key]) => t.fields.some((f) => f.key === key))),
          }),
      templateId: String(t.id),
      templateSnapshot: t,
      terms: structuredClone(t.terms),
    }));
    setWordInfo("");
    if (t.wordStorageKey) await readWordDetails(t, version);
  }
  /** Fills what the template's Word file says (name, dates, Bên A/B, items, the payment schedule "Đợt 1: 50% …") into the empty parts of the draft. */
  async function readWordDetails(t: TemplateDefinition, version = ++wordReadVersion.current) {
    setWordInfo("Đang đọc thông tin từ bản Word đã lưu…");
    try {
      const details = await internalApi<{
        name: string;
        fields: Record<string, string>;
        effectiveDate: string | null;
        expireDate: string | null;
        totalAmount: number | null;
        items: DraftItem[];
        notes: string[];
        milestones?: DraftMilestone[];
        paymentMode?: "PERCENT" | "AMOUNT" | null;
      }>(`/contract-templates/${encodeURIComponent(String(t.id))}/word-details`);
      if (version !== wordReadVersion.current) return;
      // The instalments the text writes out ("Đợt 1: 40% …") become the schedule, unless one was typed already.
      const schedule = details.milestones?.length && details.paymentMode ? details.milestones : [];
      change((c) =>
        String(c.templateId) !== String(t.id)
          ? c
          : {
              ...c,
              name: c.name.trim() ? c.name : details.name,
              effectiveDate: c.effectiveDate || details.effectiveDate,
              expireDate: c.expireDate || details.expireDate,
              fields: {
                ...c.fields,
                ...Object.fromEntries(
                  Object.entries(details.fields).filter(
                    ([key]) =>
                      !(c.customerId && key.startsWith("CUSTOMER_")) &&
                      !c.fields[key]?.trim() &&
                      t.fields.some((f) => f.key === key),
                  ),
                ),
              },
              items: c.items.length ? c.items : details.items,
              ...(schedule.length && !c.milestones?.length
                ? {
                    paymentMode: details.paymentMode!,
                    milestones: schedule.map((m) => ({ ...m, key: crypto.randomUUID() })),
                  }
                : {}),
            },
      );
      const scheduleInfo = schedule.length
        ? `Đã nhận diện ${schedule.length} đợt thanh toán từ văn bản (${schedule.map((m) => (details.paymentMode === "PERCENT" ? `${m.percent}%` : money(m.amount))).join(" + ")}), kiểm tra lại ở phần Lịch thanh toán. `
        : "";
      setWordInfo(
        `Đã điền thông tin nhận diện từ Word. ${details.totalAmount != null ? `Tổng tiền ghi trong tài liệu: ${money(details.totalAmount)}. ` : ""}${scheduleInfo}Hãy đối chiếu và chọn khách nhận hợp đồng. ${details.notes.join(" ")}`,
      );
    } catch (e) {
      if (version === wordReadVersion.current) setWordInfo("Chưa đọc được thông tin tự động: " + (e as Error).message);
    }
  }
  async function save() {
    if (!form.current?.reportValidity()) return;
    if (!content.customerId) {
      setError("Tìm và chọn khách hàng trước khi lưu nháp.");
      focusIssue("partyType");
      return;
    }
    setBusy(true);
    setError("");
    setSuccess("");
    setConflict(false);
    try {
      // The Word as edited now, with the form's values filled in, is what gets saved; its items go with it (the token covers them).
      const word = await prepareWord.current?.();
      if (!word && receipt.current === null) throw new Error("Văn bản Word chưa mở xong. Thử lại sau giây lát.");
      const latest = word
        ? {
            ...content,
            wordItemsTable: !!word.items,
            items: word.items ?? [],
            vatPercent: word.items ? word.vatPercent : content.vatPercent,
          }
        : content;
      const payload = {
        content: contentForServer(latest),
        wordPreviewToken: word?.token ?? receipt.current,
        renewalSourceId: renewal?.id,
        rowVersion: record?.rowVersion,
        versionRowVersion: record?.versionRowVersion,
        parentDocumentId: id ? null : (parent?.record.id ?? null),
        printedCopies: copies.printed,
        expectedReturnCopies: copies.expected,
      };
      const saved = await internalApi<DraftRecord>(
        id ? `/contract-drafts/${id}` : "/contract-drafts",
        id ? "PUT" : "POST",
        payload,
      );
      receipt.current = undefined;
      customer.markRefilled(saved);
      setRecord(saved);
      setCopiesEdit(null);
      setContent({ ...saved.content, fields: { ...DEFAULT_PROVIDER_FIELDS, ...saved.content.fields } });
      setDirty(false);
      dirtyRef.current = false;
      setSuccess(
        "Đã lưu bản nháp thành công." +
          (word?.unfilled.length
            ? ` Văn bản Word không còn dòng để điền: ${word.unfilled.join(", ")}. Hãy tự thêm vào Word nếu cần.`
            : ""),
      );
      if (!id) router.replace(`/workspace/contracts/drafts/${saved.id}`);
    } catch (e) {
      setError((e as Error).message);
      if (e instanceof InternalApiError && e.issues.length) focusIssue(e.issues[0].path);
      setConflict(e instanceof InternalApiError && e.status === 409);
    } finally {
      setBusy(false);
    }
  }
  async function reload() {
    if (dirty && !window.confirm("Tải lại sẽ bỏ nội dung chưa lưu của bạn. Tiếp tục?")) return;
    retryLoad((v) => v + 1);
    setConflict(false);
  }
  /** The Sếp drafts only renewals: one they are making now, or one they made. */
  const directorDraft =
    user.canApprove &&
    !user.canCheck &&
    (record ? record.content.directorOrigin === true && String(record.employeeId) === String(user.id) : !!renewal);
  const readOnly = (!user.canWrite && !user.canCheck && !directorDraft) || (!!record && !record.canEdit);
  if (loading) return <div className={s.empty}>Đang chuẩn bị không gian soạn thảo…</div>;
  if (!template || (id && !record))
    return (
      <div className={s.empty}>
        <p role="alert">{error || "Chưa có mẫu hợp đồng hoạt động. Liên hệ quản trị để khởi tạo mẫu."}</p>
        <button className={ui.secondaryButton} onClick={() => retryLoad((v) => v + 1)}>
          Thử lại
        </button>
        <Link href="/workspace/contracts/drafts">Về danh sách nháp</Link>
      </div>
    );
  const canEditTerms =
    user.canCheck || directorDraft || (user.canWrite && (!record || String(record.employeeId) === String(user.id)));
  const inlineWord = !!template.wordStorageKey && canEditTerms && !readOnly;
  const download = <WordDraftPreview downloadOnly content={content} draftId={record?.id} dirty={dirty} />;
  const wordContent = (
    <TemplateUpload
      key={String(template.id) + ":" + template.wordStorageKey}
      draft={record ?? undefined}
      onImported={() => {}}
      inline={{
        download: inlineWord ? download : undefined,
        readOnly: !inlineWord,
        content,
        saved: record?.content,
        templateId: String(template.id),
        renewalId: renewal?.id,
        receipt,
        prepareSave: prepareWord,
        saving: busy,
        changed: () => {
          setDirty(true);
          dirtyRef.current = true;
          setSuccess("");
        },
        onItems: (value) => {
          if (readOnly) return;
          // No items table in the Word: no items, and none required (the server decides the same when it opens the Word).
          if (!value) {
            if (content.wordItemsTable !== false || content.items.length)
              change((c) => ({ ...c, wordItemsTable: false, items: [] }));
            return;
          }
          if (
            content.wordItemsTable === true &&
            JSON.stringify(value.items) === JSON.stringify(content.items) &&
            value.vatPercent === content.vatPercent
          )
            return;
          change((c) => ({ ...c, wordItemsTable: true, items: value.items, vatPercent: value.vatPercent }));
        },
      }}
    />
  );
  const editor = (
    <div className={s.formPane}>
      <form
        ref={form}
        onSubmit={(e) => {
          e.preventDefault();
          void save();
        }}
      >
        <fieldset disabled={busy || readOnly} style={{ border: 0, padding: 0, minWidth: 0 }}>
          <GeneralSection
            id={id}
            content={content}
            change={change}
            record={record}
            renewal={renewal}
            parent={parent}
            relations={relations}
            template={template}
            templates={templates}
            onTemplateAdded={(t) => setTemplates((old) => [t, ...old])}
            selectWordTemplate={selectWordTemplate}
            typeFilter={typeFilter}
            setTypeFilter={setTypeFilter}
            pickingParent={pickingParent}
            parentPicker={parentPicker}
            attachTo={attachTo}
            canManageTemplates={user.canManageTemplates}
            wordInfo={wordInfo}
            copies={copies}
            editCopies={editCopies}
            rule={rule}
            parentMilestones={parentMilestones}
            dirty={dirty}
            busy={busy}
            readOnly={readOnly}
          />
          {content.parentValues && Object.keys(content.parentValues).length > 0 && (
            <ParentContractSection values={content.parentValues} parentDocId={parentDocId} />
          )}
          {/* Not disabled when only read: a signed contract is read-only, and that is when its documents are made. */}
        </fieldset>
        <fieldset disabled={busy} style={{ border: 0, padding: 0, minWidth: 0 }}>
          {relations && (
            <AttachedDocumentsSection
              record={record}
              contractName={content.name}
              relations={relations}
              canAttach={canAttach}
              signedContract={signedContract}
            />
          )}
        </fieldset>
        <fieldset disabled={busy || readOnly} style={{ border: 0, padding: 0, minWidth: 0 }}>
          <CustomerSection
            id={id}
            {...party}
            customer={customer}
            record={record}
            renewal={renewal}
            attached={!!parent}
          />
          <CustomerPartySection id={id} {...party} customer={customer} template={template} />
          <ProviderSection {...party} template={template} />
          {/* Not disabled when only read: the Word can still be opened full screen. Its own fields are read-only by themselves. */}
        </fieldset>
        <fieldset disabled={busy} style={{ border: 0, padding: 0, minWidth: 0 }}>
          <TermsSection
            {...party}
            template={template}
            record={record}
            inlineWord={inlineWord}
            wordContent={wordContent}
            download={download}
            readOnly={readOnly}
            canEditTerms={canEditTerms}
          />
        </fieldset>
        <fieldset disabled={busy || readOnly} style={{ border: 0, padding: 0, minWidth: 0 }}>
          {rule.milestones && <PaymentEditor content={content} change={change} />}
          {extraFields.length > 0 && (
            <ExtraFieldsSection
              fields={extraFields}
              content={content}
              setField={setField}
              disabled={busy || readOnly}
            />
          )}
          <section className={ui.notice}>
            <strong>Nháp có thể lưu khi chưa hoàn thiện</strong>
            {issues.length > 0 && (
              <ul>
                {issues.map((issue, i) => (
                  <li key={i}>
                    <button type="button" className={ui.secondaryButton} onClick={() => focusIssue(issue.path)}>
                      {issue.message}
                    </button>
                  </li>
                ))}
              </ul>
            )}
            <p className={s.muted} style={{ marginTop: 6 }}>
              {issues.length
                ? `Cần bổ sung: ${issues.map((i) => i.message).join(", ")}.`
                : "Đã đủ các trường thông tin của mẫu. Hợp đồng vẫn là bản nháp, chưa được duyệt hoặc ký."}
            </p>
          </section>
        </fieldset>
      </form>
    </div>
  );
  return (
    <>
      <div className={s.editorHeader}>
        <Link href="/workspace/contracts/drafts" className={s.iconButton} aria-label="Về danh sách">
          <ArrowLeft size={20} />
        </Link>
        <div>
          <h1>
            {readOnly
              ? `Xem ${documentTypeLabel(template.documentType).toLowerCase()}`
              : id
                ? `Chỉnh sửa ${documentTypeLabel(template.documentType).toLowerCase()}`
                : parent
                  ? "Tạo văn bản đi kèm"
                  : "Tạo hợp đồng"}
          </h1>
          {record && <p className={s.muted}>{`${record.employeeName} · Cập nhật ${dateTime(record.updatedAt)}`}</p>}
        </div>
        <div className={s.actions}>
          <span className={`${s.badge} ${dirty ? s.warning : ""}`}>
            {dirty ? "Chưa lưu thay đổi" : record ? "Đã lưu" : "Nháp mới"}
          </span>
          {!readOnly && (
            <button disabled={busy || customer.customerBusy} className={ui.primaryButton} onClick={save}>
              <Save size={17} />
              {busy ? "Đang lưu…" : "Lưu nháp"}
            </button>
          )}
        </div>
      </div>
      {(error || success) && (
        <div className={s.messages}>
          {error && (
            <div role="alert" className={ui.error}>
              {error}
              {conflict && (
                <button className={ui.secondaryButton} style={{ marginLeft: 12 }} onClick={reload}>
                  Tải lại bản mới
                </button>
              )}
            </div>
          )}
          {success && (
            <div role="status" className={ui.notice}>
              {success}
            </div>
          )}
        </div>
      )}
      <div className={s.messages}>
        {record ? (
          <ReviewPanel
            record={record}
            dirty={dirty}
            onChanged={() => retryLoad((v) => v + 1)}
            beforeReview={
              !record.content.officeOrigin &&
              !record.content.directorOrigin && (
                <ApprovalPanel record={record} dirty={dirty} onChanged={() => retryLoad((v) => v + 1)} />
              )
            }
          />
        ) : (
          <SigningWorkflowGuide
            direct={directorDraft || (user.canCheck && !user.canWrite)}
            director={directorDraft}
            business={content.partyType === "BUSINESS"}
          />
        )}
      </div>
      {/* One page to write or read a contract, no preview pane. */}
      <div className={s.editorBody} style={{ display: "block", height: "auto" }}>
        {editor}
      </div>
    </>
  );
}
