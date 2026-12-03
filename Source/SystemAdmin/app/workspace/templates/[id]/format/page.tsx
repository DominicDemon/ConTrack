"use client";
import { useEffect, useState } from "react";
import Link from "next/link";
import { useParams } from "next/navigation";
import { RotateCcw, Save } from "lucide-react";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import { paperStyle } from "@/components/internal/use-contract-format";
import s from "@/components/internal/workspace.module.css";
import { useInternalUser } from "@/components/internal/internal-shell";
import { internalApi, loadContractFormat, type ContractFormat } from "@/services/internal-api";

/** The layout used before the setting existed (Backend ContractFormat.Default). */
const DEFAULT_FORMAT: ContractFormat = { fontFamily: "Times New Roman", titleFontSize: 17, headingFontSize: 13, bodyFontSize: 13, marginTopMm: 20, marginBottomMm: 20,
  marginLeftMm: 30, marginRightMm: 20, lineSpacing: 1, paragraphSpacingPt: 0, titleUppercase: true, showNationalMotto: true };
const NUMBERS: { key: keyof ContractFormat; label: string; min: number; max: number; step: number; unit: string }[] = [
  { key: "titleFontSize", label: "Cỡ chữ tiêu đề", min: 10, max: 32, step: 0.5, unit: "pt" },
  { key: "headingFontSize", label: "Cỡ chữ đề mục (Điều…)", min: 9, max: 24, step: 0.5, unit: "pt" },
  { key: "bodyFontSize", label: "Cỡ chữ nội dung", min: 9, max: 20, step: 0.5, unit: "pt" },
  { key: "lineSpacing", label: "Giãn dòng", min: 1, max: 2, step: 0.05, unit: "lần" },
  { key: "paragraphSpacingPt", label: "Khoảng cách giữa các đoạn", min: 0, max: 24, step: 1, unit: "pt" },
  { key: "marginTopMm", label: "Lề trên", min: 10, max: 50, step: 1, unit: "mm" },
  { key: "marginBottomMm", label: "Lề dưới", min: 10, max: 50, step: 1, unit: "mm" },
  { key: "marginLeftMm", label: "Lề trái", min: 10, max: 50, step: 1, unit: "mm" },
  { key: "marginRightMm", label: "Lề phải", min: 10, max: 50, step: 1, unit: "mm" },
];

export default function ContractFormatPage() {
  const { id } = useParams<{ id: string }>();
  return <TemplateFormat key={id} id={id}/>;
}

