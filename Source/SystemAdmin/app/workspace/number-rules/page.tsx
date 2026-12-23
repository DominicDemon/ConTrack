"use client";
import NumberRule from "@/components/internal/number-rule";
import { useInternalUser } from "@/components/internal/internal-shell";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "@/components/internal/workspace.module.css";

/** Every contract takes the company number (Bên B); numbering by the customer's rule is no longer offered. */
export default function NumberRulesPage() {
  const { canCheck } = useInternalUser();
  if (!canCheck) return <p role="alert">Chỉ Hành chính được quản lý quy tắc.</p>;
  return <main className={s.page}><h1>Quy tắc số hợp đồng</h1>
    <section className={ui.card}><NumberRule owner="0" manage/></section></main>;
}
