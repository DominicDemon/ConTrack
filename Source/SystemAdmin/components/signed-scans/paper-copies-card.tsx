"use client";

import { useId, useState } from "react";
import { Files, Loader2 } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import type { PaperCopies } from "@/services/scans/signed-scans";
import { DateInput } from "./date-input";
import { paperCopyStatus } from "./format";
import { StatusBadge } from "./status-badge";

/** Today in Vietnam (yyyy-mm-dd), as the server checks it. */
const today = () => new Date(Date.now() + 7 * 3600000).toISOString().slice(0, 10);

/** How many paper copies were printed, sent to the customer and returned signed (totals so far). */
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
  const [form, setForm] = useState<PaperCopies>(
    copies ?? { printed: 2, expectedReturn: 1, sent: 0, sentDate: null, returned: 0, returnedDate: null },
  );
  const [saving, setSaving] = useState(false);
  const id = useId();
  const status = paperCopyStatus(copies);

  const number = (key: "printed" | "expectedReturn" | "sent" | "returned", label: string, min: number, max?: number) => (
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
        max={today()}
        disabled={!canEdit || saving}
        onChange={(iso) => setForm({ ...form, [key]: iso || null })}
      />
    </div>
  );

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
            await onSubmit(form);
            setSaving(false);
          }}
        >
          <fieldset disabled={!canEdit || saving} className="grid gap-4 sm:grid-cols-2">
            {number("printed", "Số bản in", 1)}
            {number("expectedReturn", "Số bản khách gửi lại", 0, form.printed || undefined)}
            {number("sent", "Đã gửi khách (bản)", 0, form.printed || undefined)}
            {date("sentDate", "Ngày gửi")}
            {number("returned", "Đã nhận lại (tổng số bản)", 0, form.sent || 0)}
            {date("returnedDate", "Ngày nhận lại gần nhất", form.sentDate ?? undefined)}
          </fieldset>
          <div className="flex flex-wrap items-center justify-between gap-3">
            <p className="text-sm text-muted-foreground">
              {copies ? `Khách đang giữ ${copies.sent - copies.returned} bản.` : "Hợp đồng này chưa được theo dõi bản giấy."}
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