function TemplateFormat({ id }: { id: string }) {
  const [word, setWord] = useState(false);
  const [preview, setPreview] = useState("");
  const [previewBusy, setPreviewBusy] = useState(false);
  const [name, setName] = useState("");
  const { canManageTemplates } = useInternalUser();
  const [format, setFormat] = useState<ContractFormat | null>(null); const [fonts, setFonts] = useState<string[]>([]);
  const [error, setError] = useState(""); const [notice, setNotice] = useState(""); const [busy, setBusy] = useState(false);
  useEffect(() => { let active = true;
    void loadContractFormat(id).then(r => { if (active) { setFormat(r.format); setFonts(r.fonts); setName(r.name); setWord(r.word); } }).catch(e => { if (active) setError(e.message); });
    return () => { active = false; }; }, [id]);
  useEffect(() => () => { if (preview) URL.revokeObjectURL(preview); }, [preview]);
  if (!canManageTemplates) return <div className={s.page}><p role="alert" className={ui.error}>Bạn không có quyền thiết lập định dạng hợp đồng.</p></div>;
  const set = (patch: Partial<ContractFormat>) => { setNotice(""); setPreview(""); setFormat(old => old && { ...old, ...patch }); };
  const enabled = (key: string) => !word || !!format?.wordOverrides?.includes(key);
  const toggleOverride = (key: string) => set({
    wordOverrides: enabled(key) ? format?.wordOverrides?.filter(value => value !== key) : [...(format?.wordOverrides ?? []), key],
  });
  const refreshPreview = async () => {
    if (!format) return;
    setPreviewBusy(true);
    setError("");
    try {
      const result = await internalApi<{ base64: string }>(`/contract-templates/${id}/format-preview`, "POST", format);
      const bytes = Uint8Array.from(atob(result.base64), char => char.charCodeAt(0));
      setPreview(URL.createObjectURL(new Blob([bytes], { type: "application/pdf" })));
    } catch (e) {
      setError(e instanceof Error ? e.message : "Không tạo được bản xem trước.");
    } finally {
      setPreviewBusy(false);
    }
  };
  const save = () => { if (!format) return; setBusy(true); setError(""); setNotice("");
    void internalApi<ContractFormat>(`/contract-templates/${id}/format`, "PUT", format).then(saved => { setFormat(saved); setNotice("Đã lưu định dạng hợp đồng. Bản in mới sẽ dùng định dạng này."); })
      .catch(e => setError(e.message)).finally(() => setBusy(false)); };

  return <div className={s.page}><div className={s.titleRow}><div><Link href="/workspace/templates">‹ Quản lý văn bản</Link><h1>Thiết lập tham số hợp đồng</h1>
    <p className={s.muted}>{name}</p></div>
    <div style={{ display: "flex", gap: 8 }}><button className={ui.secondaryButton} disabled={busy || previewBusy || !format} onClick={() => set({ ...DEFAULT_FORMAT, wordOverrides: word ? [] : undefined })}><RotateCcw size={16}/>Về mặc định</button>
      <button className={ui.primaryButton} disabled={busy || previewBusy || !format} onClick={save}><Save size={18}/>{busy ? "Đang lưu…" : "Lưu định dạng"}</button></div></div>
    {error && <p role="alert" className={ui.error} style={{ marginBottom: 16 }}>{error}</p>}
    {notice && <p role="status" className={ui.notice} style={{ marginBottom: 16 }}>{notice}</p>}
    {!format ? <section className={ui.card}><div className={s.empty}>{error ? "" : "Đang tải định dạng…"}</div></section>
    : <div style={{ display: "grid", gap: 16, gridTemplateColumns: "repeat(auto-fit, minmax(min(100%, 360px), 1fr))", alignItems: "start" }}>
      <section className={ui.card}><fieldset disabled={busy || previewBusy} className={s.fields} style={{ border: 0, padding: 0, margin: 0 }}>
        {word && <div className={s.fields}>{[["font", "Phông chữ"], ["size", "Cỡ chữ"], ["title", "Tiêu đề Word"], ["margins", "Lề trang"], ["spacing", "Giãn dòng"]].map(([key, label]) => <label key={key} className="flex items-center gap-2"><input type="checkbox" checked={enabled(key)} onChange={() => toggleOverride(key)}/>{label}</label>)}</div>}
        {enabled("font") && <label className={s.label}>Phông chữ<select className={ui.field} value={format.fontFamily} onChange={e => set({ fontFamily: e.target.value })}>
          {fonts.map(f => <option key={f} value={f}>{f}</option>)}</select></label>}
        <div className={s.columns}>{NUMBERS.filter(n => enabled(n.key === "lineSpacing" || n.key === "paragraphSpacingPt" ? "spacing" : n.key.startsWith("margin") ? "margins" : "size")).map(n => <label key={n.key} className={s.label}>{n.label} ({n.unit})
          <input type="number" className={ui.field} min={n.min} max={n.max} step={n.step} value={format[n.key] as number}
            onChange={e => set({ [n.key]: e.target.valueAsNumber || n.min } as Partial<ContractFormat>)}/></label>)}</div>
        {enabled("title") && <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={format.titleUppercase} onChange={e => set({ titleUppercase: e.target.checked })}/>Tên hợp đồng viết hoa</label>}
        {!word && <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={format.showNationalMotto} onChange={e => set({ showNationalMotto: e.target.checked })}/>In quốc hiệu, tiêu ngữ ở đầu trang</label>}
      </fieldset></section>
      <section aria-label="Xem trước định dạng" className={s.previewPane} style={{ height: "auto", borderRadius: 12 }}>
        {word ? <div className={s.fields} style={{ padding: 16 }}>
          <button className={ui.secondaryButton} disabled={previewBusy || busy} onClick={refreshPreview}>{previewBusy ? "Đang dựng PDF…" : "Cập nhật bản xem trước"}</button>
          {preview && <iframe title="Bản in mẫu Word" src={preview} style={{ width: "100%", height: 640 }}/>}
        </div> : <article className={s.paper} style={{ ...paperStyle(format), minHeight: 0 }}>
          {format.showNationalMotto && <><p style={{ textAlign: "center", fontWeight: 700 }}>CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM</p><p style={{ textAlign: "center" }}>Độc lập – Tự do – Hạnh phúc</p></>}
          <h2>{name}</h2>
          <p style={{ textAlign: "center" }}>Số: HD-20261123-000001</p>
          <h3>Điều 1. Phạm vi công việc</h3>
          <p>Bên B cung cấp cho Bên A dịch vụ theo danh mục tại Điều 2. Các bên cam kết thực hiện đúng thời hạn và chất lượng đã thỏa thuận trong hợp đồng này.</p>
          <h3>Điều 2. Giá trị hợp đồng</h3>
          <p>Tổng giá trị hợp đồng là 100.000.000 đồng, đã bao gồm thuế giá trị gia tăng.</p>
        </article>}</section>
    </div>}
  </div>;
}
