"use client";
import { useState, type InputHTMLAttributes } from "react";
import { clampNumber, cleanNumberText, decimalsOf, numberOfText } from "../../../Shared/number-text";

type Props = Omit<
  InputHTMLAttributes<HTMLInputElement>,
  "type" | "value" | "onChange" | "min" | "max" | "step" | "inputMode"
> & {
  value: number | null | undefined;
  /** The typed number; null when the box is emptied and `allowEmpty` is set. Kept inside min–max when the box is left. */
  onValueChange: (value: number | null) => void;
  min?: number;
  max?: number;
  /** Sets the decimals allowed: 1 → whole numbers, 0.5 → one decimal, 0.05 → two. */
  step?: number;
  /** Shows 0 as an empty box (its placeholder), so typing starts a new number. */
  zeroAsEmpty?: boolean;
  /** An empty box means "no value" (null) instead of returning to the minimum. */
  allowEmpty?: boolean;
};

/**
 * A number box typed as text: no spinner arrows or mouse wheel, digits only, no leading zeros ("040" → "40"). Focusing it
 * selects the number so typing replaces it.
 */
export function NumberInput({
  value,
  onValueChange,
  min,
  max,
  step,
  zeroAsEmpty,
  allowEmpty,
  onFocus,
  onBlur,
  ...rest
}: Props) {
  const options = { decimals: decimalsOf(step), negative: (min ?? 0) < 0 };
  const show = (n: number | null | undefined) => (n == null || (zeroAsEmpty && n === 0) ? "" : String(n));
  const [text, setText] = useState(() => show(value));
  const [seen, setSeen] = useState(value);
  // A value changed from outside (a reset, another control) replaces the text; one this box just reported does not.
  if (value !== seen) {
    setSeen(value);
    if (value !== numberOfText(text) && !(value == null && text === "")) setText(show(value));
  }
  return (
    <input
      {...rest}
      type="text"
      inputMode={options.decimals > 0 ? "decimal" : "numeric"}
      autoComplete="off"
      value={text}
      onFocus={(e) => {
        e.target.select();
        onFocus?.(e);
      }}
      onChange={(e) => {
        const next = cleanNumberText(e.target.value, options);
        setText(next);
        const n = numberOfText(next);
        if (n !== null) onValueChange(n);
        else if (allowEmpty) onValueChange(null);
      }}
      onBlur={(e) => {
        const n = numberOfText(text);
        if (n === null && allowEmpty) setText("");
        else {
          const kept = clampNumber(n ?? 0, min, max);
          if (kept !== n) onValueChange(kept);
          setText(show(kept));
        }
        onBlur?.(e);
      }}
    />
  );
}
