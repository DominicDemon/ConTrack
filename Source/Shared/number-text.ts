// Number boxes are typed text, not <input type="number">: no spinner arrows or mouse wheel changing the value, and no
// leading zeros ("040", "00"). Shared by SystemAdmin and the customer portal.

export type NumberTextOptions = {
  /** Digits allowed after the decimal point; 0 = whole numbers. */
  decimals?: number;
  /** Allow a leading "-" (a setting whose minimum is below zero). */
  negative?: boolean;
};

/** Decimal places of a step: 0.5 → 1, 0.05 → 2, 1 → 0. */
export function decimalsOf(step: number | undefined) {
  if (!step || Number.isInteger(step)) return 0;
  return String(step).split(".")[1]?.length ?? 0;
}

/**
 * What a number box keeps of what was typed: digits, one decimal point ("," reads as ".") when decimals are allowed, a
 * leading "-" when negatives are, and no leading zero before another digit ("040" → "40", "00" → "0", "0.5" stays).
 */
export function cleanNumberText(raw: string, { decimals = 0, negative = false }: NumberTextOptions = {}) {
  const minus = negative && raw.trim().startsWith("-") ? "-" : "";
  let text = raw.replace(/,/g, ".").replace(decimals > 0 ? /[^\d.]/g : /\D/g, "");
  const dot = text.indexOf(".");
  if (dot >= 0)
    text =
      text.slice(0, dot + 1) +
      text
        .slice(dot + 1)
        .replace(/\./g, "")
        .slice(0, decimals);
  if (text.startsWith(".")) text = "0" + text;
  text = text.replace(/^0+(?=\d)/, "");
  return minus + text;
}

/** The value of a cleaned text; null while it is empty or only "-". */
export function numberOfText(text: string): number | null {
  if (text === "" || text === "-") return null;
  const n = Number(text.endsWith(".") ? text.slice(0, -1) : text);
  return Number.isFinite(n) ? n : null;
}

/** Keeps a value inside [min, max]. */
export function clampNumber(n: number, min?: number, max?: number) {
  return Math.min(max ?? Infinity, Math.max(min ?? -Infinity, n));
}
