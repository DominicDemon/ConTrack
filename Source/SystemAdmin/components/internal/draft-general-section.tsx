import Link from "next/link";
import { FileText } from "lucide-react";
import {
  money,
  type DraftContent,
  type DraftMilestone,
  type DraftRecord,
  type DraftRelations,
  type DraftSummary,
  type TemplateDefinition,
} from "@/services/internal-api";
import { DateInput } from "@/components/ui/custom/date-input";
import { typeOptions, useDocumentCategories } from "@/components/internal/use-document-categories";
import type { ruleFor } from "../../../Shared/document-rules";
import { Field, type ChangeDraft, type ParentContract } from "./draft-fields";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import { NumberInput } from "./number-input";
import NumberRule from "./number-rule";
import TemplateUpload from "./template-upload";
import s from "./workspace.module.css";

/** A payment request prints the instalment it asks for; the server sets the same values when it saves. */
function withMilestone(values: Record<string, string> | null | undefined, m: DraftMilestone | undefined) {
  const next = { ...(values ?? {}) };
  delete next.MILESTONE_TITLE;
  delete next.MILESTONE_PERCENT;
  if (m) {
    next.MILESTONE_TITLE = m.title;
    if (m.percent > 0) next.MILESTONE_PERCENT = `${m.percent.toLocaleString("vi-VN", { maximumFractionDigits: 2 })}%`;
  }
  return next;
}

