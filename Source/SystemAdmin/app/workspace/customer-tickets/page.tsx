"use client";

import { Suspense, useCallback, useEffect, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { Headset } from "lucide-react";

import { DeleteTicketDialog, ticketTaskHref } from "@/components/internal/customer-ticket";
import { CUSTOMER_TICKETS_PATH, isTicketDirector } from "@/components/internal/internal-nav";
import { useInternalUser } from "@/components/internal/internal-shell";
import { TicketList } from "@/components/internal/ticket-list";
import { directorTicketApi, type TicketDto } from "@/services/internal-ticket-api";
import s from "@/components/internal/workspace.module.css";

/** Ban Giám Đốc: every ticket customers sent, in every department, each opening its information page first. */
function CustomerTickets() {
  const router = useRouter();
  const allowed = isTicketDirector(useInternalUser().permissions);
  const section = useSearchParams().get("tab");
  const [tickets, setTickets] = useState<TicketDto[]>([]);
  const [busy, setBusy] = useState(true);
  const [error, setError] = useState("");
  const [deleting, setDeleting] = useState<TicketDto | null>(null);

  const load = useCallback(async () => {
    if (!allowed) return;
    setBusy(true);
    try {
      setTickets(await directorTicketApi.getAll());
      setError("");
    } catch (err) {
      setError(err instanceof Error ? err.message : "Không tải được danh sách yêu cầu.");
    } finally {
      setBusy(false);
    }
  }, [allowed]);
  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- loads the list once, like the other lists
    void load();
  }, [load]);

  // Opened from "Phân công xử lý" or "Xử lý & Báo khách hàng" in the menu: the chosen ticket goes straight there.
  const task = section === "assign" || section === "resolve" ? section : null;

  if (!allowed)
    return (
      <div className={s.empty}>
        <Headset size={42} strokeWidth={1.3} />
        <strong>Không có quyền truy cập</strong>
        <p>Màn hình này chỉ dành cho Ban Giám Đốc.</p>
      </div>
    );

  return (
    <div className={s.page}>
      <div className={s.titleRow}>
        <div>
          <span className={s.eyebrow}>Toàn bộ phòng ban</span>
          <h1>Yêu cầu hỗ trợ</h1>
          {task && (
            <p role="status" className="mt-2 text-sm font-medium text-primary">
              Chọn một yêu cầu để mở mục {task === "assign" ? "Phân công xử lý" : "Xử lý & Báo khách hàng"}.
            </p>
          )}
        </div>
      </div>
      <TicketList
        everyDepartment
        tickets={tickets}
        busy={busy}
        error={error}
        onRefresh={() => void load()}
        onDelete={setDeleting}
        onOpen={(id) => router.push(task ? ticketTaskHref(id, task) : `${CUSTOMER_TICKETS_PATH}/${id}`)}
      />
      <DeleteTicketDialog
        ticket={deleting}
        onClose={() => setDeleting(null)}
        onDeleted={(gone) => setTickets((all) => all.filter((t) => t.ticketSupportId !== gone.ticketSupportId))}
      />
    </div>
  );
}

export default function CustomerTicketsPage() {
  return (
    <Suspense fallback={<div className={s.empty}>Đang tải…</div>}>
      <CustomerTickets />
    </Suspense>
  );
}
