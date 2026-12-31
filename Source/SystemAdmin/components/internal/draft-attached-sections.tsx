import Link from "next/link";
import { Files, Plus } from "lucide-react";
import { documentStatusLabel, documentTypeLabel, type DraftRecord, type DraftRelations } from "@/services/internal-api";
import { DependentDocumentButton } from "./dependent-document-dialog";
import { Field } from "./draft-fields";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "./workspace.module.css";

/** The contract's values a dependent document prints, as the server copied them (DependentDocuments.Keys). */
const PARENT_LABELS: [string, string][] = [
  ["PARENT_CONTRACT_NUMBER", "Số hợp đồng"],
  ["PARENT_CONTRACT_NAME", "Tên hợp đồng"],
  ["PARENT_SIGN_DATE", "Ngày ký"],
  ["PARENT_TOTAL_AMOUNT", "Giá trị hợp đồng (VND)"],
  ["PARENT_TOTAL_AMOUNT_WORDS", "Giá trị bằng chữ"],
  ["MILESTONE_TITLE", "Đợt thanh toán"],
  ["MILESTONE_PERCENT", "Tỷ lệ đợt"],
];

/** Hợp đồng chính: what a dependent document prints from its signed contract; read only. */
export function ParentContractSection({
  values,
  parentDocId,
}: {
  values: Record<string, string>;
  parentDocId: string | null;
}) {
  return (
    <section id="parent-contract" tabIndex={-1} className={s.section}>
      <h2>
        <Files />
        Hợp đồng chính
      </h2>
      <p className={s.muted} style={{ marginBottom: 12 }}>
        Lấy từ hợp đồng đã ký, không sửa ở đây. Văn bản in các giá trị này ở chỗ mẫu có trường {"{{PARENT_…}}"}; kiểm
        tra lại trong văn bản Word.
        {parentDocId && (
          <>
            {" "}
            <Link href={`/workspace/contracts/drafts/${parentDocId}`}>Mở hợp đồng chính</Link>
          </>
        )}
      </p>
      <div className={s.fieldsPair}>
        {PARENT_LABELS.filter(([key]) => values[key]).map(([key, label]) => (
          <Field key={key} label={label}>
            <input className={ui.field} value={values[key] ?? ""} readOnly />
          </Field>
        ))}
        {values.PARENT_ITEM_LIST && (
          <Field label="Hạng mục của hợp đồng">
            <textarea className={ui.field} rows={3} value={values.PARENT_ITEM_LIST} readOnly />
          </Field>
        )}
      </div>
    </section>
  );
}

/** Văn bản đi kèm: the child templates of a contract and the documents made from them. */
export function AttachedDocumentsSection({
  record,
  contractName,
  relations,
  canAttach,
  signedContract,
}: {
  record: DraftRecord | null;
  contractName: string;
  relations: DraftRelations;
  canAttach: boolean;
  signedContract: boolean;
}) {
  if (!relations.childTemplates.length && !relations.children.length && !canAttach) return null;
  return (
    <section id="attached-documents" tabIndex={-1} className={s.section}>
      <div
        style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: 12, flexWrap: "wrap" }}
      >
        <h2>
          <Files />
          Văn bản đi kèm
        </h2>
        {canAttach && record && <DependentDocumentButton contractId={record.id} contractName={contractName} />}
      </div>
      {!signedContract && relations.childTemplates.length > 0 && (
        <p className={s.muted} style={{ marginBottom: 12 }}>
          Tạo văn bản đi kèm sau khi hợp đồng được ký.
        </p>
      )}
      {(relations.childTemplates.length > 0 || relations.children.length > 0) && (
        <div className={s.tableWrap}>
          <table className={s.table}>
            <thead>
              <tr>
                <th>Mẫu con</th>
                <th>Văn bản</th>
                <th>Trạng thái</th>
                <th>
                  <span className="sr-only">Thao tác</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {[
                ...relations.childTemplates.map((t) => ({
                  template: t,
                  documents: relations.children.filter((d) => d.templateId === t.id),
                })),
                // A document whose template was hidden or detached later still shows, under its own type.
                ...relations.children
                  .filter((d) => !relations.childTemplates.some((t) => t.id === d.templateId))
                  .map((d) => ({ template: null, documents: [d] })),
              ].map(({ template: child, documents }) => (
                <tr key={child?.id ?? documents[0].id}>
                  <td>
                    <strong>{child?.name ?? documentTypeLabel(documents[0].documentType)}</strong>
                    <div className={s.muted} style={{ fontSize: 13, marginTop: 4 }}>
                      {documentTypeLabel(child?.documentType ?? documents[0].documentType)}
                    </div>
                  </td>
                  <td>
                    {documents.length ? (
                      documents.map((d) => (
                        <div key={d.id}>
                          <Link href={`/workspace/contracts/drafts/${d.id}`}>
                            {d.code ?? `#${d.id}`} · {d.name}
                          </Link>
                        </div>
                      ))
                    ) : (
                      <span className={s.muted}>Chưa tạo</span>
                    )}
                  </td>
                  <td>
                    {documents.length ? (
                      documents.map((d) => (
                        <div key={d.id}>
                          <span className={s.badge}>{documentStatusLabel[d.status] ?? `Trạng thái ${d.status}`}</span>
                        </div>
                      ))
                    ) : (
                      <span className={s.muted}>—</span>
                    )}
                  </td>
                  <td>
                    <div style={{ display: "flex", gap: 8, justifyContent: "flex-end" }}>
                      {child && record && canAttach && (
                        <Link
                          className={ui.secondaryButton}
                          aria-label={`Tạo ${documentTypeLabel(child.documentType).toLowerCase()}`}
                          href={`/workspace/contracts/drafts/new?parent=${record.id}&template=${child.id}`}
                        >
                          <Plus size={15} />
                          Tạo
                        </Link>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
