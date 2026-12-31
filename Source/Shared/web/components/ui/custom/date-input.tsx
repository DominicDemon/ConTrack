"use client";

import { useEffect, useRef, useState } from "react";
import { CalendarDays } from "lucide-react";
import { Input } from "@/components/ui/input";
import { cn } from "@/lib/utils";

/** "2026-11-20" to "20/11/2026"; anything else to "". */
export const isoToVn = (iso: string) => {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  return match ? `${match[3]}/${match[2]}/${match[1]}` : "";
};

/** "20/11/2026" to "2026-11-20" when it is a real day; null otherwise. */
export const vnToIso = (text: string): string | null => {
  const match = /^(\d{2})\/(\d{2})\/(\d{4})$/.exec(text);
  if (!match) return null;
  const [day, month, year] = [Number(match[1]), Number(match[2]), Number(match[3])];
  const date = new Date(Date.UTC(year, month - 1, day));
  if (year < 1900 || date.getUTCFullYear() !== year || date.getUTCMonth() !== month - 1 || date.getUTCDate() !== day)
    return null;
  return `${match[3]}-${match[2]}-${match[1]}`;
};

/**
 * Digits typed in order become dd/mm/yyyy, the slashes added on the way. Once a slash is there the day, month and year keep
 * their own place: fixing one digit of the day never shifts the month and year (re-flowing every digit turned 22/12/2025
 * into 21/22/025 when a digit of the day was deleted).
 */
export const mask = (typed: string) => {
  const digits = (part: string) => part.replace(/\D/g, "");
  const parts = typed.split("/");
  // No slash yet, or a slash between month and year deleted: lay all the digits out again.
  if (parts.length === 1 || (parts.length === 2 && digits(parts[1]).length > 2)) {
    const all = digits(typed).slice(0, 8);
    return [all.slice(0, 2), all.slice(2, 4), all.slice(4, 8)].filter(Boolean).join("/");
  }
  let day = digits(parts[0]),
    month = digits(parts[1]),
    year = digits(parts.slice(2).join(""));
  // A digit typed past a full day or month spills into the next part only while that part is still empty.
  if (day.length > 2 && month === "") {
    month = day.slice(2);
    day = day.slice(0, 2);
  }
  if (month.length > 2 && year === "") {
    year = month.slice(2);
    month = month.slice(0, 2);
  }
  day = day.slice(0, 2);
  month = month.slice(0, 2);
  year = year.slice(0, 4);
  return day + "/" + month + (parts.length > 2 || year ? "/" + year : "");
};

/** Where the caret goes in `text` to stay after the same number of digits as it was in what was typed. */
const caretAfter = (text: string, digitsBefore: number) => {
  if (digitsBefore === 0) return 0;
  let seen = 0;
  for (let i = 0; i < text.length; i++)
    if (/\d/.test(text[i]) && ++seen === digitsBefore) {
      // Past a slash added right after it, so the next digit goes into the next part.
      return text[i + 1] === "/" && i + 2 === text.length ? i + 2 : i + 1;
    }
  return text.length;
};

/**
 * A day typed as dd/mm/yyyy whatever the browser language (an input of type "date" shows mm/dd/yyyy on an English
 * system). The value given and received stays ISO (yyyy-mm-dd), "" when empty, as the API expects.
 */
