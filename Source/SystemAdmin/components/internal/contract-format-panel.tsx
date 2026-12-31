"use client";
import { useEffect, useState } from "react";
import { RotateCcw } from "lucide-react";
import { internalApi, type ContractFormat } from "@/services/internal-api";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import { paperStyle } from "./use-contract-format";
import s from "./workspace.module.css";
import { NumberInput } from "./number-input";

/** The layout used before the setting existed (Backend ContractFormat.Default). */
export const DEFAULT_FORMAT: ContractFormat = {
  fontFamily: "Times New Roman",
  titleFontSize: 17,
  headingFontSize: 13,
  bodyFontSize: 13,
  marginTopMm: 20,
  marginBottomMm: 20,
  marginLeftMm: 30,
  marginRightMm: 20,
  lineSpacing: 1,
  paragraphSpacingPt: 0,
  letterSpacingPt: 0,
  indentMm: 0,
  titleUppercase: true,
  showNationalMotto: true,
};
const NUMBERS: { key: keyof ContractFormat; label: string; min: number; max: number; step: number; unit: string }[] = [
  { key: "titleFontSize", label: "Cỡ chữ tiêu đề", min: 10, max: 32, step: 0.5, unit: "pt" },
  { key: "headingFontSize", label: "Cỡ chữ đề mục (Điều…)", min: 9, max: 24, step: 0.5, unit: "pt" },
  { key: "bodyFontSize", label: "Cỡ chữ nội dung", min: 9, max: 20, step: 0.5, unit: "pt" },
  { key: "lineSpacing", label: "Giãn dòng", min: 1, max: 2, step: 0.05, unit: "lần" },
  { key: "paragraphSpacingPt", label: "Khoảng cách giữa các đoạn", min: 0, max: 24, step: 1, unit: "pt" },
  { key: "letterSpacingPt", label: "Khoảng cách giữa các chữ", min: -1, max: 5, step: 0.1, unit: "pt" },
  { key: "indentMm", label: "Khoảng cách chữ tới lề (thêm vào lề trang)", min: 0, max: 40, step: 1, unit: "mm" },
  { key: "marginTopMm", label: "Lề trên", min: 10, max: 50, step: 1, unit: "mm" },
  { key: "marginBottomMm", label: "Lề dưới", min: 10, max: 50, step: 1, unit: "mm" },
  { key: "marginLeftMm", label: "Lề trái", min: 10, max: 50, step: 1, unit: "mm" },
  { key: "marginRightMm", label: "Lề phải", min: 10, max: 50, step: 1, unit: "mm" },
];

/**
 * Thiết lập tham số hợp đồng (font, sizes, margins, spacing) of a template, edited where the template is made or edited.
 * `templateId`: a saved template, whose print can be previewed with these settings.
 */
