"use client";
import { useState } from "react";
import { RotateCcw } from "lucide-react";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import { toast } from "@/components/ui/sonner";
import { customerTicketApi } from "@/services/portal-ticket-api";
import type { TicketDto } from "@/services/ticket-api";
import { MAX_NOTE_LENGTH } from "../../../Shared/note-limits";

/** Footer of a closed ticket: the customer can read the history, or reopen it with a reason when the problem is not solved. */
export default function TicketReopen({
  ticketId,
  onReopened,
}: {
  ticketId: number;
  onReopened: (ticket: TicketDto) => void;
}) {
  const [open, setOpen] = useState(false);
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const submit = async () => {
    if (reason.trim().length < 5) {
      toast.warning("Cho biết lý do mở lại (ít nhất 5 ký tự).");
      return;
    }
    setBusy(true);
    try {
      onReopened(await customerTicketApi.reopen(ticketId, reason.trim()));
      toast.success("Đã mở lại yêu cầu. Bộ phận hỗ trợ sẽ xử lý tiếp.");
      setOpen(false);
      setReason("");
    } catch (e) {
      toast.error((e as Error).message || "Không mở lại được yêu cầu.");
    } finally {
      setBusy(false);
    }
  };
  return (
    <section className={ui.card} style={{ padding: 16, fontSize: 14 }}>
      <div className="flex flex-wrap items-center justify-between gap-3">
        <span>Yêu cầu đã đóng. Vấn đề vẫn chưa được giải quyết?</span>
        {!open && (
          <button type="button" className={ui.secondaryButton} onClick={() => setOpen(true)}>
            <RotateCcw size={16} />
            Mở lại yêu cầu
          </button>
        )}
      </div>
      {open && (
        <div className="mt-3 grid gap-2">
          <label htmlFor="reopen-reason" className="font-medium">
            Vấn đề còn tồn tại là gì?
          </label>
          <textarea
            id="reopen-reason"
            className={`${ui.field} min-h-20`}
            maxLength={MAX_NOTE_LENGTH}
            value={reason}
            disabled={busy}
            placeholder="Lý do mở lại yêu cầu"
            onChange={(e) => setReason(e.target.value)}
          />
          <div className="flex justify-end gap-2">
            <button type="button" className={ui.secondaryButton} disabled={busy} onClick={() => setOpen(false)}>
              Hủy
            </button>
            <button type="button" className={ui.primaryButton} disabled={busy} onClick={() => void submit()}>
              {busy ? "Đang gửi…" : "Mở lại yêu cầu"}
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
