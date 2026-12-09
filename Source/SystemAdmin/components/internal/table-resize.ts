import type { PointerEvent as ReactPointerEvent } from "react";

/** Narrowest a column can be dragged to, and the lowest a row, in screen pixels. */
const MIN_COLUMN = 28, MIN_ROW = 20;

/** Pixels on screen to twips in the Word file (96 px per inch, 1440 twips per inch). */
export const pxToTwips = (px: number) => Math.round(px * 15);

/** Follows the pointer until it is released (mouse, pen or touch), wherever it goes on the page. */
function follow(e: ReactPointerEvent, move: (dx: number, dy: number) => void, end: () => void) {
  e.preventDefault(); e.stopPropagation();
  const x = e.clientX, y = e.clientY;
  const onMove = (ev: PointerEvent) => move(ev.clientX - x, ev.clientY - y);
  const onUp = () => { window.removeEventListener("pointermove", onMove); window.removeEventListener("pointerup", onUp); window.removeEventListener("pointercancel", onUp); document.body.style.cursor = ""; end(); };
  window.addEventListener("pointermove", onMove);
  window.addEventListener("pointerup", onUp);
  window.addEventListener("pointercancel", onUp);
}

/**
 * Drags the border right of column `index`: that column and the next share their width, the others keep theirs.
 * `cells` are one element per shown column (their widths are measured); widths go out in percent of the table.
 */
export function dragColumn(e: ReactPointerEvent, cells: (HTMLElement | null)[], index: number, live: (percent: number[]) => void, commit: (percent: number[]) => void) {
  const start = cells.map(c => c?.getBoundingClientRect().width ?? 0);
  const total = start.reduce((a, b) => a + b, 0);
  if (!total || index + 1 >= start.length) return;
  let latest = start.map(w => w / total * 100);
  document.body.style.cursor = "col-resize";
  follow(e, dx => {
    const pair = start[index] + start[index + 1];
    const left = Math.min(pair - MIN_COLUMN, Math.max(MIN_COLUMN, start[index] + dx));
    const px = start.slice(); px[index] = left; px[index + 1] = pair - left;
    latest = px.map(w => Math.round(w / total * 1000) / 10);
    live(latest);
  }, () => commit(latest));
}

/** Drags the lower edge of a row: its height follows the pointer, in screen pixels. */
export function dragRow(e: ReactPointerEvent, row: HTMLElement | null, live: (px: number) => void, commit: (px: number) => void) {
  if (!row) return;
  const start = row.getBoundingClientRect().height;
  let latest = start;
  document.body.style.cursor = "row-resize";
  follow(e, (_, dy) => { latest = Math.round(Math.max(MIN_ROW, start + dy)); live(latest); }, () => commit(latest));
}

/** Classes of the drag handles and the small "×" buttons, shared by every table of the editor. */
export const resizeUi = {
  columnHandle: "absolute -right-1.5 top-0 z-10 h-full w-3 cursor-col-resize touch-none rounded hover:bg-primary/30 active:bg-primary/40",
  rowHandle: "absolute inset-x-0 -bottom-1.5 z-10 h-3 cursor-row-resize touch-none rounded hover:bg-primary/30 active:bg-primary/40",
  remove: "inline-grid size-5 place-items-center rounded text-muted-foreground hover:bg-destructive/10 hover:text-destructive disabled:opacity-30",
  add: "inline-grid size-5 place-items-center rounded text-muted-foreground hover:bg-primary/10 hover:text-primary disabled:opacity-30",
};
