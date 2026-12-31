"use client";
import { useRef, useState } from "react";
import { X } from "lucide-react";
import { Button } from "@/components/ui/button";
import { dragColumn, dragRow, resizeUi } from "./table-resize";

/** A table added in the editor. `widths`: percent per column as dragged; `heights`: row heights in screen pixels (0: by content). */
export type AddedTable = {
  id: string;
  afterBlockId: string;
  borders: boolean;
  order?: number;
  rows: { text: string; colSpan: number }[][];
  widths?: number[];
  heights?: number[];
};
const empty = () => ({ text: "", colSpan: 1 });
export function createTable(afterBlockId: string, rows: number, columns: number): AddedTable {
  return {
    id: crypto.randomUUID(),
    afterBlockId,
    borders: true,
    rows: Array.from({ length: rows }, () => Array.from({ length: columns }, empty)),
  };
}

/** Removes grid column `position` from every row: a merged cell over it gets narrower, a plain cell goes. */
function withoutColumn(rows: AddedTable["rows"], position: number) {
  return rows.map((row) => {
    let at = 0;
    return row.flatMap((item) => {
      const start = at;
      at += item.colSpan;
      if (position < start || position >= start + item.colSpan) return [item];
      return item.colSpan > 1 ? [{ ...item, colSpan: item.colSpan - 1 }] : [];
    });
  });
}

