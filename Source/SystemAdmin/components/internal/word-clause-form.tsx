"use client";
import { ArrowDown, ArrowUp, Plus, Trash2, X } from "lucide-react";
import type { CSSProperties, ReactNode } from "react";
import WordClauseTable, { type TableRows } from "./word-clause-table";
import WordDocumentLayout, { type DocumentBlock, type TableLayouts } from "./word-document-layout";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "./workspace.module.css";

export type Card = { key: string; label: string; title?: string; ids: string[]; fixed?: boolean };
export function wordCards(blocks: DocumentBlock[]) {
  const cards: Card[] = [];
  for (const b of blocks.filter((b) => b.bodyUnit != null)) {
    const text = b.text.trim(),
      standalone = b.id === b.bodyUnit && b.tableId == null;
    let label = standalone ? text.match(/^(Điều\s+\d+)(?=[\s.:–-]|$)/iu)?.[1] : undefined;
    let fixed = false;
    if (!label && standalone && /^(phụ\s+lục|định\s+nghĩa)(?:\s|[:.–-]|$)/iu.test(text))
      label = /^phụ/iu.test(text) ? "Phụ lục" : "Định nghĩa";
    if (!label && standalone && /^căn cứ(?:\s+(?:vào|hợp đồng|pháp lý))?\s*[:：]?$/iu.test(text)) {
      label = "Căn cứ hợp đồng";
      fixed = true;
    }
    if (!label && b.clauseTitle) label = "Điều khoản";
    if (!label && cards.at(-1)?.label === "Căn cứ hợp đồng" && /^(hôm nay|chúng tôi gồm|bên a\b)/iu.test(text)) {
      cards.push({ key: b.id, label: "Thông tin các bên", ids: [], fixed: true });
    }
    if (/^(đại diện (?:của )?bên [ab]|đại diện hai bên)\s*$/iu.test(text) && cards.at(-1)?.label !== "Chữ ký") {
      const start = cards.at(-1)?.ids.indexOf(b.bodyUnit!) ?? -1;
      const leading = start >= 0 ? cards.at(-1)!.ids.splice(start) : [];
      cards.push({ key: "signature-" + b.id, label: "Chữ ký", ids: leading, fixed: true });
    }
    if (label) cards.push({ key: b.id, label, title: b.id, ids: [], fixed });
    if (!cards.length) cards.push({ key: "opening", label: "Phần mở đầu", ids: [], fixed: true });
    cards.at(-1)!.ids.push(b.id);
  }
  return cards;
}

/** The signers' names for the empty last line under "ĐẠI DIỆN BÊN A" / "ĐẠI DIỆN BÊN B" of a signature table, by block id. */
export function signerNameEdits(blocks: DocumentBlock[], ids: string[], names: { a?: string; b?: string }) {
  const card = ids.map((id) => blocks.find((b) => b.id === id)).filter((b): b is DocumentBlock => !!b);
  const edits = new Map<string, string>();
  for (const [side, name] of [
    ["a", names.a],
    ["b", names.b],
  ] as const) {
    const value = name?.trim();
    if (!value) continue;
    const head = card.find(
      (b) => b.tableId != null && new RegExp(String.raw`^\s*đại diện (?:của )?bên ${side}(?!\p{L})`, "iu").test(b.text),
    );
    if (!head) continue;
    const column = card.filter(
      (b) => b.tableId === head.tableId && b.cell === head.cell && (b.row ?? 0) >= (head.row ?? 0),
    );
    if (column.some((b) => b.text.trim() === value)) continue;
    const target = [...column].reverse().find((b) => !b.text.trim());
    if (target) edits.set(target.id, value);
  }
  return edits;
}

