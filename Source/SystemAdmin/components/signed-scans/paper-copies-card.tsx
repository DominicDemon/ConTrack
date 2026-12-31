"use client";

import { useId, useState } from "react";
import { Files, Loader2, Plus, X } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import type { PaperCopies, PaperItem } from "@/services/scans/signed-scans";
import { DateInput } from "@/components/ui/custom/date-input";
import { formatSignDate, paperCopyStatus, paperDaysLeft, paperDeadline, paperDueDate, vietnamToday } from "./format";
import { StatusBadge } from "./status-badge";

/** Copies returned out of those the customer must return, the status in words, and the deadline warning. */
export function PaperCopiesStatus({ copies }: { copies: PaperCopies | null }) {
  const status = paperCopyStatus(copies);
  const deadline = paperDeadline(copies);
  return (
    <span className="inline-flex flex-wrap items-center gap-2">
      {copies && (
        <span className="tabular-nums">
          {copies.returned}/{copies.expectedReturn}
        </span>
      )}
      <StatusBadge tone={status.tone}>{status.label}</StatusBadge>
      {deadline && <StatusBadge tone={deadline.tone}>{deadline.label}</StatusBadge>}
    </span>
  );
}

const NEW_ITEM: PaperItem = { name: "", sent: 1, expectedReturn: 1, returned: 0 };

