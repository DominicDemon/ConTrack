"use client";
import { useEffect, useState } from "react";
import { internalApi } from "@/services/internal-api";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "./workspace.module.css";

type TypeCode = { id: number; name: string; code: string | null; active: boolean };
type CompanyRule = { companyCode: string; includeDay: boolean };
const codePattern = /^[A-Z0-9Đ]{1,10}$/;

function example(rule: CompanyRule | null, code: string) {
  const parts = new Intl.DateTimeFormat("en-GB", {
    timeZone: "Asia/Ho_Chi_Minh",
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
  }).formatToParts(new Date());
  const get = (key: string) => parts.find((p) => p.type === key)?.value ?? "";
  // No company rule yet: the number takes DTC and the day (AllocateFormattedContractNumber's default).
  const day = rule ? rule.includeDay : true;
  return [rule?.companyCode || "DTC", code || "VB", get("year") + get("month") + (day ? get("day") : ""), "01"].join(
    "-",
  );
}

/** The code each document type puts in the company number (DTC-HĐKT-…). New types from Loại văn bản show up here. */
export default function NumberTypeCodes() {
  const [rows, setRows] = useState<TypeCode[] | undefined>();
  const [rule, setRule] = useState<CompanyRule | null>(null);
  const [editing, setEditing] = useState<number | null>(null);
  const [draft, setDraft] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  useEffect(() => {
    let active = true;
    Promise.all([
      internalApi<TypeCode[]>("/number-rules/types"),
      internalApi<{ rule: CompanyRule | null }>("/number-rules/0"),
    ])
      .then(([types, company]) => {
        if (active) {
          setRows(types);
          setRule(company.rule);
        }
      })
      .catch((e) => {
        if (active) setError(e.message);
      });
    return () => {
      active = false;
    };
  }, []);
  const code = draft.trim().toUpperCase();
  async function save(id: number) {
    if (!codePattern.test(code) || busy) return;
    setBusy(true);
    setError("");
    setNotice("");
    try {
      const saved = await internalApi<TypeCode>("/number-rules/types/" + id, "PUT", { code });
      setRows((list) => list?.map((r) => (r.id === id ? saved : r)));
      setEditing(null);
      setNotice(`Đã đổi mã của ${saved.name} thành ${saved.code}. Số đã cấp giữ nguyên mã cũ.`);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <div className={s.fields}>
      <strong>Mã loại theo từng loại văn bản</strong>
      {notice && (
        <p role="status" className={ui.notice}>
          {notice}
        </p>
      )}
      {error && (
        <p role="alert" className={ui.error}>
          {error}
        </p>
      )}
      {rows === undefined ? (
        !error && <div className={s.empty}>Đang tải loại văn bản…</div>
      ) : (
        <div className={s.tableWrap}>
          <table className={`${s.table} ${s.cards}`}>
            <thead>
              <tr>
                <th>Loại văn bản</th>
                <th>Mã trong số</th>
                <th>Dạng số</th>
                <th>
                  <span className="sr-only">Thao tác</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.id}>
                  <td>
                    <strong>{r.name}</strong>
                    {!r.active && (
                      <div className={s.muted} style={{ fontSize: 13, marginTop: 4 }}>
                        Đã ẩn
                      </div>
                    )}
                  </td>
                  <td data-label="Mã trong số">
                    {editing === r.id ? (
                      <>
                        <input
                          aria-label={`Mã của ${r.name}`}
                          className={ui.field}
                          style={{ maxWidth: 140 }}
                          value={draft}
                          autoFocus
                          disabled={busy}
                          aria-invalid={!!draft && !codePattern.test(code)}
                          onChange={(e) => setDraft(e.target.value.toUpperCase())}
                          onKeyDown={(e) => {
                            if (e.key === "Enter") {
                              e.preventDefault();
                              void save(r.id);
                            }
                            if (e.key === "Escape") setEditing(null);
                          }}
                        />
                        <small className={s.muted} style={{ display: "block", marginTop: 4 }}>
                          Tối đa 10 chữ cái A–Z, Đ hoặc chữ số; không trùng loại khác.
                        </small>
                      </>
                    ) : r.code ? (
                      <span className={s.badge}>{r.code}</span>
                    ) : (
                      <span className={`${s.badge} ${s.warning}`}>Chưa có mã (dùng VB)</span>
                    )}
                  </td>
                  <td data-label="Dạng số" className={s.muted}>
                    {example(rule, editing === r.id ? code : (r.code ?? ""))}
                  </td>
                  <td>
                    <div style={{ display: "flex", gap: 8, justifyContent: "flex-end" }}>
                      {editing === r.id ? (
                        <>
                          <button
                            type="button"
                            className={ui.primaryButton}
                            disabled={busy || !codePattern.test(code)}
                            onClick={() => void save(r.id)}
                          >
                            {busy ? "Đang lưu…" : "Lưu"}
                          </button>
                          <button
                            type="button"
                            className={ui.secondaryButton}
                            disabled={busy}
                            onClick={() => setEditing(null)}
                          >
                            Hủy
                          </button>
                        </>
                      ) : (
                        <button
                          type="button"
                          className={ui.secondaryButton}
                          disabled={busy}
                          onClick={() => {
                            setEditing(r.id);
                            setDraft(r.code ?? "");
                            setError("");
                            setNotice("");
                          }}
                        >
                          Sửa mã
                        </button>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}