const partyFields: Record<string, string> = {
  "địa chỉ": "CUSTOMER_ADDRESS",
  "điện thoại": "CUSTOMER_CONTACT_PHONE",
  "số điện thoại": "CUSTOMER_CONTACT_PHONE",
  fax: "CUSTOMER_FAX",
  "đại diện": "CUSTOMER_CONTACT_NAME",
  "người đại diện": "CUSTOMER_CONTACT_NAME",
  "chức vụ": "CUSTOMER_CONTACT_TITLE",
  "mã số thuế": "CUSTOMER_TAX_CODE",
  "tài khoản số": "CUSTOMER_BANK_ACCOUNT_NUMBER",
  "số tài khoản": "CUSTOMER_BANK_ACCOUNT_NUMBER",
  "tại ngân hàng": "CUSTOMER_BANK_NAME",
  "ngân hàng": "CUSTOMER_BANK_NAME",
  email: "CUSTOMER_EMAIL",
};

export function wordCustomerValues(
  source: DocumentBlock[],
  fields: Readonly<Record<string, string>>,
  partyType: string | undefined,
  warnings: string[] = [],
) {
  const updates = new Map<string, string>();
  const section = wordCards(source).find((card) => card.label === "Thông tin các bên");
  if (!section) return updates;

  const ids = new Set(section.ids);
  let inPartyA = false;
  let pending: { key: string; label: string; table: number | null; row: number | null; cell: number | null } | null =
    null;
  for (const block of source) {
    if (!ids.has(block.id)) continue;
    const text = block.text.normalize("NFC").replace(/\s+/gu, " ").trim();
    const heading = text.match(/^(Bên\s+([AB])\s*[:：])\s*/iu);
    if (heading) {
      if (heading[2].toUpperCase() === "B") break;
      inPartyA = true;
      const name = fields[partyType === "BUSINESS" ? "CUSTOMER_COMPANY" : "CUSTOMER_CONTACT_NAME"];
      if (name) updates.set(block.id, heading[1] + " " + name);
      continue;
    }
    if (!inPartyA) continue;
    const table = block.tableId ?? null,
      row = block.row ?? null,
      cell = block.cell ?? null;
    const label = text.match(/^([^:：]+)[:：]\s*(.*)$/u);
    const key = partyFields[(label?.[1] ?? text).trim().toLowerCase()];
    if (pending && (key || pending.table !== table || pending.row !== row)) {
      warnings.push("Kiểm tra ô " + pending.label + " của Bên A.");
      pending = null;
    }
    if (key) {
      if (/(?:fax|điện thoại|chức vụ)\s*[:：]/iu.test(label?.[2] ?? "")) {
        warnings.push("Kiểm tra dòng có nhiều trường: " + text);
        continue;
      }
      if (label?.[2]) updates.set(block.id, label[1] + ": " + (fields[key] ?? ""));
      else pending = table === null ? null : { key, label: label?.[1] ?? text, table, row, cell };
      continue;
    }
    if (
      pending &&
      pending.table === table &&
      pending.row === row &&
      pending.cell != null &&
      cell === pending.cell + 1
    ) {
      updates.set(block.id, fields[pending.key] ?? "");
      pending = null;
    }
  }
  if (pending) warnings.push("Kiểm tra ô " + pending.label + " của Bên A.");
  return updates;
}

/** Nearest scrolling ancestor (the editor pane), else the page. */
function scroller(el: HTMLElement): HTMLElement {
  for (let p = el.parentElement; p; p = p.parentElement) {
    const y = getComputedStyle(p).overflowY;
    if ((y === "auto" || y === "scroll") && p.scrollHeight > p.clientHeight) return p;
  }
  return document.scrollingElement as HTMLElement;
}
/** After a card moves, scroll so it stays where the user was looking and keep focus on the same button. */
export function keepInView(id: string, button: string) {
  const el = document.getElementById(id);
  if (!el) return;
  const top = el.getBoundingClientRect().top;
  requestAnimationFrame(() => {
    const moved = document.getElementById(id);
    if (!moved) return;
    scroller(moved).scrollTop += moved.getBoundingClientRect().top - top;
    (
      moved.querySelector<HTMLButtonElement>(`button[aria-label="${button}"]:not(:disabled)`) ??
      moved.querySelector<HTMLElement>("input,textarea")
    )?.focus({ preventScroll: true });
  });
}
/** A new card: bring it into view and put the cursor in it. */
function reveal(key: string) {
  requestAnimationFrame(() => {
    const el = document.getElementById("word-card-" + key);
    el?.scrollIntoView({ block: "center" });
    el?.querySelector<HTMLElement>("textarea,input")?.focus({ preventScroll: true });
  });
}

