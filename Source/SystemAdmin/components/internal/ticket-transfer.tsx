"use client";

import { useState } from "react";
import { ArrowRightLeft, Loader2 } from "lucide-react";

import { Button } from "@/components/ui/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { Label } from "@/components/ui/label";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { toast } from "@/components/ui/sonner";
import { Textarea } from "@/components/ui/textarea";
import { ticketApi, type TicketDto, type TicketTransferTargetDto } from "@/services/internal-ticket-api";
import { MAX_NOTE_LENGTH } from "../../../Shared/note-limits";

/** The department head passes on a ticket the customer sent to the wrong department. */
export default function TicketTransfer({
  ticket,
  staysVisible,
  onTransferred,
}: {
  ticket: TicketDto;
  /** Ban Giám Đốc still sees it afterwards. */ staysVisible?: boolean;
  onTransferred: () => void;
}) {
  const [open, setOpen] = useState(false);
  const [targets, setTargets] = useState<TicketTransferTargetDto[] | null>(null);
  const [departmentId, setDepartmentId] = useState("");
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const target = targets?.find((t) => String(t.departmentId) === departmentId);

  const start = async () => {
    setOpen(true);
    setTargets(null);
    setReason("");
    setDepartmentId("");
    try {
      const rows = await ticketApi.getTransferTargets(ticket.ticketSupportId);
      setTargets(rows);
      const ready = rows.filter((t) => t.headName);
      if (ready.length === 1) setDepartmentId(String(ready[0].departmentId));
    } catch (err) {
      setOpen(false);
      toast.error(err instanceof Error ? err.message : "Không tải được danh sách phòng ban.");
    }
  };

  const submit = async () => {
    if (!target) return;
    setBusy(true);
    try {
      await ticketApi.transfer(ticket.ticketSupportId, { departmentId: target.departmentId, reason: reason.trim() });
      toast.success(
        `Đã chuyển sang ${target.departmentName}. Trưởng phòng ${target.headName} và khách hàng đã được thông báo.`,
      );
      setOpen(false);
      onTransferred();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Không chuyển được yêu cầu.");
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <div className="flex flex-wrap items-center justify-between gap-3 rounded-xl border bg-card p-4 shadow-xs">
        <div className="space-y-0.5">
          <p className="text-sm font-semibold text-foreground">Khách hàng gửi nhầm phòng ban?</p>
          <p className="text-xs text-muted-foreground">
            Chuyển yêu cầu sang phòng phụ trách. Trưởng phòng mới và khách hàng đều nhận thông báo.
          </p>
        </div>
        <Button type="button" variant="outline" className="gap-2" onClick={() => void start()}>
          <ArrowRightLeft className="size-4" />
          Chuyển phòng ban
        </Button>
      </div>

      <Dialog
        open={open}
        onOpenChange={(v) => {
          if (!busy) setOpen(v);
        }}
      >
        <DialogContent className="sm:max-w-lg">
          <DialogHeader>
            <DialogTitle>Chuyển phòng ban</DialogTitle>
            <DialogDescription>
              Yêu cầu {ticket.ticketCode} đang ở {ticket.department}. Sau khi chuyển,{" "}
              {staysVisible ? "phòng này" : "phòng bạn"} không còn xem được yêu cầu này.
            </DialogDescription>
          </DialogHeader>
          <div className="space-y-4">
            <div className="space-y-2">
              <Label htmlFor="transfer-department">Chuyển sang phòng *</Label>
              <Select value={departmentId} onValueChange={setDepartmentId} disabled={busy || !targets}>
                <SelectTrigger id="transfer-department" className="w-full">
                  <SelectValue placeholder={targets ? "Chọn phòng ban" : "Đang tải…"} />
                </SelectTrigger>
                <SelectContent>
                  {targets?.map((t) => (
                    <SelectItem key={t.departmentId} value={String(t.departmentId)} disabled={!t.headName}>
                      {t.departmentName} — {t.headName ? `Trưởng phòng: ${t.headName}` : "chưa có Trưởng phòng"}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
            <div className="space-y-2">
              <Label htmlFor="transfer-reason">Lý do chuyển * (khách hàng sẽ đọc được)</Label>
              <Textarea
                id="transfer-reason"
                value={reason}
                onChange={(e) => setReason(e.target.value)}
                disabled={busy}
                maxLength={MAX_NOTE_LENGTH}
                placeholder="Lý do chuyển yêu cầu"
                className="min-h-24"
              />
            </div>
          </div>
          <DialogFooter>
            <Button type="button" variant="outline" disabled={busy} onClick={() => setOpen(false)}>
              Hủy
            </Button>
            <Button type="button" disabled={busy || !target || reason.trim().length < 5} onClick={() => void submit()}>
              {busy && <Loader2 className="size-4 animate-spin" />}
              {busy ? "Đang chuyển…" : "Chuyển yêu cầu"}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </>
  );
}
