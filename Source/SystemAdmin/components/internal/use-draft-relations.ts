"use client";
import { useEffect, useState } from "react";
import {
  internalApi,
  type DraftContent,
  type DraftMilestone,
  type DraftRecord,
  type DraftRelations,
  type DraftSummary,
} from "@/services/internal-api";
import type { ParentContract } from "./draft-fields";

/** The contract a document belongs to, the documents attached to a contract, and the instalments a payment request can ask for. */
export function useDraftRelations({
  id,
  content,
  record,
  parent,
  loading,
  needsParentMilestone,
}: {
  id?: string;
  content: DraftContent;
  record: DraftRecord | null;
  parent: ParentContract | null;
  loading: boolean;
  needsParentMilestone: boolean;
}) {
  /** The contract this saved document belongs to, and the documents attached to it. */
  const [related, setRelated] = useState<{ id: string; data: DraftRelations } | null>(null);
  const recordId = record?.id;
  useEffect(() => {
    if (!recordId) return;
    let active = true;
    void internalApi<DraftRelations>(`/contract-drafts/${recordId}/related`)
      .then((r) => {
        if (active) setRelated({ id: recordId, data: r });
      })
      .catch(() => undefined);
    return () => {
      active = false;
    };
  }, [recordId]);
  // Only the relations of the record on screen: a stale answer for another record is never shown.
  const relations = related && related.id === recordId ? related.data : null;
  /** Signed contracts a new attached document (biên bản, phụ lục…) can belong to; loaded when a non-contract type is chosen. */
  const [contracts, setContracts] = useState<DraftSummary[] | null>(null);
  const [contractSearch, setContractSearch] = useState("");
  const [contractsError, setContractsError] = useState("");
  const pickingParent = !id && !parent && !loading && (content.templateSnapshot?.documentType ?? 1) !== 1;
  useEffect(() => {
    if (!pickingParent) return;
    let active = true;
    // Signed contracts only (status 4), the newest 200 that match.
    const timer = setTimeout(() => {
      const query = new URLSearchParams({ status: "4", documentType: "1", search: contractSearch.trim() });
      void internalApi<DraftSummary[]>(`/contract-drafts?${query}`)
        .then((list) => {
          if (!active) return;
          setContracts(list);
          setContractsError("");
        })
        .catch((e: Error) => {
          if (active) setContractsError(e.message);
        });
    }, 200);
    return () => {
      active = false;
      clearTimeout(timer);
    };
  }, [pickingParent, contractSearch]);
  // A payment request names one instalment of its contract: the contract is the one it was opened from, or the one it is attached to.
  const parentDocId = parent?.record.id ?? relations?.parent?.id ?? null;
  const [parentDraft, setParentDraft] = useState<{ id: string; milestones: DraftMilestone[] } | null>(null);
  useEffect(() => {
    if (!needsParentMilestone || !parentDocId || parent) return;
    let active = true;
    void internalApi<DraftRecord>(`/contract-drafts/${parentDocId}`)
      .then((r) => {
        if (active) setParentDraft({ id: parentDocId, milestones: r.content.milestones ?? [] });
      })
      .catch(() => undefined);
    return () => {
      active = false;
    };
  }, [needsParentMilestone, parentDocId, parent]);
  const parentMilestones = parent
    ? (parent.record.content.milestones ?? [])
    : parentDraft?.id === parentDocId
      ? parentDraft.milestones
      : null;
  const parentPicker = { contracts, error: contractsError, search: contractSearch, setSearch: setContractSearch };
  return { relations, parentPicker, pickingParent, parentDocId, parentMilestones };
}
