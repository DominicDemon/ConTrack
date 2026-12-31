"use client";

import { useState } from "react";
import { CheckCircle2, Clock, Copy, Headset, Loader2, RefreshCw, Trash2 } from "lucide-react";
import { ListPager } from "@/components/scanned-contracts/list-pager";
import { DropdownMenuItem } from "@/components/ui/dropdown-menu";
import { SummaryCards } from "@/components/ui/custom/summary-cards";
import { toast } from "@/components/ui/sonner";
import { TicketPriority, TicketStatus, type TicketDto } from "@/services/internal-ticket-api";
import {
  PRIORITY_OPTIONS,
  STATUS_OPTIONS,
  TicketPriorityBadge,
  TicketStatusBadge,
  ticketTime,
} from "./customer-ticket";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import { SortHeader, useListView } from "@/components/internal/list-tools";
import { RowMenu } from "./row-menu";
import s from "./workspace.module.css";

const customerOf = (t: TicketDto) => t.createdByName || t.tenantName || "Khách hàng";
const serviceOf = (t: TicketDto) => t.serviceName || t.module || "Dịch vụ chung";
const STATUS_ORDER: string[] = [
  TicketStatus.Open,
  TicketStatus.InProgress,
  TicketStatus.PendingHeadApproval,
  TicketStatus.Resolved,
];
const PRIORITY_ORDER: string[] = [
  TicketPriority.Low,
  TicketPriority.Medium,
  TicketPriority.High,
  TicketPriority.Urgent,
];

