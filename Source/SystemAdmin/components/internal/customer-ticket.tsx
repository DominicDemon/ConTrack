"use client";

import { useState } from "react";
import { CheckCircle2, Loader2, UserPlus } from "lucide-react";

import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { toast } from "@/components/ui/sonner";
import { cn } from "@/lib/utils";
import { directorTicketApi, TicketPriority, TicketStatus, type TicketDto } from "@/services/internal-ticket-api";

/** What the two ticket screens of Ban Giám Đốc share: labels, badges and the delete dialog. */
/** The one step that comes next on the information page: assign, then report the result. Going back is on the result page. */
export function TicketNextStep({ status, staff, onOpen }: { status: string; staff?: boolean; onOpen: (tab: "assign" | "resolve") => void }) {
  const assign = !staff && status === TicketStatus.Open;
  const Icon = assign ? UserPlus : CheckCircle2;
  const label = assign ? "Phân công xử lý" : status === TicketStatus.Resolved ? "Xem báo cáo kết quả"
    : staff ? "Báo cáo kết quả xử lý" : status === TicketStatus.PendingHeadApproval ? "Duyệt & báo kết quả" : "Báo kết quả cho khách";
  return <Button type="button" size="sm" variant={status === TicketStatus.Resolved ? "outline" : "default"} className="shrink-0 gap-1.5" onClick={() => onOpen(assign ? "assign" : "resolve")}>
    <Icon className="size-4" />{label}</Button>;
}

/** The assign and result screens are the department heads' own. */
export const ticketTaskHref = (id: number, tab: "assign" | "resolve") => `/workspace/support-tickets/${id}?tab=${tab}`;

const STATUS: Record<string, [label: string, className: string]> = {
  [TicketStatus.Open]: ["Chờ tiếp nhận", "bg-amber-50 text-amber-700 border-amber-200 dark:bg-amber-500/10 dark:text-amber-400 dark:border-amber-500/20"],
  [TicketStatus.InProgress]: ["Đang xử lý", "bg-cyan-50 text-cyan-700 border-cyan-200 dark:bg-cyan-500/10 dark:text-cyan-400 dark:border-cyan-500/20"],
  [TicketStatus.PendingHeadApproval]: ["Chờ duyệt kết quả", "bg-violet-50 text-violet-700 border-violet-200 dark:bg-violet-500/10 dark:text-violet-400 dark:border-violet-500/20"],
  [TicketStatus.Resolved]: ["Đã xử lý", "bg-emerald-50 text-emerald-700 border-emerald-200 dark:bg-emerald-500/10 dark:text-emerald-400 dark:border-emerald-500/20"],
};
const PRIORITY: Record<string, [label: string, className: string]> = {
  [TicketPriority.Urgent]: ["Khẩn cấp", "bg-rose-50 text-rose-700 border-rose-200 dark:bg-rose-500/10 dark:text-rose-400 dark:border-rose-500/20"],
  [TicketPriority.High]: ["Cao", "bg-amber-50 text-amber-700 border-amber-200 dark:bg-amber-500/10 dark:text-amber-400 dark:border-amber-500/20"],
  [TicketPriority.Medium]: ["Bình thường", "bg-primary/10 text-primary border-primary/20"],
  [TicketPriority.Low]: ["Thấp", "bg-muted text-muted-foreground border-border"],
};
const options = (all: string, of: Record<string, [string, string]>) => [{ label: all, value: "All" }, ...Object.entries(of).map(([value, [label]]) => ({ label, value }))];
export const STATUS_OPTIONS = options("Tất cả trạng thái", STATUS);
export const PRIORITY_OPTIONS = options("Tất cả độ ưu tiên", PRIORITY);

export function TicketStatusBadge({ status }: { status: string }) {
  const [label, className] = STATUS[status] ?? STATUS[TicketStatus.Open];
  return <Badge variant="outline" className={cn("font-medium", className)}>{label}</Badge>;
}

export function TicketPriorityBadge({ priority }: { priority: string }) {
  const [label, className] = PRIORITY[priority] ?? PRIORITY[TicketPriority.Medium];
  return <Badge variant="outline" className={cn("font-medium", className)}>{label}</Badge>;
}

export const ticketTime = (value?: string | null) => {
  const date = value ? new Date(value) : null;
  return !date || Number.isNaN(date.getTime()) ? "—"
    : date.toLocaleString("vi-VN", { day: "2-digit", month: "2-digit", year: "numeric", hour: "2-digit", minute: "2-digit", hour12: false });
};

/** Confirms, then deletes the ticket for everyone. Open while `ticket` is set. */
export function DeleteTicketDialog({ ticket, onClose, onDeleted }: { ticket: TicketDto | null; onClose: () => void; onDeleted: (ticket: TicketDto) => void }) {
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
    <Dialog open={ticket !== null} onOpenChange={(open) => { if (!open && !busy) onClose(); }}>
      <DialogContent className="sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>Xóa yêu cầu {ticket?.ticketCode}?</DialogTitle>
          <DialogDescription>
            “{ticket?.ticketSubject}”. Khách hàng, trưởng phòng và nhân viên sẽ không còn thấy ticket này. Khách hàng không nhận được thông báo.
          </DialogDescription>
        </DialogHeader>
        <DialogFooter>
          <Button type="button" variant="outline" disabled={busy} onClick={onClose}>Hủy</Button>
          <Button type="button" variant="destructive" disabled={busy} onClick={() => void submit()}>
            {busy && <Loader2 className="size-4 animate-spin" />}
            {busy ? "Đang xóa…" : "Xóa yêu cầu"}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