type Props = {
  cards: Card[];
  blocks: DocumentBlock[];
  busy: boolean;
  active: string;
  select: (id: string) => void;
  update: (cards: Card[], blocks: DocumentBlock[]) => void;
  after: (b: DocumentBlock) => ReactNode;
  anchors: Set<string>;
  /** Insert a table or an image after the selected block, or after `at` (the last block of a clause). */
  table: (at?: string) => void;
  image: (at?: string) => void;
  readOnly?: boolean;
  font?: string;
  /** Rows added to Word tables with "+"; on the items table "+" sits only on its header and item rows. */
  rows?: TableRows;
  itemsTable?: { tableId: number; anchors: Set<string> } | null;
  /** Names to put under "ĐẠI DIỆN BÊN A/B": Bên A the customer's representative, Bên B the company's. */
  signers?: { a?: string; b?: string };
  /** Removing rows and columns of Word tables and dragging their sizes. */
  layouts?: TableLayouts;
};
export default function WordClauseForm({
  cards,
  blocks,
  busy,
  active,
  select,
  update,
  after,
  anchors,
  table,
  image,
  readOnly,
  font = "Times New Roman",
  rows,
  itemsTable,
  signers,
  layouts,
}: Props) {
  const byId = new Map(blocks.map((b) => [b.id, b]));
  // "added" marks text typed here rather than read from the Word file, so it can be told apart on screen.
  const make = (text: string): DocumentBlock => {
    const id = crypto.randomUUID();
    return { id, bodyUnit: id, text, location: "Nội dung", added: true };
  };
  const nextNumber = Math.max(0, ...cards.map((c) => Number(c.label.match(/^Điều\s+(\d+)/iu)?.[1] ?? 0))) + 1;
  /** `at`: the "+" under a card puts the item right after it; the picker at the bottom adds at the end. */
  function add(kind: string, at?: number) {
    if (!kind) return;
    if (kind === "Mục lục") {
      // The titles of the clauses as they stand now, in order, placed before the first clause unless a "+" says where.
      const titles = cards
        .filter((c) => c.title && !c.fixed && c.label !== "Mục lục")
        .map((c) => byId.get(c.title!)?.text.trim() ?? "")
        .filter(Boolean);
      const title = make("MỤC LỤC"),
        lines = (titles.length ? titles : [""]).map(make);
      const first = cards.findIndex((c) => !c.fixed),
        index = at ?? (first < 0 ? cards.length : first);
      const next = cards.slice();
      next.splice(index, 0, {
        key: title.id,
        title: title.id,
        label: "Mục lục",
        ids: [title.id, ...lines.map((l) => l.id)],
      });
      update(next, [...blocks, title, ...lines]);
      reveal(title.id);
      return;
    }
    // At the end: clauses before the signatures, appendices last.
    const index =
      at ?? (kind === "Phụ lục" ? -1 : cards.findIndex((c) => c.label === "Chữ ký" || c.label === "Phụ lục"));
    const label = kind === "Điều khoản" ? "Điều " + nextNumber : kind;
    const title = make(label + ":"),
      body = make("");
    const next = cards.slice();
    next.splice(index < 0 ? cards.length : index, 0, {
      key: title.id,
      title: title.id,
      label,
      ids: [title.id, body.id],
    });
    update(next, [...blocks, title, body]);
    select(body.id);
    reveal(title.id);
  }
  function split(c: Card) {
    const start = c.ids.indexOf(active),
      b = byId.get(active);
    if (start < 0 || !b || b.tableId != null || b.bodyUnit !== b.id || c.title === active) return;
    const title = make("Điều " + nextNumber + ": Điều khoản bổ sung");
    const next = cards.flatMap((x) =>
      x !== c
        ? [x]
        : [
            ...(start ? [{ ...c, ids: c.ids.slice(0, start) }] : []),
            { key: title.id, title: title.id, label: "Điều khoản", ids: [title.id, ...c.ids.slice(start)] },
          ],
    );
    update(next, [...blocks, title]);
    select(active);
    reveal(title.id);
  }
  function changeText(id: string, text: string) {
    update(
      cards,
      blocks.map((b) => (b.id === id ? { ...b, text } : b)),
    );
  }
  /** Removes the pictures of a paragraph of the Word file (its text stays). */
  function dropImage(id: string) {
    update(
      cards,
      blocks.map((b) => (b.id === id ? { ...b, dropImages: true } : b)),
    );
  }
  function textGroup(c: Card, group: DocumentBlock[]) {
    const value = group.map((b) => b.text).join("\n");
    function pick(e: HTMLTextAreaElement) {
      select(group[Math.min(group.length - 1, e.value.slice(0, e.selectionStart).split("\n").length - 1)].id);
    }
    return (
      <label className={s.label} key={group[0].id}>
        {c.label === "Căn cứ hợp đồng" ? "Căn cứ hợp đồng" : "Nội dung"}
        <textarea
          data-word-ids={group.map((b) => b.id).join(" ")}
          className={`${ui.field} ${group.some((b) => b.added) ? s.added : ""}`}
          rows={Math.max(3, Math.min(12, group.length + 1))}
          value={value}
          onSelect={(e) => pick(e.currentTarget)}
          onFocus={(e) => pick(e.currentTarget)}
          onChange={(e) => {
            const lines = e.target.value.split("\n");
            let prefix = 0,
              end = 0;
            while (prefix < Math.min(group.length, lines.length) && group[prefix].text === lines[prefix]) prefix++;
            while (
              end < Math.min(group.length, lines.length) - prefix &&
              group[group.length - 1 - end].text === lines[lines.length - 1 - end]
            )
              end++;
            const middle = lines
              .slice(prefix, lines.length - end)
              .map((t, i) => (i < group.length - prefix - end ? { ...group[prefix + i], text: t } : make(t)));
            const next = [...group.slice(0, prefix), ...middle, ...group.slice(group.length - end)];
            const ids = c.ids.slice();
            ids.splice(ids.indexOf(group[0].id), group.length, ...next.map((b) => b.id));
            const changed = new Map(next.map((b) => [b.id, b]));
            update(
              cards.map((x) => (x === c ? { ...x, ids } : x)),
              [...blocks.map((b) => changed.get(b.id) ?? b), ...next.filter((b) => !byId.has(b.id))],
            );
          }}
        />
      </label>
    );
  }
  return (
    <fieldset
      disabled={busy || readOnly}
      className={`min-w-0 space-y-4 ${s.wordFont}`}
      style={{ "--word-font": JSON.stringify(font) } as CSSProperties}
    >
      {!readOnly && !cards.some((c) => c.label === "Căn cứ hợp đồng") && (
        <label className={s.label}>
          Căn cứ hợp đồng
          <textarea
            className={ui.field}
            rows={3}
            value=""
            onChange={(e) => {
              const title = make("Căn cứ hợp đồng:"),
                body = make(e.target.value);
              const index = cards.findIndex((c) => !c.fixed);
              const next = cards.slice();
              next.splice(index < 0 ? cards.length : index, 0, {
                key: title.id,
                label: "Căn cứ hợp đồng",
                fixed: true,
                title: title.id,
                ids: [title.id, body.id],
              });
              update(next, [...blocks, title, body]);
              select(body.id);
              requestAnimationFrame(() =>
                document.querySelector<HTMLTextAreaElement>('[data-word-ids~="' + body.id + '"]')?.focus(),
              );
            }}
          />
        </label>
      )}
      {cards.map((c, i) => {
        const parts: ReactNode[] = [];
        let group: DocumentBlock[] = [];
        const flush = () => {
          if (group.length) parts.push(textGroup(c, group));
          group = [];
        };
        const ids = c.ids.filter((id) => id !== c.title);
        for (let n = 0; n < ids.length; n++) {
          const b = byId.get(ids[n])!;
          if (b.tableId != null || b.images?.length || b.bodyUnit !== b.id) {
            flush();
            const chunk = [b];
            while (n + 1 < ids.length && b.tableId != null && byId.get(ids[n + 1])?.tableId === b.tableId)
              chunk.push(byId.get(ids[++n])!);
            if (b.tableId != null) {
              parts.push(
                <WordClauseTable
                  key={b.id}
                  blocks={chunk}
                  party={c.label === "Thông tin các bên"}
                  select={select}
                  change={changeText}
                  after={after}
                  readOnly={readOnly}
                  dropImage={dropImage}
                  layouts={layouts}
                  rows={
                    rows && { ...rows, anchors: itemsTable?.tableId === b.tableId ? itemsTable.anchors : undefined }
                  }
                />,
              );
              continue;
            }
            parts.push(
              <WordDocumentLayout
                key={b.id}
                blocks={chunk}
                afterBlock={after}
                renderBlock={(x) => (
                  <>
                    {!x.dropImages &&
                      x.images?.map((img, j) => (
                        <span key={j} className="relative inline-block max-w-full">
                          <img
                            src={`data:${img.mime};base64,${img.base64}`}
                            alt="Ảnh trong hợp đồng"
                            style={{ maxWidth: "100%" }}
                          />
                          {!readOnly && (
                            <button
                              type="button"
                              aria-label="Xóa ảnh"
                              title="Xóa ảnh"
                              onClick={() => dropImage(x.id)}
                              className="absolute right-1 top-1 grid size-6 place-items-center rounded-full border bg-card text-destructive"
                            >
                              <X size={14} />
                            </button>
                          )}
                        </span>
                      ))}
                    <textarea
                      data-word-ids={x.id}
                      aria-label={x.tableId != null ? "Nội dung ô bảng" : "Nội dung đoạn"}
                      className={ui.field}
                      rows={1}
                      value={x.text}
                      onFocus={() => select(x.id)}
                      onChange={(e) => changeText(x.id, e.target.value)}
                    />
                  </>
                )}
              />,
            );
          } else {
            group.push(b);
            if (anchors.has(b.id)) {
              flush();
              parts.push(<div key={"after" + b.id}>{after(b)}</div>);
            }
          }
        }
        flush();
        const move = (d: number) => {
          keepInView("word-card-" + c.key, d < 0 ? "Di chuyển lên" : "Di chuyển xuống");
          const next = cards.slice();
          [next[i], next[i + d]] = [next[i + d], next[i]];
          update(next, blocks);
        };
        return (
          <section
            id={"word-card-" + c.key}
            className={`${s.lineItem} ${c.title && byId.get(c.title)?.added ? s.added : ""}`}
            style={{ minWidth: 0, gridTemplateColumns: "minmax(0,1fr)" }}
            key={c.key}
          >
            <header>
              <strong>{c.label}</strong>
              {!c.fixed && !readOnly && (
                <div>
                  <button type="button" disabled={!i} aria-label="Di chuyển lên" onClick={() => move(-1)}>
                    <ArrowUp size={16} />
                  </button>
                  <button
                    type="button"
                    disabled={i === cards.length - 1}
                    aria-label="Di chuyển xuống"
                    onClick={() => move(1)}
                  >
                    <ArrowDown size={16} />
                  </button>
                  <button
                    type="button"
                    aria-label="Xóa mục"
                    onClick={() =>
                      update(
                        cards.filter((x) => x !== c),
                        blocks,
                      )
                    }
                  >
                    <Trash2 size={16} />
                  </button>
                </div>
              )}
            </header>
            {c.title && !c.fixed && (
              <label className={s.label}>
                Tiêu đề điều khoản
                <input
                  data-word-ids={c.title}
                  className={ui.field}
                  value={byId.get(c.title)!.text}
                  onFocus={() => select(c.title!)}
                  onChange={(e) => changeText(c.title!, e.target.value)}
                />
              </label>
            )}
            {c.title && after(byId.get(c.title)!)}
            {parts}
            {/* Tables and images are added from "Thêm sau mục này…" below. */}
            {!readOnly && c.ids.includes(active) && (
              <div className="flex flex-wrap items-center gap-3">
                {active !== c.title && byId.get(active)?.tableId == null && (
                  <button type="button" onClick={() => split(c)}>
                    Tách thành điều khoản
                  </button>
                )}
                {byId.get(active)?.bodyUnit === active && (
                  <label className="flex items-center gap-2">
                    Căn lề đoạn đang chọn{" "}
                    <select
                      className={ui.field}
                      style={{ width: "auto" }}
                      value={byId.get(active)?.align ?? ""}
                      onChange={(e) =>
                        update(
                          cards,
                          blocks.map((b) =>
                            b.id === active ? { ...b, align: e.target.value as DocumentBlock["align"] } : b,
                          ),
                        )
                      }
                    >
                      <option value="" disabled>
                        Theo mẫu
                      </option>
                      <option value="left">Trái</option>
                      <option value="center">Giữa</option>
                      <option value="right">Phải</option>
                      <option value="justify">Đều hai bên</option>
                    </select>
                  </label>
                )}
              </div>
            )}
            {!readOnly &&
              c.label === "Chữ ký" &&
              signers &&
              (() => {
                const edits = signerNameEdits(blocks, c.ids, signers);
                return (
                  <button
                    type="button"
                    className={ui.secondaryButton}
                    disabled={!edits.size}
                    title={
                      edits.size
                        ? "Điền tên đại diện hai bên dưới chỗ ký"
                        : "Đã có tên hoặc không tìm thấy dòng trống dưới chỗ ký"
                    }
                    onClick={() =>
                      update(
                        cards,
                        blocks.map((b) => (edits.has(b.id) ? { ...b, text: edits.get(b.id)! } : b)),
                      )
                    }
                  >
                    Điền tên người ký
                  </button>
                );
              })()}
            {!readOnly && c.label !== "Chữ ký" && (
              <label className={s.addHere}>
                <Plus size={14} />
                <select
                  aria-label={"Thêm sau " + c.label}
                  value=""
                  className="bg-transparent"
                  onChange={(e) => {
                    const kind = e.target.value,
                      last = c.ids.at(-1);
                    if (kind === "Ảnh") image(last);
                    else if (kind === "Bảng") table(last);
                    else add(kind, i + 1);
                  }}
                >
                  <option value="">Thêm sau mục này…</option>
                  {["Điều khoản", "Phụ lục", "Mục lục", "Ảnh", "Bảng"].map((x) => (
                    <option key={x}>{x}</option>
                  ))}
                </select>
              </label>
            )}
          </section>
        );
      })}
      {!readOnly && (
        <select className={ui.field} aria-label="Thêm mục" value="" onChange={(e) => add(e.target.value)}>
          <option value="">Thêm mục…</option>
          {["Điều khoản", "Định nghĩa", "Phụ lục", "Mục lục"].map((x) => (
            <option key={x}>{x}</option>
          ))}
        </select>
      )}
    </fieldset>
  );
}