/** Thông tin hợp đồng: type and template, the contract it belongs to, name, number, copies and dates. */
export function GeneralSection({
  id,
  content,
  change,
  record,
  renewal,
  parent,
  relations,
  template,
  templates,
  onTemplateAdded,
  selectWordTemplate,
  typeFilter,
  setTypeFilter,
  pickingParent,
  parentPicker,
  attachTo,
  canManageTemplates,
  wordInfo,
  copies,
  editCopies,
  rule,
  parentMilestones,
  dirty,
  busy,
  readOnly,
}: {
  id?: string;
  content: DraftContent;
  change: ChangeDraft;
  record: DraftRecord | null;
  renewal: DraftRecord | null;
  parent: ParentContract | null;
  relations: DraftRelations | null;
  template: TemplateDefinition;
  templates: TemplateDefinition[];
  onTemplateAdded: (template: TemplateDefinition) => void;
  selectWordTemplate: (template: TemplateDefinition) => Promise<void>;
  typeFilter: string;
  setTypeFilter: (type: string) => void;
  /** A new document that is not a contract yet has to choose the signed contract it belongs to. */
  pickingParent: boolean;
  parentPicker: {
    contracts: DraftSummary[] | null;
    error: string;
    search: string;
    setSearch: (text: string) => void;
  };
  attachTo: (contractId: string, templateId: string) => void;
  canManageTemplates: boolean;
  wordInfo: string;
  copies: { printed?: number | null; expected?: number | null };
  editCopies: (printed: number, expected: number) => void;
  rule: ReturnType<typeof ruleFor>;
  parentMilestones: DraftMilestone[] | null;
  dirty: boolean;
  busy: boolean;
  readOnly: boolean;
}) {
  const categories = useDocumentCategories();
  const bilingual = content.languageMode === "VI_EN";
  return (
    <section id="contract-info" tabIndex={-1} className={s.section}>
      <h2>
        <FileText />
        Thông tin hợp đồng
      </h2>
      <div className={s.fields}>
        {record?.renewalSourceId && (
          <p>
            Gia hạn từ{" "}
            <Link href={`/workspace/contracts/drafts/${record.renewalSourceId}`}>{record.renewalSourceCode}</Link>
          </p>
        )}
        {renewal && (
          <div className={ui.notice}>
            Gia hạn từ <Link href={`/workspace/contracts/drafts/${renewal.id}`}>{renewal.code}</Link>
          </div>
        )}
        <div className={s.columns}>
          <Field label="Loại văn bản">
            <select
              className={ui.field}
              value={id || parent ? String(template.documentType ?? 1) : typeFilter}
              disabled={!!id || !!parent || !!renewal}
              onChange={(e) => {
                const next = e.target.value;
                setTypeFilter(next);
                const first = templates.find((t) => !next || (t.documentType ?? 1) === Number(next));
                if (!first || (next && (template.documentType ?? 1) === Number(next))) return;
                if (
                  dirty &&
                  !window.confirm("Đổi loại văn bản sẽ chọn mẫu khác và thay nội dung theo mẫu đó. Tiếp tục?")
                )
                  return;
                void selectWordTemplate(first);
              }}
            >
              {!id && !parent && <option value="">Tất cả loại văn bản</option>}
              {typeOptions(categories, template.documentType ?? 1).map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </select>
          </Field>
          <Field label="Mẫu văn bản" required>
            <select
              required
              className={ui.field}
              value={content.templateId}
              disabled={!!id || !!renewal}
              onChange={(e) => {
                const t = templates.find((t) => String(t.id) === e.target.value)!;
                if (dirty && !window.confirm("Đổi mẫu sẽ thay nội dung theo mẫu mới. Tiếp tục?")) return;
                void selectWordTemplate(t);
              }}
            >
              {templates
                .filter((t) =>
                  parent
                    ? parent.templateIds.includes(String(t.id))
                    : !typeFilter || (t.documentType ?? 1) === Number(typeFilter),
                )
                .map((t) => (
                  <option value={t.id} key={t.id}>
                    {t.name}
                  </option>
                ))}
              {!templates.some((t) => t.id === template.id) && <option value={template.id}>{template.name}</option>}
            </select>
          </Field>
        </div>
        {parent && (
          <Field label="Thuộc hợp đồng">
            <p>
              <Link href={`/workspace/contracts/drafts/${parent.record.id}`}>
                {parent.record.code} · {parent.record.content.name}
              </Link>
            </p>
            <span className={s.muted} style={{ fontWeight: 400 }}>
              Cùng khách hàng và thông tin hai bên với hợp đồng này.
            </span>
          </Field>
        )}
        {pickingParent &&
          (() => {
            const parentTemplateId = template.parentTemplateId ? String(template.parentTemplateId) : "";
            // Contracts made from this template's own contract template come first.
            const own = (c: DraftSummary) => (String(c.templateId) === parentTemplateId ? 0 : 1);
            const { contracts, error, search, setSearch } = parentPicker;
            const options = [...(contracts ?? [])].sort((a, b) => own(a) - own(b));
            return (
              <Field label="Thuộc hợp đồng">
                <input
                  type="search"
                  aria-label="Tìm hợp đồng đã ký"
                  className={ui.field}
                  placeholder="Tìm mã, tên hợp đồng hoặc khách hàng…"
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
                <select
                  aria-label="Hợp đồng đã ký"
                  className={ui.field}
                  value=""
                  disabled={!contracts || options.length === 0}
                  onChange={(e) => attachTo(e.target.value, String(template.id))}
                >
                  <option value="">
                    {error
                      ? "Không tải được danh sách hợp đồng"
                      : !contracts
                        ? "Đang tải hợp đồng…"
                        : options.length
                          ? "Chọn hợp đồng để lấy khách hàng…"
                          : search
                            ? "Không tìm thấy hợp đồng đã ký phù hợp"
                            : "Chưa có hợp đồng đã ký"}
                  </option>
                  {options.map((c) => (
                    <option key={c.id} value={c.id}>
                      {c.code} · {c.name} · {c.customerName}
                    </option>
                  ))}
                </select>
                {error && (
                  <span role="alert" className="text-sm font-normal text-destructive">
                    {error}
                  </span>
                )}
                <span className={s.muted} style={{ fontWeight: 400 }}>
                  Chọn hợp đồng đã ký để lấy khách hàng và thông tin hai bên, khỏi phải nhập lại.
                </span>
              </Field>
            );
          })()}
        {relations?.parent && (
          <Field label="Thuộc hợp đồng">
            <p>
              <Link href={`/workspace/contracts/drafts/${relations.parent.id}`}>
                {relations.parent.code} · {relations.parent.name}
              </Link>
            </p>
          </Field>
        )}
        {!id && !parent && canManageTemplates && (
          <TemplateUpload
            disabled={busy}
            onImported={(t) => {
              onTemplateAdded(t);
              if (!dirty || window.confirm("Dùng mẫu vừa tải và bỏ thay đổi đang soạn?")) void selectWordTemplate(t);
            }}
          />
        )}
        {wordInfo && (
          <p role="status" className={s.muted}>
            {wordInfo}
          </p>
        )}
        <p className={s.muted}>
          {template.manualWordContent
            ? "Đối chiếu thông tin đã điền từ Word. Bạn có thể sửa văn bản, bảng và ảnh trong phần Nội dung hợp đồng."
            : template.isImported
              ? "Mẫu tải lên chưa được phê duyệt. Sửa nội dung file tại phần Nội dung hợp đồng; thông tin khách hàng không tự thay vào văn bản."
              : "Mẫu minh họa, chưa được công ty phê duyệt. Nội dung trống cần được người soạn bổ sung."}
        </p>
        <div className={s.columns}>
          <Field label="Ngôn ngữ hợp đồng">
            <select
              className={ui.field}
              value={bilingual ? "VI_EN" : "VI"}
              disabled={!!template.wordStorageKey}
              title={template.wordStorageKey ? "Mẫu Word giữ nguyên nội dung của file" : undefined}
              onChange={(e) => {
                const mode = e.target.value === "VI_EN" ? "VI_EN" : null;
                change((c) => ({ ...c, languageMode: mode }));
              }}
            >
              <option value="VI">Tiếng Việt</option>
              <option value="VI_EN">Song ngữ Anh – Việt (tiếng Anh trước, tiếng Việt in nghiêng)</option>
            </select>
          </Field>
          <Field label="Phương thức thanh toán">
            <select
              className={ui.field}
              value={content.paymentMethod ?? ""}
              onChange={(e) =>
                change((c) => ({ ...c, paymentMethod: (e.target.value || null) as DraftContent["paymentMethod"] }))
              }
            >
              <option value="">Chọn phương thức</option>
              <option value="BANK_TRANSFER">Chuyển khoản</option>
              <option value="CASH">Tiền mặt</option>
              <option value="CASH_OR_TRANSFER">Tiền mặt hoặc chuyển khoản</option>
            </select>
          </Field>
        </div>
        <Field label="Tên hợp đồng" required>
          <input
            required
            maxLength={1000}
            className={ui.field}
            placeholder="Tên hợp đồng"
            value={content.name}
            onChange={(e) => change((c) => ({ ...c, name: e.target.value }))}
          />
        </Field>
        {/* A div, not Field's label: the rule below has its own button and inputs. */}
        <div className={s.label}>
          <span>Số hợp đồng</span>
          <p>{content.contractNumber || record?.code || "Cấp khi lưu hợp đồng mới"}</p>
          {template.wordStorageKey && (
            <span className={s.muted} style={{ fontWeight: 400 }}>
              Hệ thống tự sinh và tự điền vào dòng “Số: …” đầu văn bản; không cần nhập tay.
            </span>
          )}
          {/* Every contract takes the company's number (Bên B); numbering by Bên A's rule is no longer offered. */}
          {!id && <NumberRule owner="0" compact />}
        </div>
        {content.partyType === "BUSINESS" && (
          <div className={s.columns}>
            <Field label="Số bản in giấy">
              <NumberInput
                className={ui.field}
                min={1}
                value={copies.printed}
                onValueChange={(n) => editCopies(n ?? 1, copies.expected ?? 1)}
              />
            </Field>
            <Field label="Số bản khách gửi lại">
              <NumberInput
                className={ui.field}
                min={0}
                max={copies.printed ?? undefined}
                disabled={copies.printed == null}
                value={copies.expected}
                onValueChange={(n) => editCopies(copies.printed ?? 1, n ?? 0)}
              />
            </Field>
          </div>
        )}
        {bilingual && (
          <Field label="Tên hợp đồng tiếng Anh" required>
            <input
              maxLength={1000}
              className={ui.field}
              lang="en"
              placeholder="Tên hợp đồng tiếng Anh"
              value={content.nameEn ?? ""}
              onChange={(e) => {
                const value = e.target.value;
                change((c) => ({ ...c, nameEn: value }));
              }}
            />
          </Field>
        )}
        <div className={s.columns}>
          <Field label={rule.effectiveLabel} required={rule.effectiveRequired}>
            <DateInput
              aria-label={rule.effectiveLabel}
              className={ui.field}
              value={content.effectiveDate ?? ""}
              disabled={busy || readOnly}
              onChange={(v) => change((c) => ({ ...c, effectiveDate: v || null }))}
            />
          </Field>
          {rule.expireShown && (
            <Field label={rule.expireLabel} required={rule.expireRequired}>
              <DateInput
                required={rule.expireRequired}
                aria-label={rule.expireLabel}
                className={ui.field}
                min={content.effectiveDate ?? undefined}
                value={content.expireDate ?? ""}
                disabled={busy || readOnly}
                onChange={(v) => change((c) => ({ ...c, expireDate: v || null }))}
              />
            </Field>
          )}
        </div>
        {rule.parentMilestone && parentMilestones && parentMilestones.length > 0 && (
          <Field label="Đợt thanh toán của hợp đồng" required>
            <select
              id="parentMilestoneKey"
              className={ui.field}
              value={content.parentMilestoneKey ?? ""}
              onChange={(e) => {
                const m = parentMilestones.find((x) => x.key === e.target.value);
                change((c) => ({
                  ...c,
                  parentMilestoneKey: m?.key ?? null,
                  parentValues: withMilestone(c.parentValues, m),
                  items:
                    m && !c.items.length
                      ? [
                          {
                            productId: null,
                            name: `Thanh toán ${m.title}`,
                            quantity: 1,
                            unitPrice: m.amount,
                            discountPercent: 0,
                            discountAmount: 0,
                          },
                        ]
                      : c.items,
                }));
              }}
            >
              <option value="">Chọn đợt cần thanh toán…</option>
              {parentMilestones.map((m) => (
                <option key={m.key} value={m.key}>
                  {m.title} — {money(m.amount)} ₫
                </option>
              ))}
            </select>
          </Field>
        )}
      </div>
    </section>
  );
}

/** Thông tin bổ sung theo mẫu: the fields only this template has. */
export function ExtraFieldsSection({
  fields,
  content,
  setField,
  disabled,
}: {
  fields: TemplateDefinition["fields"];
  content: DraftContent;
  setField: (key: string, value: string) => void;
  disabled: boolean;
}) {
  return (
    <section className={s.section}>
      <h2>Thông tin bổ sung theo mẫu</h2>
      <div className={s.fieldsPair}>
        {fields.map((f) => (
          <Field key={f.key} label={f.label} required={f.required}>
            {f.dataType === "SELECT" ? (
              <select
                className={ui.field}
                value={content.fields[f.key] ?? ""}
                onChange={(e) => setField(f.key, e.target.value)}
              >
                <option value="">Chọn giá trị</option>
                {f.options?.map((o) => (
                  <option key={o}>{o}</option>
                ))}
              </select>
            ) : f.dataType === "DATE" ? (
              <DateInput
                className={ui.field}
                min={f.min ? String(f.min) : undefined}
                max={f.max ? String(f.max) : undefined}
                disabled={disabled}
                value={content.fields[f.key] ?? ""}
                onChange={(v) => setField(f.key, v)}
              />
            ) : (
              <input
                className={ui.field}
                type={f.dataType === "NUMBER" ? "number" : "text"}
                step="any"
                min={f.min ?? undefined}
                max={f.max ?? undefined}
                value={content.fields[f.key] ?? ""}
                onChange={(e) => setField(f.key, e.target.value)}
              />
            )}
          </Field>
        ))}
      </div>
    </section>
  );
}