export default function WordTableEditor({
  table,
  disabled,
  onChange,
  onDelete,
}: {
  table: AddedTable;
  disabled: boolean;
  onChange: (value: AddedTable) => void;
  onDelete: () => void;
}) {
  const [selected, setSelected] = useState<[number, number]>([0, 0]);
  const [liveWidths, setLiveWidths] = useState<number[] | null>(null);
  const [liveHeight, setLiveHeight] = useState<{ row: number; px: number } | null>(null);
  const heads = useRef<(HTMLTableCellElement | null)[]>([]);
  const trs = useRef<(HTMLTableRowElement | null)[]>([]);
  const [r, c] = selected;
  const cell = table.rows[r]?.[c];
  const columns = table.rows[0].reduce((n, item) => n + item.colSpan, 0);
  const widths = liveWidths ?? table.widths ?? Array.from({ length: columns }, () => 100 / columns);
  function change(mutator: (rows: AddedTable["rows"]) => void, patch: Partial<AddedTable> = {}) {
    const rows = table.rows.map((row) => row.map((item) => ({ ...item })));
    mutator(rows);
    onChange({ ...table, ...patch, rows });
  }
  /** Where the selected cell starts in the grid. */
  const position = table.rows[r]?.slice(0, c).reduce((n, item) => n + item.colSpan, 0) ?? 0;
  function removeColumn(at: number) {
    if (columns <= 1) return;
    onChange({ ...table, rows: withoutColumn(table.rows, at), widths: table.widths?.filter((_, i) => i !== at) });
    setSelected([0, 0]);
  }
  function removeRow(at: number) {
    if (table.rows.length <= 1) return;
    change((rows) => rows.splice(at, 1), { heights: table.heights?.filter((_, i) => i !== at) });
    setSelected([0, 0]);
  }
  return (
    <fieldset
      disabled={disabled}
      className="my-4 rounded border border-blue-200 p-3"
      style={{ fontFamily: "sans-serif", fontSize: 13 }}
    >
      <legend>
        Bảng mới · {table.rows.length} hàng × {columns} cột
      </legend>
      <div className="mb-3 flex flex-wrap gap-2">
        <Button
          type="button"
          size="sm"
          variant="outline"
          disabled={table.rows.length >= 50}
          onClick={() => {
            change((rows) => rows.splice(r + 1, 0, Array.from({ length: columns }, empty)), {
              heights: table.heights && [...table.heights.slice(0, r + 1), 0, ...table.heights.slice(r + 1)],
            });
            setSelected([r + 1, 0]);
          }}
        >
          Thêm hàng dưới
        </Button>
        <Button
          type="button"
          size="sm"
          variant="outline"
          disabled={table.rows.length <= 1}
          onClick={() => removeRow(r)}
        >
          Xóa hàng chọn
        </Button>
        <Button
          type="button"
          size="sm"
          variant="outline"
          disabled={columns >= 12}
          onClick={() => change((rows) => rows.forEach((row) => row.push(empty())), { widths: undefined })}
        >
          Thêm cột cuối
        </Button>
        <Button
          type="button"
          size="sm"
          variant="outline"
          disabled={columns <= 1}
          onClick={() => removeColumn(position)}
        >
          Xóa cột chọn
        </Button>
        <Button
          type="button"
          size="sm"
          variant="outline"
          disabled={!cell || c >= table.rows[r].length - 1}
          onClick={() =>
            change((rows) => {
              const next = rows[r][c + 1];
              rows[r][c].colSpan += next.colSpan;
              rows[r][c].text = [rows[r][c].text, next.text].filter(Boolean).join("\n");
              rows[r].splice(c + 1, 1);
            })
          }
        >
          Gộp với ô bên phải
        </Button>
        <Button
          type="button"
          size="sm"
          variant="outline"
          disabled={!cell || cell.colSpan <= 1}
          onClick={() =>
            change((rows) => {
              const count = rows[r][c].colSpan;
              rows[r][c].colSpan = 1;
              rows[r].splice(c + 1, 0, ...Array.from({ length: count - 1 }, empty));
            })
          }
        >
          Tách ô
        </Button>
        <label>
          <input
            type="checkbox"
            checked={table.borders}
            onChange={(e) => onChange({ ...table, borders: e.target.checked })}
          />{" "}
          Có viền khi in
        </label>
        <Button type="button" size="sm" variant="outline" onClick={onDelete}>
          Xóa bảng mới
        </Button>
      </div>
      <div className="mb-2 flex flex-wrap items-center gap-2">
        <span>
          Ô chọn: hàng {r + 1}, ô {c + 1}. Kéo mép cột hoặc mép dưới hàng để đổi kích thước.
        </span>
      </div>
      <div className="overflow-auto">
        <table className="w-full table-fixed border-collapse">
          <colgroup>
            {widths.map((w, i) => (
              <col key={i} style={{ width: w + "%" }} />
            ))}
            <col style={{ width: "2rem" }} />
          </colgroup>
          <thead>
            <tr>
              {widths.map((_, i) => (
                <th
                  key={i}
                  ref={(el) => {
                    heads.current[i] = el;
                  }}
                  className="relative h-6 p-0 text-center font-normal"
                >
                  <button
                    type="button"
                    className={resizeUi.remove}
                    disabled={columns <= 1}
                    title="Xóa cột"
                    aria-label={`Xóa cột ${i + 1} của bảng mới`}
                    onClick={() => removeColumn(i)}
                  >
                    <X size={12} />
                  </button>
                  {i < columns - 1 && (
                    <span
                      role="separator"
                      aria-orientation="vertical"
                      aria-label={`Kéo để đổi độ rộng cột ${i + 1}`}
                      title="Kéo để đổi độ rộng cột"
                      className={resizeUi.columnHandle}
                      onPointerDown={(e) =>
                        dragColumn(e, heads.current.slice(0, columns), i, setLiveWidths, (next) => {
                          setLiveWidths(null);
                          onChange({ ...table, widths: next });
                        })
                      }
                    />
                  )}
                </th>
              ))}
              <th />
            </tr>
          </thead>
          <tbody>
            {table.rows.map((row, ri) => {
              const height = liveHeight?.row === ri ? liveHeight.px : table.heights?.[ri] || undefined;
              return (
                <tr
                  key={ri}
                  ref={(el) => {
                    trs.current[ri] = el;
                  }}
                  style={height ? { height } : undefined}
                >
                  {row.map((item, ci) => (
                    <td
                      key={ci}
                      colSpan={item.colSpan}
                      style={{
                        border: table.borders ? "1px solid #64748b" : "1px dashed #d1d5db",
                        padding: 6,
                        background: r === ri && c === ci ? "#eff6ff" : "white",
                        verticalAlign: "top",
                      }}
                    >
                      <textarea
                        aria-label={`Bảng mới hàng ${ri + 1} ô ${ci + 1}`}
                        value={item.text}
                        maxLength={20000}
                        rows={2}
                        className="w-full"
                        onFocus={() => setSelected([ri, ci])}
                        onChange={(e) =>
                          change((rows) => {
                            rows[ri][ci].text = e.target.value;
                          })
                        }
                      />
                    </td>
                  ))}
                  <td className="relative align-middle text-center">
                    <button
                      type="button"
                      className={resizeUi.remove}
                      disabled={table.rows.length <= 1}
                      title="Xóa hàng"
                      aria-label={`Xóa hàng ${ri + 1} của bảng mới`}
                      onClick={() => removeRow(ri)}
                    >
                      <X size={12} />
                    </button>
                    <span
                      role="separator"
                      aria-orientation="horizontal"
                      aria-label={`Kéo để đổi chiều cao hàng ${ri + 1}`}
                      title="Kéo để đổi chiều cao hàng"
                      className={resizeUi.rowHandle}
                      onPointerDown={(e) =>
                        dragRow(
                          e,
                          trs.current[ri],
                          (px) => setLiveHeight({ row: ri, px }),
                          (px) => {
                            setLiveHeight(null);
                            const heights = Array.from(
                              { length: table.rows.length },
                              (_, i) => table.heights?.[i] ?? 0,
                            );
                            heights[ri] = px;
                            onChange({ ...table, heights });
                          },
                        )
                      }
                    />
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      {!table.borders && <p>Đường chấm chỉ giúp chọn ô khi chỉnh sửa, không xuất hiện trong bản in.</p>}
    </fieldset>
  );
}