/** How many paper copies were printed, sent to the customer and returned signed (totals so far), with the papers sent along. */
export function PaperCopiesCard({
  copies,
  canEdit,
  onSubmit,
}: {
  copies: PaperCopies | null;
  canEdit: boolean;
  /** Resolves true when the numbers were saved. */
  onSubmit: (copies: PaperCopies) => Promise<boolean>;
}) {
  const [form, setForm] = useState<PaperCopies>(() => ({
    ...(copies ?? {
      printed: 2,
      expectedReturn: 1,
      sent: 0,
      sentDate: null,
      returned: 0,
      returnedDate: null,
      returnDays: 7,
      items: null,
    }),
    items: copies?.items ?? [],
  }));
  const [saving, setSaving] = useState(false);
  const id = useId();
  const status = paperCopyStatus(copies);
  const due = paperDueDate(copies);
  const daysLeft = paperDaysLeft(copies);
  const items = form.items ?? [];
  const setItem = (index: number, item: PaperItem | null) =>
    setForm({
      ...form,
      items: item ? items.map((old, i) => (i === index ? item : old)) : items.filter((_, i) => i !== index),
    });

  const number = (
    key: "printed" | "expectedReturn" | "sent" | "returned" | "returnDays",
    label: string,
    min: number,
    max?: number,
  ) => (
    <div className="space-y-2">
      <Label htmlFor={`${id}-${key}`}>{label}</Label>
      <Input
        id={`${id}-${key}`}
        type="number"
        required
        min={min}
        max={max}
        step={1}
        value={Number.isNaN(form[key]) ? "" : form[key]}
        onChange={(event) => setForm({ ...form, [key]: event.target.valueAsNumber })}
      />
    </div>
  );
  const date = (key: "sentDate" | "returnedDate", label: string, min?: string) => (
    <div className="space-y-2">
      <Label htmlFor={`${id}-${key}`}>{label}</Label>
      <DateInput
        id={`${id}-${key}`}
        value={form[key] ?? ""}
        min={min}
        max={vietnamToday()}
        disabled={!canEdit || saving}
        onChange={(iso) => setForm({ ...form, [key]: iso || null })}
      />
    </div>
  );
  const itemNumber = (index: number, key: "sent" | "expectedReturn" | "returned", label: string, max?: number) => {
    const item = items[index];
    return (
      <Input
        type="number"
        required
        min={0}
        max={max}
        step={1}
        aria-label={`${label} – ${item.name || `chứng từ ${index + 1}`}`}
        value={Number.isNaN(item[key]) ? "" : item[key]}
        onChange={(event) => setItem(index, { ...item, [key]: event.target.valueAsNumber })}
      />
    );
  };

  return (
    <Card>
      <CardHeader>
        <CardTitle className="flex flex-wrap items-center gap-2">
          <Files className="size-5 text-primary" />
          Bản giấy gửi khách
          <StatusBadge tone={status.tone}>{status.label}</StatusBadge>
        </CardTitle>
      </CardHeader>
      <CardContent>
        <form
          className="space-y-5"
          onSubmit={async (event) => {
            event.preventDefault();
            setSaving(true);
            await onSubmit({ ...form, items: items.length ? items : null });
            setSaving(false);
          }}
        >
          <fieldset disabled={!canEdit || saving} className="space-y-5">
            <div className="grid gap-4 sm:grid-cols-2">
              {number("printed", "Số bản in", 1)}
              {number("expectedReturn", "Số bản khách gửi lại", 0, form.printed || undefined)}
              {number("sent", "Đã gửi khách (bản)", 0, form.printed || undefined)}
              {date("sentDate", "Ngày gửi")}
              {number("returned", "Đã nhận lại (tổng số bản)", 0, form.sent || 0)}
              {date("returnedDate", "Ngày nhận lại gần nhất", form.sentDate ?? undefined)}
              {number("returnDays", "Dự kiến nhận lại sau (ngày)", 1, 365)}
            </div>

            <div className="space-y-3">
              <p className="text-sm font-medium">Chứng từ đi kèm</p>
              {items.length === 0 ? (
                <p className="text-sm text-muted-foreground">Chưa có chứng từ đi kèm (hóa đơn, giấy ủy quyền…).</p>
              ) : (
                <div className="space-y-2">
                  <div className="hidden grid-cols-[minmax(0,1fr)_6rem_6rem_6rem_2rem] gap-2 text-xs text-muted-foreground sm:grid">
                    <span>Tên chứng từ</span>
                    <span>Số bản gửi</span>
                    <span>Cần nhận lại</span>
                    <span>Đã nhận lại</span>
                  </div>
                  {items.map((item, index) => (
                    <div
                      key={index}
                      className="grid grid-cols-3 gap-2 sm:grid-cols-[minmax(0,1fr)_6rem_6rem_6rem_2rem]"
                    >
                      <Input
                        required
                        maxLength={200}
                        aria-label={`Tên chứng từ ${index + 1}`}
                        placeholder="Tên chứng từ"
                        className="col-span-3 sm:col-span-1"
                        value={item.name}
                        onChange={(event) => setItem(index, { ...item, name: event.target.value })}
                      />
                      {itemNumber(index, "sent", "Số bản gửi")}
                      {itemNumber(index, "expectedReturn", "Cần nhận lại", item.sent || 0)}
                      {itemNumber(index, "returned", "Đã nhận lại", item.sent || 0)}
                      {canEdit && (
                        <Button
                          type="button"
                          variant="ghost"
                          size="icon-sm"
                          aria-label={`Xóa chứng từ ${item.name || index + 1}`}
                          onClick={() => setItem(index, null)}
                        >
                          <X aria-hidden="true" />
                        </Button>
                      )}
                    </div>
                  ))}
                </div>
              )}
              {canEdit && (
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  onClick={() => setForm({ ...form, items: [...items, NEW_ITEM] })}
                >
                  <Plus aria-hidden="true" />
                  Thêm chứng từ
                </Button>
              )}
            </div>
          </fieldset>
          <div className="flex flex-wrap items-center justify-between gap-3">
            <p className="text-sm text-muted-foreground">
              {copies
                ? `Khách đang giữ ${copies.sent - copies.returned} bản hợp đồng.`
                : "Hợp đồng này chưa được theo dõi bản giấy."}
              {due && daysLeft !== null && (
                <span className={daysLeft < 0 ? "font-medium text-destructive" : undefined}>
                  {" "}
                  Hạn nhận lại {formatSignDate(due)}
                  {daysLeft < 0
                    ? ` – đã quá ${-daysLeft} ngày.`
                    : daysLeft === 0
                      ? " – hôm nay."
                      : ` – còn ${daysLeft} ngày.`}
                </span>
              )}
            </p>
            {canEdit && (
              <Button type="submit" disabled={saving}>
                {saving && <Loader2 className="size-4 animate-spin" />}
                Lưu số bản giấy
              </Button>
            )}
          </div>
        </form>
      </CardContent>
    </Card>
  );
}
