"use client";
import { useId, useState, type ChangeEvent, type ReactNode } from "react";
import { FileUp } from "lucide-react";
import { cn } from "@/lib/utils";

/** A file field in Vietnamese: the browser's own one says "Choose File" in the browser's language. */
export function FileInput({
  label,
  className,
  onChange,
  ...props
}: {
  label: ReactNode;
  className?: string;
  accept?: string;
  required?: boolean;
  disabled?: boolean;
  "aria-describedby"?: string;
  onChange: (event: ChangeEvent<HTMLInputElement>) => void;
}) {
  const id = useId();
  const [name, setName] = useState("");
  return (
    <div className={cn("grid gap-1.5 text-[13px] font-semibold", className)}>
      <label htmlFor={id}>{label}</label>
      <label
        htmlFor={id}
        className={cn(
          "relative flex min-h-[42px] cursor-pointer items-center gap-3 rounded-lg border bg-card px-2 py-1.5 text-[14.5px] font-normal hover:bg-accent focus-within:outline-2 focus-within:outline-offset-3 focus-within:outline-ring",
          props.disabled && "pointer-events-none opacity-60",
        )}
      >
        <input
          id={id}
          type="file"
          className="absolute inset-0 size-full cursor-pointer opacity-0"
          {...props}
          onChange={(event) => {
            setName(event.target.files?.[0]?.name ?? "");
            onChange(event);
          }}
        />
        <span
          aria-hidden
          className="inline-flex shrink-0 items-center gap-2 rounded-md bg-secondary px-3 py-1 font-semibold text-primary"
        >
          <FileUp className="size-4" />
          Chọn tệp
        </span>
        <span className={cn("min-w-0 truncate", !name && "text-muted-foreground")}>{name || "Chưa chọn tệp"}</span>
      </label>
    </div>
  );
}
