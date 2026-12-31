import type { ReactNode } from "react";
import {
  completePartyFields,
  type DraftContent,
  type DraftRecord,
  type DraftRelations,
  type TemplateDefinition,
} from "@/services/internal-api";
import { DEFAULT_PROVIDER_FIELDS } from "../../../Shared/draft-validation";
import s from "./workspace.module.css";

/** Every change of the draft goes through this; it also marks the draft as not saved. */
export type ChangeDraft = (update: (old: DraftContent) => DraftContent) => void;
/** The signed contract a new document is attached to, and the templates it may use. */
export type ParentContract = { record: DraftRecord; relations: DraftRelations; templateIds: string[] };

/** Company defaults only for the fields this template has: the server refuses any other key ("Trường nhập không thuộc mẫu"). */
export const withTemplateDefaults = (template: TemplateDefinition | null | undefined) =>
  template
    ? Object.fromEntries(
        Object.entries(DEFAULT_PROVIDER_FIELDS).filter(([key]) =>
          completePartyFields(template).fields.some((f) => f.key === key),
        ),
      )
    : DEFAULT_PROVIDER_FIELDS;
export const blankDraft = (): DraftContent => ({
  formatVersion: 2,
  partyType: "",
  customerBusinessId: null,
  paymentMode: "PERCENT",
  milestones: [],
  templateId: "",
  customerId: "",
  name: "",
  fields: { ...DEFAULT_PROVIDER_FIELDS },
  items: [],
  terms: [],
  vatPercent: 0,
  effectiveDate: null,
  expireDate: null,
  templateSnapshot: null,
  totals: { subtotal: 0, discount: 0, vat: 0, total: 0 },
  missingFields: [],
});

export function Field({
  label,
  required,
  wide,
  children,
}: {
  label: string;
  required?: boolean;
  /** The whole row in a two-column block. */ wide?: boolean;
  children: ReactNode;
}) {
  return (
    <label className={`${s.label} ${wide ? s.fieldWide : ""}`}>
      <span>
        {label}
        {required && (
          <span className="text-destructive" aria-hidden>
            {" "}
            *
          </span>
        )}
      </span>
      {children}
    </label>
  );
}