export default function ContractFormatPanel({
  value,
  fonts,
  word,
  onChange,
  templateId,
  name,
  disabled,
}: {
  value: ContractFormat;
  fonts: string[];
  word: boolean;
  onChange: (next: ContractFormat) => void;
  templateId?: string;
  name?: string;
  disabled?: boolean;
}) {
  const [preview, setPreview] = useState("");
  const [previewBusy, setPreviewBusy] = useState(false);
  const [error, setError] = useState("");
  useEffect(
    () => () => {
      if (preview) URL.revokeObjectURL(preview);
    },
    [preview],
  );
  const set = (patch: Partial<ContractFormat>) => {
    setPreview("");
    onChange({ ...value, ...patch });
  };
  const enabled = (key: string) => !word || !!value.wordOverrides?.includes(key);
  const toggleOverride = (key: string) =>
    set({
      wordOverrides: enabled(key)
        ? value.wordOverrides?.filter((v) => v !== key)
        : [...(value.wordOverrides ?? []), key],
    });
  async function refreshPreview() {
    if (!templateId) return;
    setPreviewBusy(true);
    setError("");
    try {
      const result = await internalApi<{ base64: string }>(
        `/contract-templates/${templateId}/format-preview`,
        "POST",
        value,
      );
      const bytes = Uint8Array.from(atob(result.base64), (c) => c.charCodeAt(0));
      setPreview(URL.createObjectURL(new Blob([bytes], { type: "application/pdf" })));
    } catch (e) {
      setError(e instanceof Error ? e.message : "Không tạo được bản xem trước.");
    } finally {
      setPreviewBusy(false);
    }
  }
  return (
    <div className="grid gap-3">
      <fieldset disabled={disabled || previewBusy} className={s.fields} style={{ border: 0, padding: 0, margin: 0 }}>
        {word && (
          <div className="grid gap-1">
            <span className="text-sm text-muted-foreground">
              Chọn mục áp lên file Word (mục không chọn giữ nguyên như trong file):
            </span>
            <div className="flex flex-wrap gap-4">
              {[
                ["font", "Phông chữ"],
                ["size", "Cỡ chữ"],
                ["title", "Tiêu đề Word"],
                ["margins", "Lề trang"],
                ["spacing", "Giãn dòng, khoảng cách chữ"],
              ].map(([key, label]) => (
                <label key={key} className="flex items-center gap-2">
                  <input type="checkbox" checked={enabled(key)} onChange={() => toggleOverride(key)} />
                  {label}
                </label>
              ))}
            </div>
          </div>
        )}
        {enabled("font") && (
          <label className={s.label}>
            Phông chữ
            <select className={ui.field} value={value.fontFamily} onChange={(e) => set({ fontFamily: e.target.value })}>
              {fonts.map((f) => (
                <option key={f} value={f}>
                  {f}
                </option>
              ))}
            </select>
          </label>
        )}
        <div className={s.columns}>
          {NUMBERS.filter((n) =>
            enabled(
              n.key === "lineSpacing" ||
                n.key === "paragraphSpacingPt" ||
                n.key === "letterSpacingPt" ||
                n.key === "indentMm"
                ? "spacing"
                : n.key.startsWith("margin")
                  ? "margins"
                  : "size",
            ),
          ).map((n) => (
            <label key={n.key} className={s.label}>
              {n.label} ({n.unit})
              <NumberInput
                className={ui.field}
                min={n.min}
                max={n.max}
                step={n.step}
                value={(value[n.key] as number | undefined) ?? 0}
                onValueChange={(v) => set({ [n.key]: v ?? Math.max(0, n.min) } as Partial<ContractFormat>)}
              />
            </label>
          ))}
        </div>
        {enabled("title") && (
          <label className="flex items-center gap-2 text-sm">
            <input
              type="checkbox"
              checked={value.titleUppercase}
              onChange={(e) => set({ titleUppercase: e.target.checked })}
            />
            Tên hợp đồng viết hoa
          </label>
        )}
        {!word && (
          <label className="flex items-center gap-2 text-sm">
            <input
              type="checkbox"
              checked={value.showNationalMotto}
              onChange={(e) => set({ showNationalMotto: e.target.checked })}
            />
            In quốc hiệu, tiêu ngữ ở đầu trang
          </label>
        )}
        <div className="flex flex-wrap gap-2">
          <button
            type="button"
            className={ui.secondaryButton}
            onClick={() => set({ ...DEFAULT_FORMAT, wordOverrides: word ? [] : undefined })}
          >
            <RotateCcw size={16} />
            Về mặc định
          </button>
          {word && templateId && (
            <button type="button" className={ui.secondaryButton} onClick={() => void refreshPreview()}>
              {previewBusy ? "Đang dựng PDF…" : "Xem bản in với tham số này"}
            </button>
          )}
        </div>
      </fieldset>
      {error && (
        <p role="alert" className={ui.error}>
          {error}
        </p>
      )}
      {preview && <iframe title="Bản in theo tham số" src={preview} style={{ width: "100%", height: 560 }} />}
      {!word && (
        <article className={s.paper} style={{ ...paperStyle(value), minHeight: 0 }}>
          {value.showNationalMotto && (
            <>
              <p style={{ textAlign: "center", fontWeight: 700 }}>CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM</p>
              <p style={{ textAlign: "center" }}>Độc lập – Tự do – Hạnh phúc</p>
            </>
          )}
          <h2>{name || "Tên hợp đồng"}</h2>
          <h3>Điều 1. Phạm vi công việc</h3>
          <p>
            Bên B cung cấp cho Bên A dịch vụ theo danh mục tại Điều 2. Các bên cam kết thực hiện đúng thời hạn và chất
            lượng đã thỏa thuận trong hợp đồng này.
          </p>
        </article>
      )}
    </div>
  );
}
