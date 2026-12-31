import type * as React from "react";
import { Badge } from "@/components/ui/badge";
import { cn } from "@/lib/utils";
import type { ContractStatusKey, SignedEvidenceStatus } from "@/services/scans/signed-scans";
import { contractStatusLabel, EVIDENCE_STATUS_LABELS, type StatusTone } from "./format";

// The shape and colours of the workspace badge (workspace.module.css .badge, .good, .warning, .danger).
const SHAPE = "rounded-[5px] border-transparent px-2 py-1 text-[13px] font-semibold";
const TONE_CLASSES: Record<StatusTone, string> = {
  success: "bg-[var(--success-soft)] text-[var(--success-ink)]",
  pending: "bg-[var(--warning-soft)] text-[var(--warning-ink)]",
  info: "bg-secondary text-primary",
  neutral: "bg-secondary text-muted-foreground",
  danger: "bg-[var(--danger-soft)] text-[var(--danger-ink)]",
};

/** A status always reads as words; the color only backs them up. */
export function StatusBadge({
  tone,
  children,
  className,
}: {
  tone: StatusTone;
  children: React.ReactNode;
  className?: string;
}) {
  return (
    <Badge variant="outline" className={cn(SHAPE, TONE_CLASSES[tone], className)}>
      {children}
    </Badge>
  );
}

/** The same tones as the badges of Quản lý hợp đồng. */
const CONTRACT_STATUS_TONES: Partial<Record<ContractStatusKey, StatusTone>> = {
  Draft: "info",
  Negotiating: "info",
  PendingApproval: "info",
  PendingSignature: "info",
  Signed: "success",
  Completed: "success",
  Cancelled: "danger",
  Failed: "danger",
};

export function ContractStatusBadge({ status }: { status: string }) {
  return (
    <StatusBadge tone={CONTRACT_STATUS_TONES[status as ContractStatusKey] ?? "neutral"}>
      {contractStatusLabel(status)}
    </StatusBadge>
  );
}

const EVIDENCE_TONES: Record<SignedEvidenceStatus, StatusTone> = {
  PendingReview: "pending",
  Accepted: "success",
  Rejected: "danger",
  Superseded: "neutral",
};

export function EvidenceStatusBadge({ status }: { status: SignedEvidenceStatus }) {
  return <StatusBadge tone={EVIDENCE_TONES[status]}>{EVIDENCE_STATUS_LABELS[status]}</StatusBadge>;
}
