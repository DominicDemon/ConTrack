"use client";

import { useState } from "react";
import { DateInput } from "@/components/ui/custom/date-input";
import { Input } from "@/components/ui/input";

/** A day (dd/mm/yyyy) and a 24-hour time, whatever the browser language. The value is "yyyy-mm-ddThh:mm", "" while either half is incomplete. */
export function DateTimeInput({
  value,
  onChange,
  disabled,
  id,
  className,
  label,
}: {
  value: string;
  onChange: (value: string) => void;
  disabled?: boolean;
  id?: string;
  className?: string;
  /** Names both boxes for screen readers. */ label: string;
}) {
  const [day, setDay] = useState(value.slice(0, 10));
  const [time, setTime] = useState(value.slice(11, 16));
  const [seen, setSeen] = useState(value);
  if (seen !== value) {
    setSeen(value);
    if (value) {
      setDay(value.slice(0, 10));
      setTime(value.slice(11, 16));
    }
  }
  const valid = (text: string) => /^([01]\d|2[0-3]):[0-5]\d$/.test(text);
  const send = (nextDay: string, nextTime: string) => {
    const next = nextDay && valid(nextTime) ? `${nextDay}T${nextTime}` : "";
    if (next !== value) onChange(next);
  };
  return (
    <span className="grid max-w-md grid-cols-[minmax(0,1fr)_110px] items-start gap-2">
      <DateInput
        id={id}
        aria-label={`${label}: ngày`}
        className={className}
        value={day}
        disabled={disabled}
        onChange={(next) => {
          setDay(next);
          send(next, time);
        }}
      />
      <Input
        aria-label={`${label}: giờ`}
        inputMode="numeric"
        placeholder="hh:mm"
        maxLength={5}
        className={className}
        value={time}
        disabled={disabled}
        aria-invalid={time.length === 5 && !valid(time) ? true : undefined}
        onChange={(event) => {
          const digits = event.target.value.replace(/\D/g, "").slice(0, 4);
          const next = digits.length > 2 ? `${digits.slice(0, 2)}:${digits.slice(2)}` : digits;
          setTime(next);
          send(day, next);
        }}
      />
    </span>
  );
}