export function DateInput({
  value,
  onChange,
  min,
  max,
  id,
  disabled,
  required,
  className,
  "aria-label": ariaLabel,
}: {
  value: string;
  onChange: (iso: string) => void;
  min?: string;
  max?: string;
  id?: string;
  disabled?: boolean;
  required?: boolean;
  className?: string;
  "aria-label"?: string;
}) {
  const box = useRef<HTMLSpanElement>(null);
  const calendar = useRef<HTMLInputElement>(null);
  const [text, setText] = useState(isoToVn(value));
  const [touched, setTouched] = useState(false);
  // A Vietnamese keyboard (Telex, VNI, Unikey) types each key as a composition; reformatting the text before it ends makes the
  // keyboard write the key a second time (2412 came out as 24/11/22), so the slashes wait until it ends.
  const composing = useRef(false);

  // A value set from outside (cleared filter, date read by OCR) is shown; what is being typed is left alone.
  const [seen, setSeen] = useState(value);
  const [sent, setSent] = useState(value);
  if (seen !== value) {
    setSeen(value);
    if (value !== sent) {
      setSent(value);
      setText(isoToVn(value));
    }
  }

  const iso = vnToIso(text);
  const wrong =
    text === ""
      ? null
      : iso === null
        ? /^\d{2}\/\d{2}\/\d{4}$/.test(text)
          ? "Ngày không có thật: kiểm tra lại ngày, tháng và năm (từ 1900)."
          : "Nhập đủ ngày dạng dd/mm/yyyy, ví dụ 05/12/2026."
        : min && iso < min
          ? `Không trước ${isoToVn(min)}.`
          : max && iso > max
            ? `Không sau ${isoToVn(max)}.`
            : null;
  const problem = touched ? wrong : null;
  // A form is not sent with a half-typed or impossible day, as with the browser's own date field.
  useEffect(() => {
    box.current?.querySelector("input")?.setCustomValidity(wrong ?? "");
  }, [wrong]);

  return (
    <span ref={box} className="block w-full space-y-1">
      <span className="relative block [&_[data-slot=input]+div]:right-9">
        <Input
          id={id}
          aria-label={ariaLabel}
          inputMode="numeric"
          placeholder="dd/mm/yyyy"
          maxLength={10}
          value={text}
          disabled={disabled}
          required={required}
          aria-invalid={problem ? true : undefined}
          className={cn("tabular-nums", className)}
          onCompositionStart={() => {
            composing.current = true;
          }}
          onCompositionEnd={(event) => {
            composing.current = false;
            apply(event.currentTarget);
          }}
          onChange={(event) => {
            if (composing.current || (event.nativeEvent as InputEvent).isComposing) {
              setText(event.target.value);
              return;
            }
            apply(event.target);
          }}
          onBlur={() => setTouched(true)}
        />
        {/* The browser's calendar, opened by the button; its own field, which shows mm/dd/yyyy on an English system, stays unseen. */}
        <input
          ref={calendar}
          type="date"
          tabIndex={-1}
          aria-hidden
          className="pointer-events-none absolute right-0 bottom-0 size-px opacity-0"
          value={iso ?? ""}
          min={min}
          max={max}
          disabled={disabled}
          onChange={(event) => {
            setTouched(true);
            setText(isoToVn(event.target.value));
            send(event.target.value);
          }}
        />
        {!disabled && (
          <button
            type="button"
            tabIndex={-1}
            aria-label="Mở lịch"
            title="Mở lịch"
            onClick={(event) => {
              event.preventDefault();
              calendar.current?.showPicker();
            }}
            className="absolute top-1/2 right-1.5 -translate-y-1/2 rounded-md bg-card p-1.5 text-muted-foreground hover:bg-accent hover:text-foreground"
          >
            <CalendarDays className="size-4" />
          </button>
        )}
      </span>
      {problem && <span className="block text-xs text-destructive">{problem}</span>}
    </span>
  );

  function apply(input: HTMLInputElement) {
    const caret = input.selectionStart ?? input.value.length;
    const digitsBefore = input.value.slice(0, caret).replace(/\D/g, "").length;
    const next = mask(input.value);
    setText(next);
    // Keeps the caret where the person was typing, not at the end of the field.
    requestAnimationFrame(() => {
      if (document.activeElement === input) {
        const at = caretAfter(next, digitsBefore);
        input.setSelectionRange(at, at);
      }
    });
    const parsed = vnToIso(next);
    // While the text is not a day that may be used, there is no day: the one from before must not stay behind it.
    send(parsed && (!min || parsed >= min) && (!max || parsed <= max) ? parsed : "");
  }

  function send(iso: string) {
    if (iso === sent) return;
    setSent(iso);
    onChange(iso);
  }
}
