import s from "@/components/internal/workspace.module.css";
import { TicketStatus } from "@/services/portal-ticket-api";

/** The customer sees three steps: waiting for a department head's approval is still being handled. The same words as the staff web and the app. */
const STATUS: Record<string, [label: string, tone: string]> = {
  [TicketStatus.Open]: ["Chờ tiếp nhận", s.warning],
  [TicketStatus.InProgress]: ["Đang xử lý", ""],
  [TicketStatus.PendingHeadApproval]: ["Đang xử lý", ""],
  [TicketStatus.Resolved]: ["Đã xử lý", s.good],
};

export function TicketStatusBadge({ status }: { status: string }) {
  const [label, tone] = STATUS[status] ?? STATUS[TicketStatus.Open];
  return <span className={`${s.badge} ${tone}`}>{label}</span>;
}
