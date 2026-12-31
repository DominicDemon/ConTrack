"use client";
import { useEffect, useRef, useState, type ReactNode } from "react";
import s from "@/components/internal/workspace.module.css";

/** A note of a list row: three lines at most, with a button to read the rest only when there is more. `text` is what `children` shows. */
export default function CollapsibleNote({ text, children }: { text: string; children: ReactNode }) {
  const box = useRef<HTMLDivElement>(null);
  const [open, setOpen] = useState(false);
  const [long, setLong] = useState(false);

  useEffect(() => {
    const element = box.current;
    if (!element || open) return;
    // Fires at once, then again whenever the column gets wider or narrower.
    const observer = new ResizeObserver(() => setLong(element.scrollHeight > element.clientHeight + 1));
    observer.observe(element);
    return () => observer.disconnect();
  }, [open, text]);

  return (
    <div className={s.muted} style={{ fontSize: 13 }}>
      <div ref={box} className={open ? undefined : "line-clamp-3"} style={{ overflowWrap: "anywhere" }}>
        {children}
      </div>
      {(long || open) && (
        <button
          type="button"
          className={s.muted}
          aria-expanded={open}
          onClick={() => setOpen(!open)}
          style={{
            border: 0,
            background: "none",
            cursor: "pointer",
            padding: "1px 0",
            fontSize: 13,
            textDecoration: "underline",
          }}
        >
          {open ? "Thu gọn" : "Xem thêm"}
        </button>
      )}
    </div>
  );
}
