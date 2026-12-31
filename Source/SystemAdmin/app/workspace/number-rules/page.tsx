"use client";
import NumberRule from "@/components/internal/number-rule";
import NumberTypeCodes from "@/components/internal/number-type-codes";
import { useInternalUser } from "@/components/internal/internal-shell";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "@/components/internal/workspace.module.css";

/** Every contract takes the company number (Bên B); numbering by the customer's rule is no longer offered. */
export default function NumberRulesPage() {
  // Hành chính (contract.check) and Ban Giám Đốc (contract.approve).
  const { canCheck, canApprove } = useInternalUser();
  if (!canCheck && !canApprove) return <p role="alert">Chỉ Hành chính và Ban Giám Đốc được quản lý quy tắc.</p>;
  return (
    <main className={s.page}>
      <div className={s.titleRow}>
        <div>
          <span className={s.eyebrow}>Thư viện mẫu</span>
          <h1>Quy tắc số hợp đồng</h1>
        </div>
      </div>
      <section className={ui.card} style={{ padding: 20 }}>
        <NumberRule owner="0" manage />
      </section>
      <section className={ui.card} style={{ marginTop: 16, padding: 20 }}>
        <NumberTypeCodes />
      </section>
    </main>
  );
}