/** The support requests of Ban Giám Đốc (`everyDepartment`) and of one department: the same cards, filters and table as every other list. */
export function TicketList({
  tickets,
  busy,
  error,
  everyDepartment,
  onRefresh,
  onOpen,
  onDelete,
}: {
  tickets: TicketDto[];
  busy: boolean;
  error?: string;
  everyDepartment?: boolean;
  onRefresh: () => void;
  onOpen: (id: number) => void;
  onDelete?: (ticket: TicketDto) => void;
}) {
  const [search, setSearch] = useState("");
  const [status, setStatus] = useState("All");
  const [priority, setPriority] = useState("All");
  const [department, setDepartment] = useState("All");
  const place = everyDepartment ? (t: TicketDto) => t.department : serviceOf;
  const list = useListView(tickets, {
    search,
    fields: (t) => [
      t.ticketCode,
      t.ticketSubject,
      t.ticketDescription,
      customerOf(t),
      t.tenantCode,
      t.department,
      serviceOf(t),
      t.assignedEmployeeName,
    ],
    filter: (t) =>
      (status === "All" || t.ticketStatus === status) &&
      (priority === "All" || t.ticketPriority === priority) &&
      (department === "All" || t.department === department),
    filterKey: [status, priority, department],
    sorts: {
      subject: (t) => t.ticketSubject,
      customer: customerOf,
      place,
      priority: (t) => PRIORITY_ORDER.indexOf(t.ticketPriority),
      status: (t) => STATUS_ORDER.indexOf(t.ticketStatus),
      created: (t) => Date.parse(t.createdAt),
    },
    initial: { key: "created", dir: "desc" },
  });
  const filtered = !!search.trim() || status !== "All" || priority !== "All" || department !== "All";
  const departments = [...new Set(tickets.map((t) => t.department).filter(Boolean))].sort((a, b) =>
    a.localeCompare(b, "vi"),
  );
  const count = (...of: TicketStatus[]) => tickets.filter((t) => of.includes(t.ticketStatus)).length;
  const copy = async (code: string) => {
    try {
      await navigator.clipboard.writeText(code);
      toast.success(`Đã sao chép mã yêu cầu: ${code}`);
    } catch {
      toast.error("Trình duyệt không cho sao chép.");
    }
  };
  const small = { fontSize: 13, marginTop: 4 };

  return (
    <>
      <div style={{ marginBottom: 24 }}>
        <SummaryCards
          isLoading={busy && !tickets.length}
          items={[
            {
              title: "Tổng yêu cầu",
              value: tickets.length,
              icon: <Headset size={24} />,
              iconWrapperClassName: "bg-blue-100 text-blue-700 dark:bg-blue-500/15 dark:text-blue-400",
            },
            {
              title: "Chờ tiếp nhận",
              value: count(TicketStatus.Open),
              icon: <Clock size={24} />,
              iconWrapperClassName: "bg-amber-100 text-amber-700 dark:bg-amber-500/15 dark:text-amber-400",
            },
            // Waiting for the head's approval is still being handled: the three groups add up to the total.
            {
              title: "Đang xử lý",
              value: count(TicketStatus.InProgress, TicketStatus.PendingHeadApproval),
              icon: <Loader2 size={24} />,
              iconWrapperClassName: "bg-blue-100 text-blue-700 dark:bg-blue-500/15 dark:text-blue-400",
            },
            {
              title: "Đã xử lý",
              value: count(TicketStatus.Resolved),
              icon: <CheckCircle2 size={24} />,
              iconWrapperClassName: "bg-emerald-100 text-emerald-700 dark:bg-emerald-500/15 dark:text-emerald-400",
            },
          ]}
        />
      </div>
      {error && (
        <p role="alert" className={ui.error} style={{ marginBottom: 16 }}>
          {error}
        </p>
      )}
      <section className={ui.card}>
        <div className={s.toolbar}>
          <input
            aria-label="Tìm yêu cầu hỗ trợ"
            className={ui.field}
            placeholder="Tìm mã, tiêu đề, khách hàng, SĐT…"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
          {everyDepartment && (
            <select
              aria-label="Lọc phòng ban"
              className={ui.field}
              style={{ maxWidth: 220 }}
              value={department}
              onChange={(e) => setDepartment(e.target.value)}
            >
              <option value="All">Tất cả phòng ban</option>
              {departments.map((name) => (
                <option key={name} value={name}>
                  {name}
                </option>
              ))}
            </select>
          )}
          <select
            aria-label="Lọc trạng thái"
            className={ui.field}
            style={{ maxWidth: 220 }}
            value={status}
            onChange={(e) => setStatus(e.target.value)}
          >
            {STATUS_OPTIONS.map((o) => (
              <option key={o.value} value={o.value}>
                {o.label}
              </option>
            ))}
          </select>
          <select
            aria-label="Lọc độ ưu tiên"
            className={ui.field}
            style={{ maxWidth: 220 }}
            value={priority}
            onChange={(e) => setPriority(e.target.value)}
          >
            {PRIORITY_OPTIONS.map((o) => (
              <option key={o.value} value={o.value}>
                {o.label}
              </option>
            ))}
          </select>
          <button type="button" className={ui.secondaryButton} disabled={busy} onClick={onRefresh} aria-label="Làm mới">
            <RefreshCw size={16} />
          </button>
        </div>
        {busy && !tickets.length ? (
          <div className={s.empty} role="status">
            Đang tải yêu cầu hỗ trợ…
          </div>
        ) : list.total === 0 ? (
          error && !filtered ? null : (
            <div className={s.empty}>
              <Headset size={42} strokeWidth={1.3} />
              <strong>{filtered ? "Không tìm thấy yêu cầu phù hợp" : "Chưa có yêu cầu hỗ trợ nào"}</strong>
              {filtered && <p>Thử đổi từ khóa hoặc bộ lọc.</p>}
            </div>
          )
        ) : (
          <div className={s.tableWrap}>
            <table className={`${s.table} ${s.cards}`}>
              <thead>
                <tr>
                  <SortHeader label="Yêu cầu" column="subject" sort={list.sort} onSort={list.sortBy} />
                  <SortHeader label="Khách hàng" column="customer" sort={list.sort} onSort={list.sortBy} />
                  <SortHeader
                    label={everyDepartment ? "Phòng ban" : "Dịch vụ"}
                    column="place"
                    sort={list.sort}
                    onSort={list.sortBy}
                  />
                  <SortHeader
                    label="Độ ưu tiên"
                    column="priority"
                    sort={list.sort}
                    onSort={list.sortBy}
                    firstDir="desc"
                  />
                  <SortHeader label="Trạng thái" column="status" sort={list.sort} onSort={list.sortBy} />
                  <SortHeader label="Ngày gửi" column="created" sort={list.sort} onSort={list.sortBy} firstDir="desc" />
                  <th>
                    <span className="sr-only">Thao tác</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {list.rows.map((t) => (
                  <tr key={t.ticketSupportId}>
                    <td>
                      <strong className="line-clamp-2">{t.ticketSubject}</strong>
                      <div className={s.muted} style={small}>
                        {t.ticketCode}
                      </div>
                    </td>
                    <td data-label="Khách hàng">
                      {customerOf(t)}
                      {t.tenantCode && (
                        <div className={s.muted} style={small}>
                          {t.tenantCode}
                        </div>
                      )}
                    </td>
                    <td data-label={everyDepartment ? "Phòng ban" : "Dịch vụ"}>
                      {place(t)}
                      <div className={s.muted} style={small}>
                        {t.assignedEmployeeName ? `Phụ trách · ${t.assignedEmployeeName}` : "Chưa phân công"}
                      </div>
                    </td>
                    <td data-label="Độ ưu tiên">
                      <TicketPriorityBadge priority={t.ticketPriority} />
                    </td>
                    <td data-label="Trạng thái">
                      <TicketStatusBadge status={t.ticketStatus} />
                    </td>
                    <td data-label="Ngày gửi" className={`${s.muted} whitespace-nowrap`}>
                      {ticketTime(t.createdAt)}
                    </td>
                    <td>
                      <div style={{ display: "flex", gap: 8, justifyContent: "flex-end" }}>
                        <button
                          type="button"
                          className={ui.secondaryButton}
                          aria-label={`Mở ${t.ticketCode}`}
                          onClick={() => onOpen(t.ticketSupportId)}
                        >
                          Mở
                        </button>
                        <RowMenu name={t.ticketCode}>
                          <DropdownMenuItem onSelect={() => void copy(t.ticketCode)}>
                            <Copy />
                            Sao chép mã yêu cầu
                          </DropdownMenuItem>
                          {onDelete && (
                            <DropdownMenuItem variant="destructive" onSelect={() => onDelete(t)}>
                              <Trash2 />
                              Xóa yêu cầu
                            </DropdownMenuItem>
                          )}
                        </RowMenu>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        <ListPager page={list.page} pageSize={list.pageSize} total={list.total} onPage={list.setPage} label="yêu cầu" />
      </section>
    </>
  );
}
