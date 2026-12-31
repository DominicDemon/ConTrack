"use client";

import { Suspense, useCallback, useEffect, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import { Headset } from "lucide-react";

import { CUSTOMER_TICKETS_PATH } from "@/components/internal/internal-nav";
import { TicketList } from "@/components/internal/ticket-list";
import { useTicketUser } from "@/components/internal/ticket-user";
import { ticketApi, type TicketDto } from "@/services/internal-ticket-api";
import s from "@/components/internal/workspace.module.css";

const SECTIONS: Record<string, string> = {
  resolve: "Báo cáo kết quả xử lý",
  history: "Lịch sử & Thông tin",
  assign: "Phân công xử lý",
};

/** The tickets of a department head, or those a member of staff was given. */
function SupportTickets() {
  const router = useRouter();
  const params = useSearchParams();
  const ticketId = params.get("ticketId");
  const section = params.get("tab");
  const sectionLabel = section ? SECTIONS[section] : undefined;
  const user = useTicketUser();
  const [tickets, setTickets] = useState<TicketDto[]>([]);
  const [busy, setBusy] = useState(true);
  const [error, setError] = useState("");

  // Ban Giám Đốc has its own list with every department.
  const canAccess = user.canAccess && !user.isDirector;

  useEffect(() => {
    if (!canAccess)
      router.replace(
        user.isDirector
          ? `${CUSTOMER_TICKETS_PATH}${section ? `?tab=${encodeURIComponent(section)}` : ""}`
          : "/workspace",
      );
  }, [canAccess, user.isDirector, section, router]);

  useEffect(() => {
    const id = Number(ticketId);
    if (Number.isFinite(id) && id > 0)
      router.replace(
        `/workspace/support-tickets/${id}${sectionLabel && section ? "?" + new URLSearchParams({ tab: section }) : ""}`,
      );
  }, [ticketId, router, sectionLabel, section]);

  const load = useCallback(async () => {
    if (!canAccess) return;
    setBusy(true);
    try {
      setTickets(await ticketApi.getAll());
      setError("");
    } catch (err) {
      setError(err instanceof Error ? err.message : "Không tải được danh sách yêu cầu.");
    } finally {
      setBusy(false);
    }
  }, [canAccess]);
  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- loads the list once, like the other lists
    void load();
  }, [load]);

  useEffect(() => {
    const update = () => void load();
    window.addEventListener("admin-support-ticket-updated", update);
    return () => window.removeEventListener("admin-support-ticket-updated", update);
  }, [load]);

  if (!canAccess)
    return (
      <div className={s.empty}>
        <Headset size={42} strokeWidth={1.3} />
        <strong>Không có quyền truy cập</strong>
        <p>Màn Yêu cầu hỗ trợ chỉ dành cho nhân sự thuộc Phòng Kỹ Thuật & Hỗ Trợ và Phòng Hành Chính - Pháp Chế.</p>
      </div>
    );

  return (
    <div className={s.page}>
      <div className={s.titleRow}>
        <div>
          <span className={s.eyebrow}>
            {user.supportRole === "DEPARTMENT_HEAD"
              ? user.departmentName || "Phòng ban phụ trách"
              : "Được phân công cho bạn"}
          </span>
          <h1>Yêu cầu hỗ trợ</h1>
          {sectionLabel && (
            <p role="status" className="mt-2 text-sm font-medium text-primary">
              Chọn một yêu cầu để mở mục {sectionLabel}.
            </p>
          )}
        </div>
      </div>
      <TicketList
        tickets={tickets}
        busy={busy}
        error={error}
        onRefresh={() => void load()}
        onOpen={(id) => router.push(`/workspace/support-tickets/${id}?tab=${encodeURIComponent(section ?? "history")}`)}
      />
    </div>
  );
}

export default function SupportTicketsPage() {
  return (
    <Suspense fallback={<div className={s.empty}>Đang tải…</div>}>
      <SupportTickets />
    </Suspense>
  );
}
