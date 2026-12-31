"use client";

import { useState } from "react";
import { CheckCircle2, Loader2, UserPlus } from "lucide-react";

import { StatusBadge } from "@/components/signed-scans/status-badge";
import type { StatusTone } from "@/components/signed-scans/format";
import { Button } from "@/components/ui/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { toast } from "@/components/ui/sonner";
import { dateTime } from "@/services/internal-api";
import { directorTicketApi, TicketPriority, TicketStatus, type TicketDto } from "@/services/internal-ticket-api";

/** What the two ticket screens of Ban Giám Đốc share: labels, badges and the delete dialog. */
/** The one step that comes next on the information page: assign, then report the result. Going back is on the result page. */
export function TicketNextStep({
  status,
  staff,
  onOpen,
}: {
  status: string;
  staff?: boolean;
  onOpen: (tab: "assign" | "resolve") => void;
}) {
  const assign = !staff && status === TicketStatus.Open;
  const Icon = assign ? UserPlus : CheckCircle2;
  const label = assign
    ? "Phân công xử lý"
    : status === TicketStatus.Resolved
      ? "Xem báo cáo kết quả"
      : staff
        ? "Báo cáo kết quả xử lý"
        : status === TicketStatus.PendingHeadApproval
          ? "Duyệt & báo kết quả"
          : "Báo kết quả cho khách";
  return (
    <Button
      type="button"
      variant={status === TicketStatus.Resolved ? "outline" : "default"}
      className="shrink-0 gap-1.5"
      onClick={() => onOpen(assign ? "assign" : "resolve")}
    >
      <Icon className="size-4" />
      {label}
    </Button>
  );
}

/** The assign and result screens are the department heads' own. */
export const ticketTaskHref = (id: number, tab: "assign" | "resolve") => `/workspace/support-tickets/${id}?tab=${tab}`;

const STATUS: Record<string, [label: string, tone: StatusTone]> = {
  [TicketStatus.Open]: ["Chờ tiếp nhận", "pending"],
  [TicketStatus.InProgress]: ["Đang xử lý", "info"],
  [TicketStatus.PendingHeadApproval]: ["Chờ duyệt kết quả", "pending"],
  [TicketStatus.Resolved]: ["Đã xử lý", "success"],
};
const PRIORITY: Record<string, [label: string, tone: StatusTone]> = {
  [TicketPriority.Urgent]: ["Khẩn cấp", "danger"],
  [TicketPriority.High]: ["Cao", "pending"],
  [TicketPriority.Medium]: ["Bình thường", "neutral"],
  [TicketPriority.Low]: ["Thấp", "neutral"],
};
const options = (all: string, of: Record<string, [string, StatusTone]>) => [
  { label: all, value: "All" },
  ...Object.entries(of).map(([value, [label]]) => ({ label, value })),
];
export const STATUS_OPTIONS = options("Tất cả trạng thái", STATUS);
export const PRIORITY_OPTIONS = options("Tất cả độ ưu tiên", PRIORITY);

export function TicketStatusBadge({ status }: { status: string }) {
  const [label, tone] = STATUS[status] ?? STATUS[TicketStatus.Open];
  return <StatusBadge tone={tone}>{label}</StatusBadge>;
}

/** `named`: outside a column titled "Độ ưu tiên" the badge says what it is. */
export function TicketPriorityBadge({ priority, named }: { priority: string; named?: boolean }) {
  const [label, tone] = PRIORITY[priority] ?? PRIORITY[TicketPriority.Medium];
  return <StatusBadge tone={tone}>{named ? `Ưu tiên: ${label.toLowerCase()}` : label}</StatusBadge>;
}

/** The same "16:30 02/12/2026" as every other screen. */
export const ticketTime = (value?: string | null) =>
  value && !Number.isNaN(new Date(value).getTime()) ? dateTime(value) : "—";

/** Confirms, then deletes the ticket for everyone. Open while `ticket` is set. */
export function DeleteTicketDialog({
  ticket,
  onClose,
  onDeleted,
}: {
  ticket: TicketDto | null;
  onClose: () => void;
  onDeleted: (ticket: TicketDto) => void;
}) {
  const [busy, setBusy] = useState(false);

  const submit = async () => {
    if (!ticket) return;
    setBusy(true);
    try {
      await directorTicketApi.remove(ticket.ticketSupportId);
      toast.success(`Đã xóa yêu cầu ${ticket.ticketCode}.`);
      onClose();
      onDeleted(ticket);
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Không xóa được yêu cầu.");
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog
      open={ticket !== null}
      onOpenChange={(open) => {
        if (!open && !busy) onClose();
      }}
    >
      <DialogContent className="sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>Xóa yêu cầu {ticket?.ticketCode}?</DialogTitle>
          <DialogDescription>
            “{ticket?.ticketSubject}”. Khách hàng, trưởng phòng và nhân viên sẽ không còn thấy yêu cầu này. Khách hàng
            không nhận được thông báo.
          </DialogDescription>
        </DialogHeader>
        <DialogFooter>
          <Button type="button" variant="outline" disabled={busy} onClick={onClose}>
            Hủy
          </Button>
          <Button type="button" variant="destructive" disabled={busy} onClick={() => void submit()}>
            {busy && <Loader2 className="size-4 animate-spin" />}
            {busy ? "Đang xóa…" : "Xóa yêu cầu"}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
