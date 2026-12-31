"use client";

import { useState } from "react";
import { useRouter } from "next/navigation";
import { ArrowLeft } from "lucide-react";
import { SignedEvidencePanel } from "@/components/signed-scans/signed-evidence-panel";
import { ContractStatusBadge } from "@/components/signed-scans/status-badge";
import type { SignedEvidenceOverview } from "@/services/scans/signed-scans";
import s from "@/components/internal/workspace.module.css";

/** The contract page of the old app, reduced to its signing tab. */
export function ContractPaperSigningPage({ documentId }: { documentId: string }) {
  const router = useRouter();
  const [overview, setOverview] = useState<SignedEvidenceOverview | null>(null);
  // Opened from the paper queue or from Theo dõi sau ký (a person's stamped copy): back returns where the user came from.
  const goBack = () => (window.history.length > 1 ? router.back() : router.push("/workspace/signed-contracts"));

  return (
    <>
      <div>
        <button type="button" className={s.signingBack} onClick={goBack}>
          <ArrowLeft size={16} /> Quay lại
        </button>
        <div className={s.titleRow} style={{ marginBottom: 0 }}>
          <div className="min-w-0">
            <span className={s.eyebrow}>{overview ? (overview.documentCode ?? "Chưa cấp mã") : "Bản ký giấy"}</span>
            <h1 className="break-words">{overview?.documentName ?? "Đang tải hợp đồng…"}</h1>
            {overview && (
              <div className="mt-2">
                <ContractStatusBadge status={overview.contractStatus} />
              </div>
            )}
          </div>
        </div>
      </div>
      <SignedEvidencePanel documentId={documentId} onOverviewChange={setOverview} />
    </>
  );
}
