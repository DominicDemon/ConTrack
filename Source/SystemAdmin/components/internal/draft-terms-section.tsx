import type { ReactNode } from "react";
import { ArrowDown, ArrowUp, ListChecks, Trash2 } from "lucide-react";
import type { DraftContent, DraftRecord, TemplateDefinition } from "@/services/internal-api";
import { isGroupedWordSection, wordDisplaySections } from "../../../Shared/word-display-sections";
import { Field, type ChangeDraft } from "./draft-fields";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import { keepInView } from "./word-clause-form";
import WordReadView from "./word-read-view";
import s from "./workspace.module.css";

/** Nội dung hợp đồng: the Word file of a Word template, otherwise the clauses typed one by one. */
export function TermsSection({
  content,
  change,
  setField,
  template,
  record,
  inlineWord,
  wordContent,
  download,
  readOnly,
  canEditTerms,
}: {
  content: DraftContent;
  change: ChangeDraft;
  setField: (key: string, value: string) => void;
  template: TemplateDefinition;
  record: DraftRecord | null;
  /** The Word file is edited right here; otherwise it is only shown. */
  inlineWord: boolean;
  wordContent: ReactNode;
  download: ReactNode;
  readOnly: boolean;
  canEditTerms: boolean;
}) {
  const showWordSections = !!template.wordStorageKey || content.terms.some(isGroupedWordSection);
  function moveTerm(index: number, offset: number) {
    keepInView(
      `contract-term-${content.terms[index].key}`,
      offset < 0 ? `Đưa điều ${index + offset + 1} lên` : `Đưa điều ${index + offset + 1} xuống`,
    );
    change((c) => {
      const terms = [...c.terms];
      [terms[index], terms[index + offset]] = [terms[index + offset], terms[index]];
      return { ...c, terms };
    });
  }
  return (
    <section id="contract-terms" tabIndex={-1} className={s.section}>
      <h2>
        <ListChecks />
        {showWordSections ? "Nội dung hợp đồng" : "Điều khoản hợp đồng"}
      </h2>
      {/* The items table sits in the contract's content: the Word table itself when the Word file has one, otherwise this table. */}
      {/* Items and prices are only the price table written in the Word text; there is no separate items table to fill. */}
      {template.wordStorageKey &&
        (record && !inlineWord ? (
          <WordReadView record={record} download={download}>
            {wordContent}
          </WordReadView>
        ) : (
          wordContent
        ))}
      <fieldset
        hidden={!!template.wordStorageKey}
        disabled={readOnly || !canEditTerms || showWordSections}
        style={{ border: 0, padding: 0 }}
      >
        {!template.isImported && (
          <Field label="Căn cứ hợp đồng">
            <textarea
              className={`${ui.field} ${s.termContent}`}
              maxLength={4000}
              value={content.fields.CONTRACT_LEGAL_BASES ?? ""}
              onChange={(e) => setField("CONTRACT_LEGAL_BASES", e.target.value)}
            />
          </Field>
        )}
        <div style={{ marginTop: 18 }}>
          {showWordSections
            ? wordDisplaySections(content.terms).map((section) => (
                <div className={s.lineItem} id={`contract-term-${section.key}`} tabIndex={-1} key={section.key}>
                  <h3>{section.title}</h3>
                  {section.content && (
                    <p style={{ whiteSpace: "pre-wrap", overflowWrap: "anywhere" }}>{section.content}</p>
                  )}
                </div>
              ))
            : content.terms.map((term, index) => (
                <div className={s.lineItem} id={`contract-term-${term.key}`} tabIndex={-1} key={term.key}>
                  <header>
                    <strong style={{ fontSize: 13 }}>
                      Điều {index + 1}
                      {!term.editable ? " · Cố định theo mẫu" : ""}
                    </strong>
                    <div>
                      <button
                        type="button"
                        className={s.iconButton}
                        disabled={!!content.templateSnapshot?.wordStorageKey || index === 0}
                        aria-label={`Đưa điều ${index + 1} lên`}
                        onClick={() => moveTerm(index, -1)}
                      >
                        <ArrowUp size={15} />
                      </button>
                      <button
                        type="button"
                        className={s.iconButton}
                        disabled={!!content.templateSnapshot?.wordStorageKey || index === content.terms.length - 1}
                        aria-label={`Đưa điều ${index + 1} xuống`}
                        onClick={() => moveTerm(index, 1)}
                      >
                        <ArrowDown size={15} />
                      </button>
                      <button
                        type="button"
                        className={s.iconButton}
                        disabled={!canEditTerms}
                        aria-label={`Xóa điều ${index + 1}`}
                        onClick={() => change((c) => ({ ...c, terms: c.terms.filter((t) => t.key !== term.key) }))}
                      >
                        <Trash2 size={15} />
                      </button>
                    </div>
                  </header>
                  <Field label="Tiêu đề điều khoản" required>
                    <input
                      required
                      disabled={!canEditTerms}
                      maxLength={500}
                      className={ui.field}
                      value={term.title}
                      onChange={(e) =>
                        change((c) => ({
                          ...c,
                          terms: c.terms.map((t) => (t.key === term.key ? { ...t, title: e.target.value } : t)),
                        }))
                      }
                    />
                  </Field>
                  <Field label="Nội dung">
                    <textarea
                      disabled={!canEditTerms}
                      maxLength={20000}
                      className={`${ui.field} ${s.termContent}`}
                      placeholder="Nhập nội dung điều khoản…"
                      value={term.content}
                      onChange={(e) =>
                        change((c) => ({
                          ...c,
                          terms: c.terms.map((t) => (t.key === term.key ? { ...t, content: e.target.value } : t)),
                        }))
                      }
                    />
                  </Field>
                </div>
              ))}
        </div>
        {!showWordSections && (
          <select
            aria-label="Thêm mục"
            className={ui.field}
            value=""
            onChange={(e) => {
              const title = e.target.value;
              if (title)
                change((c) => ({
                  ...c,
                  terms: [...c.terms, { key: crypto.randomUUID(), title, content: "", editable: true }],
                }));
            }}
          >
            <option value="">Thêm mục</option>
            <option>Điều khoản bổ sung</option>
            <option>Định nghĩa</option>
            <option>Phụ lục</option>
          </select>
        )}
      </fieldset>
    </section>
  );
}
