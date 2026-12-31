"use client";
import { useCallback, useEffect, useState } from "react";
import Link from "next/link";
import { CheckCircle2, Clock, Headset, Loader2, Plus, RefreshCw } from "lucide-react";
import { ListPager } from "@/components/internal/contract-list-pager";
import { SortHeader, useListView } from "@/components/internal/list-tools";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "@/components/internal/workspace.module.css";
import PortalHeader from "@/components/portal/portal-header";
import { TicketStatusBadge } from "@/components/portal/ticket-status";
import { SummaryCards } from "@/components/ui/custom/summary-cards";
import { dateTime } from "@/services/internal-api";
import { customerTicketApi, TicketStatus, type TicketDto } from "@/services/portal-ticket-api";

const service = (t: TicketDto) => t.serviceName || t.module || "Dịch vụ chung";
/** What the customer sees as one step: see TicketStatusBadge. */
const step = (t: TicketDto) =>
  t.ticketStatus === TicketStatus.PendingHeadApproval ? TicketStatus.InProgress : t.ticketStatus;

export default function CustomerSupportTicketsPage() {
  const [tickets, setTickets] = useState<TicketDto[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [search, setSearch] = useState("");
  const [status, setStatus] = useState("");
  const load = useCallback(
    () =>
      customerTicketApi
        .getAll()
        .then((rows) => {
          setTickets(rows);
          setError("");
        })
        .catch(() => setError("Không tải được danh sách yêu cầu hỗ trợ. Bấm Làm mới để thử lại."))
        .finally(() => setBusy(false)),
    [],
  );
  useEffect(() => {
    void load();
  }, [load]);

  const rows = tickets ?? [];
  const list = useListView(rows, {
    search,
    fields: (t) => [t.ticketCode, t.ticketSubject, service(t), t.department],
    filterKey: status,
    filter: (t) => !status || step(t) === status,
    sorts: {
      subject: (t) => t.ticketSubject,
      service,
      department: (t) => t.department,
      status: (t) => step(t),
      created: (t) => t.createdAt,
    },
    initial: { key: "created", dir: "desc" },
  });
  const count = (key: TicketStatus) => rows.filter((t) => step(t) === key).length;
  const filtered = !!(search || status);

  return (
    <>
      <PortalHeader loadName />
      <div className={s.page}>
        <div className={s.titleRow}>
          <div>
            <span className={s.eyebrow}>Cổng khách hàng</span>
            <h1>Yêu cầu hỗ trợ</h1>
          </div>
          <Link href="/portal/support/create" className={ui.primaryButton}>
            <Plus size={17} />
            Gửi yêu cầu hỗ trợ
          </Link>
        </div>
        {error && (
          <p role="alert" className={ui.error} style={{ marginBottom: 16 }}>
            {error}
          </p>
        )}
        <div style={{ marginBottom: 16 }}>
          <SummaryCards
            isLoading={!tickets && !error}
            items={[
              {
                title: "Tổng yêu cầu",
                value: rows.length,
                icon: <Headset />,
                iconWrapperClassName: "bg-blue-100 text-blue-700 dark:bg-blue-500/15 dark:text-blue-400",
              },
              {
                title: "Chờ tiếp nhận",
                value: count(TicketStatus.Open),
                icon: <Clock />,
                iconWrapperClassName: "bg-amber-100 text-amber-700 dark:bg-amber-500/15 dark:text-amber-400",
              },
              {
                title: "Đang xử lý",
                value: count(TicketStatus.InProgress),
                icon: <Loader2 />,
                iconWrapperClassName: "bg-blue-100 text-blue-700 dark:bg-blue-500/15 dark:text-blue-400",
              },
              {
                title: "Đã xử lý",
                value: count(TicketStatus.Resolved),
                icon: <CheckCircle2 />,
                iconWrapperClassName: "bg-emerald-100 text-emerald-700 dark:bg-emerald-500/15 dark:text-emerald-400",
              },
            ]}
          />
        </div>
        <section className={ui.card}>
          <div className={s.toolbar}>
            <input
              aria-label="Tìm yêu cầu hỗ trợ"
              className={ui.field}
              placeholder="Tìm mã, tiêu đề, dịch vụ…"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
            <select
              aria-label="Lọc trạng thái"
              className={ui.field}
              style={{ maxWidth: 220 }}
              value={status}
              onChange={(e) => setStatus(e.target.value)}
            >
              <option value="">Tất cả trạng thái</option>
              <option value={TicketStatus.Open}>Chờ tiếp nhận</option>
              <option value={TicketStatus.InProgress}>Đang xử lý</option>
              <option value={TicketStatus.Resolved}>Đã xử lý</option>
            </select>
            <button
              type="button"
              className={ui.secondaryButton}
              disabled={busy}
              onClick={() => {
                setBusy(true);
                void load();
              }}
              aria-label="Làm mới"
            >
              <RefreshCw size={16} />
            </button>
          </div>
          {!tickets ? (
            <div className={s.empty}>{error ? "" : "Đang tải…"}</div>
          ) : list.total === 0 ? (
            <div className={s.empty}>
              <Headset size={42} strokeWidth={1.3} />
              <strong>{filtered ? "Không tìm thấy yêu cầu phù hợp" : "Bạn chưa gửi yêu cầu hỗ trợ nào"}</strong>
              {filtered && <p>Thử đổi từ khóa hoặc bộ lọc.</p>}
            </div>
          ) : (
            <div className={s.tableWrap}>
              <table className={`${s.table} ${s.cards}`}>
                <thead>
                  <tr>
                    <SortHeader label="Yêu cầu" column="subject" sort={list.sort} onSort={list.sortBy} />
                    <SortHeader label="Dịch vụ" column="service" sort={list.sort} onSort={list.sortBy} />
                    <SortHeader label="Phòng ban" column="department" sort={list.sort} onSort={list.sortBy} />
                    <SortHeader label="Trạng thái" column="status" sort={list.sort} onSort={list.sortBy} />
                    <SortHeader
                      label="Ngày gửi"
                      column="created"
                      sort={list.sort}
                      onSort={list.sortBy}
                      firstDir="desc"
                    />
                    <th>
                      <span className="sr-only">Thao tác</span>
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {list.rows.map((t) => (
                    <tr key={t.ticketSupportId}>
                      <td>
                        <strong>{t.ticketSubject}</strong>
                        <div className={s.muted} style={{ fontSize: 13, marginTop: 4 }}>
                          {t.ticketCode}
                        </div>
                      </td>
                      <td data-label="Dịch vụ">{service(t)}</td>
                      <td data-label="Phòng ban">{t.department}</td>
                      <td data-label="Trạng thái">
                        <TicketStatusBadge status={t.ticketStatus} />
                      </td>
                      <td data-label="Ngày gửi" className={s.muted}>
                        {dateTime(t.createdAt)}
                      </td>
                      <td>
                        <Link
                          href={`/portal/support/${t.ticketSupportId}`}
                          className={ui.secondaryButton}
                          aria-label={`Xem ${t.ticketCode}`}
                        >
                          Xem
                        </Link>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          <ListPager
            page={list.page}
            pageSize={list.pageSize}
            total={list.total}
            onPage={list.setPage}
            label="yêu cầu"
          />
        </section>
      </div>
    </>
  );
}
