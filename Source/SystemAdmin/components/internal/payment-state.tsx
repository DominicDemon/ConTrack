"use client";
import { useState } from "react";
import { internalApi } from "@/services/internal-api";
import { DateInput } from "@/components/ui/custom/date-input";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "./workspace.module.css";
import { MAX_NOTE_LENGTH } from "../../../Shared/note-limits";

/** State of an installment or of a whole contract, as the API gives it. */
export const paymentStates: Record<string, string> = {
  OVERDUE: "Quá hạn",
  DUE_SOON: "Sắp đến hạn",
  WAITING_HANDOVER: "Chờ bàn giao",
  NOT_DUE: "Chưa đến hạn",
  NO_DATE: "Chưa xác định hạn",
  PAID: "Đã thanh toán",
  COLLECTED: "Đã thu đủ",
  NO_SCHEDULE: "Chưa có lịch thanh toán",
};

/** "2026-12-15" to "15/12/2026". */
export const dayText = (value: string | null | undefined) => (value ? value.split("-").reverse().join("/") : "—");

export function PaymentStateBadge({ state, daysOverdue = 0 }: { state: string; daysOverdue?: number }) {
  const tone =
    state === "OVERDUE"
      ? s.danger
      : state === "DUE_SOON" || state === "WAITING_HANDOVER"
        ? s.warning
        : state === "PAID" || state === "COLLECTED"
          ? s.good
          : "";
  return (
    <span className={`${s.badge} ${tone}`}>
      {state === "OVERDUE" && daysOverdue ? `Quá hạn ${daysOverdue} ngày` : (paymentStates[state] ?? state)}
    </span>
  );
}

/** Marks one installment as collected, in two steps: it cannot be undone and the Sale is told. Hành chính only. */
export function ConfirmPayment({
  documentId,
  versionId,
  installmentId,
  onSaved,
}: {
  documentId: string;
  versionId: string;
  installmentId: string;
  onSaved: () => void;
}) {
  const [open, setOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  async function confirm() {
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      await internalApi(
        `/signed-contracts/${documentId}/versions/${versionId}/payments/${installmentId}/confirm`,
        "POST",
      );
      setOpen(false);
      onSaved();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  if (!open)
    return (
      <button
        type="button"
        className={ui.secondaryButton}
        onClick={() => {
          setError("");
          setOpen(true);
        }}
      >
        Xác nhận thanh toán
      </button>
    );
  return (
    <div className="grid gap-3 rounded-md border border-border p-3">
      <p className="text-sm">Đã đối chiếu và nhận đủ tiền của đợt này? Xác nhận rồi sẽ không hoàn tác được.</p>
      {error && (
        <p role="alert" className={ui.error}>
          {error}
        </p>
      )}
      <div className="flex flex-wrap justify-end gap-2">
        <button type="button" className={ui.secondaryButton} disabled={busy} onClick={() => setOpen(false)}>
          Hủy
        </button>
        <button type="button" className={ui.primaryButton} disabled={busy} onClick={() => void confirm()}>
          {busy ? "Đang xác nhận…" : "Xác nhận và báo Sale"}
        </button>
      </div>
    </div>
  );
}

/** Today in Vietnam, as the server counts it. */
const today = () => new Date(Date.now() + 7 * 3_600_000).toISOString().slice(0, 10);

/** The one handover (acceptance) date of a signed contract; changing a recorded date needs a reason. Hành chính only. */
export function HandoverForm({
  documentId,
  versionId,
  current,
  signedOn,
  onSaved,
}: {
  documentId: string;
  versionId: string;
  current: string | null;
  signedOn?: string | null;
  onSaved: () => void | Promise<void>;
}) {
  const [open, setOpen] = useState(false);
  const [date, setDate] = useState("");
  const [note, setNote] = useState("");
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const start = () => {
    setDate(current ?? "");
    setNote("");
    setReason("");
    setError("");
    setOpen(true);
  };
  async function save() {
    if (busy) return;
    setBusy(true);
    setError("");
    try {
      await internalApi(`/signed-contracts/${documentId}/versions/${versionId}/handover`, "PUT", {
        date,
        note,
        reason: current ? reason : null,
        previous: current,
      });
      await onSaved();
      setOpen(false);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  if (!open)
    return (
      <button type="button" className={ui.secondaryButton} onClick={start}>
        {current ? "Sửa ngày bàn giao" : "Ghi nhận bàn giao/nghiệm thu"}
      </button>
    );
  return (
    <form
      className="grid gap-3 rounded-md border border-border p-3"
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
    >
      <label className="grid gap-1 text-sm">
        Ngày bàn giao/nghiệm thu *
        <DateInput
          required
          className={ui.field}
          value={date}
          min={signedOn ?? undefined}
          max={today()}
          disabled={busy}
          onChange={setDate}
        />
      </label>
      {current && (
        <label className="grid gap-1 text-sm">
          Lý do sửa *
          <input
            required
            maxLength={MAX_NOTE_LENGTH}
            className={ui.field}
            value={reason}
            disabled={busy}
            onChange={(e) => setReason(e.target.value)}
          />
        </label>
      )}
      <label className="grid gap-1 text-sm">
        Ghi chú
        <textarea
          maxLength={MAX_NOTE_LENGTH}
          rows={2}
          className={ui.field}
          value={note}
          disabled={busy}
          onChange={(e) => setNote(e.target.value)}
        />
      </label>
      <p className={`${s.muted} text-sm`}>
        Hạn của các đợt tính từ ngày bàn giao sẽ được tính lại theo ngày này. Đợt đã thanh toán giữ nguyên trạng thái.
      </p>
      {error && (
        <p role="alert" className={ui.error}>
          {error}
        </p>
      )}
      <div className="flex flex-wrap justify-end gap-2">
        <button type="button" className={ui.secondaryButton} disabled={busy} onClick={() => setOpen(false)}>
          Hủy
        </button>
        <button
          type="submit"
          className={ui.primaryButton}
          disabled={busy || !date || date === current || (!!current && !reason.trim())}
        >
          {busy ? "Đang lưu…" : "Lưu ngày bàn giao"}
        </button>
      </div>
    </form>
  );
}
