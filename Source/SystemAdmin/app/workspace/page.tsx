"use client";
import { useEffect, useState } from "react";
import Link from "next/link";
import {
  CalendarClock,
  CheckCheck,
  FileSignature,
  FileText,
  Headset,
  Loader2,
  MessageSquareWarning,
  Send,
  Stamp,
} from "lucide-react";
import { dateTime, internalApi } from "@/services/internal-api";
import { directorTicketApi, ticketApi, TicketStatus } from "@/services/internal-ticket-api";
import { stages } from "@/components/internal/progress-list";
import { useInternalUser } from "@/components/internal/internal-shell";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import {
  CUSTOMER_TICKETS_PATH,
  isSalesWorkspace,
  isTicketDirector,
  screensFor,
} from "@/components/internal/internal-nav";
import { SummaryCards, type SummaryCardItem } from "@/components/ui/custom/summary-cards";
import s from "@/components/internal/workspace.module.css";

type RecentContract = {
  id: string;
  name: string;
  code: string;
  customer: string;
  stage: string;
  createdAt: string | null;
};
type Work = {
  counts: Record<string, number>;
  recent: RecentContract[];
  expiring: number | null;
  companySigning: number | null;
  tickets: Record<string, number> | null;
};

const BLUE = "bg-blue-100 text-blue-700 dark:bg-blue-500/15 dark:text-blue-400";
const AMBER = "bg-amber-100 text-amber-700 dark:bg-amber-500/15 dark:text-amber-400";
const GREEN = "bg-emerald-100 text-emerald-700 dark:bg-emerald-500/15 dark:text-emerald-400";
const ROSE = "bg-rose-100 text-rose-700 dark:bg-rose-500/15 dark:text-rose-400";

/** Tổng quan: what waits for this employee, each number opening its list, then the newest contracts. */
export default function WorkspaceHome() {
  const user = useInternalUser();
  const can = (...permissions: string[]) => permissions.some((p) => user.permissions.includes(p));
  const screens = screensFor(user.permissions).filter((item) => item.href !== "/workspace");
  const contracts = screens.some((item) => item.href === "/workspace/contracts");
  const sales = isSalesWorkspace(user.permissions);
  const signs = can("contract.approve");
  const director = isTicketDirector(user.permissions);
  const ticketPath = director ? CUSTOMER_TICKETS_PATH : "/workspace/support-tickets";
  const tickets = screens.some((item) => item.href === ticketPath);
  const [work, setWork] = useState<Work | null>(null);
  const [error, setError] = useState("");

  useEffect(() => {
    let active = true;
    const query = new URLSearchParams({ recent: "true" });
    if (sales) query.set("ownerId", user.id);
    // Each number stands on its own: one that fails shows "—" and leaves the others.
    void Promise.allSettled([
      contracts
        ? internalApi<{ items: RecentContract[]; counts: Record<string, number> }>(`/contract-progress?${query}`)
        : null,
      contracts ? internalApi<unknown[]>("/contracts/expiring") : null,
      signs ? internalApi<unknown[]>("/company-signing/queue") : null,
      tickets ? (director ? directorTicketApi.page() : ticketApi.page()) : null,
    ]).then(([progress, expiring, queue, list]) => {
      if (!active) return;
      if (progress.status === "rejected") setError((progress.reason as Error).message);
      setWork({
        counts: progress.status === "fulfilled" && progress.value ? progress.value.counts : {},
        recent: progress.status === "fulfilled" && progress.value ? progress.value.items : [],
        expiring: expiring.status === "fulfilled" && expiring.value ? expiring.value.length : null,
        companySigning: queue.status === "fulfilled" && queue.value ? queue.value.length : null,
        tickets: list.status === "fulfilled" && list.value ? list.value.counts : null,
      });
    });
    return () => {
      active = false;
    };
  }, [contracts, sales, signs, director, tickets, user.id]);

  const stage = (key: string, title: string, icon: SummaryCardItem["icon"], color: string): SummaryCardItem => ({
    title,
    value: error ? "—" : (work?.counts[key] ?? 0),
    icon,
    iconWrapperClassName: color,
    href: `/workspace/contracts/drafts?stage=${key}`,
  });
  const expiring: SummaryCardItem = {
    title: "Sắp hết hạn",
    value: work?.expiring ?? "—",
    icon: <CalendarClock />,
    iconWrapperClassName: AMBER,
    href: "/workspace/contracts/expiring",
  };
  const open = (...of: TicketStatus[]) =>
    work?.tickets ? of.reduce((sum, status) => sum + (work.tickets?.[status] ?? 0), 0) : "—";
  const waitingTickets: SummaryCardItem = {
    title: "Yêu cầu hỗ trợ chưa xong",
    value: open(TicketStatus.Open, TicketStatus.InProgress, TicketStatus.PendingHeadApproval),
    icon: <Headset />,
    iconWrapperClassName: BLUE,
    href: ticketPath,
  };

  const cards: SummaryCardItem[] = !contracts
    ? tickets
      ? [
          {
            title: "Chờ tiếp nhận",
            value: open(TicketStatus.Open),
            icon: <Headset />,
            iconWrapperClassName: AMBER,
            href: ticketPath,
          },
          {
            title: "Đang xử lý",
            value: open(TicketStatus.InProgress, TicketStatus.PendingHeadApproval),
            icon: <Loader2 />,
            iconWrapperClassName: BLUE,
            href: ticketPath,
          },
          {
            title: "Đã xử lý",
            value: open(TicketStatus.Resolved),
            icon: <CheckCheck />,
            iconWrapperClassName: GREEN,
            href: ticketPath,
          },
        ]
      : []
    : sales
      ? [
          stage("DRAFT", "Đang soạn", <FileText />, BLUE),
          stage("APPROVED", "Chờ bạn gửi khách", <Send />, GREEN),
          stage("CHANGES", "Khách yêu cầu sửa", <MessageSquareWarning />, ROSE),
          expiring,
        ]
      : signs
        ? [
            {
              title: "Chờ công ty ký",
              value: work?.companySigning ?? "—",
              icon: <FileSignature />,
              iconWrapperClassName: ROSE,
              href: "/workspace/contracts/company-signing",
            },
            stage("CUSTOMER", "Chờ khách phản hồi", <Send />, BLUE),
            expiring,
            ...(tickets ? [waitingTickets] : []),
          ]
        : [
            stage("OFFICE", "Chờ bạn kiểm tra", <FileText />, ROSE),
            stage("FINAL_CHECK", "Duyệt bản chốt", <CheckCheck />, BLUE),
            stage("PAPER_REVIEW", "Xác nhận bản ký giấy", <Stamp />, AMBER),
            tickets ? waitingTickets : expiring,
          ];

  return (
    <div className={s.page}>
      <div className={s.titleRow}>
        <div>
          <span className={s.eyebrow}>{user.department ?? "Không gian nội bộ"}</span>
          <h1>Xin chào, {user.name}</h1>
        </div>
      </div>
      {error && (
        <p role="alert" className={ui.error} style={{ marginBottom: 16 }}>
          {error}
        </p>
      )}
      {cards.length > 0 && (
        <section aria-label="Việc cần xử lý" style={{ marginBottom: 24 }}>
          <SummaryCards isLoading={!work} items={cards} />
        </section>
      )}
      {contracts ? (
        <section className={ui.card} aria-labelledby="recent-contracts-heading">
          <div className={`${s.toolbar} ${s.recentContractsHeading}`}>
            <h2 id="recent-contracts-heading">Hợp đồng tạo gần đây</h2>
            <Link href="/workspace/contracts/drafts" className={ui.secondaryButton}>
              Xem tất cả
            </Link>
          </div>
          {!work ? (
            <p role="status" className={s.empty}>
              Đang tải hợp đồng…
            </p>
          ) : work.recent.length === 0 ? (
            <p className={s.empty}>Chưa có hợp đồng để hiển thị.</p>
          ) : (
            <div className={s.tableWrap}>
              <table className={`${s.table} ${s.cards}`}>
                <thead>
                  <tr>
                    <th scope="col">Hợp đồng</th>
                    <th scope="col">Khách hàng</th>
                    <th scope="col">Trạng thái</th>
                    <th scope="col">Ngày tạo</th>
                    <th scope="col">
                      <span className="sr-only">Thao tác</span>
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {work.recent.map((contract) => (
                    <tr key={contract.id}>
                      <td>
                        <strong>{contract.name}</strong>
                        {contract.code && <div className={s.recentContractCode}>{contract.code}</div>}
                      </td>
                      <td data-label="Khách hàng">{contract.customer}</td>
                      <td data-label="Trạng thái">
                        <span
                          className={`${s.badge} ${contract.stage === "SIGNED" ? s.good : contract.stage === "REJECTED" || contract.stage === "CANCELLED" ? s.danger : ""}`}
                        >
                          {stages[contract.stage] ?? contract.stage}
                        </span>
                      </td>
                      <td data-label="Ngày tạo" className={s.muted}>
                        {contract.createdAt ? dateTime(contract.createdAt) : "—"}
                      </td>
                      <td>
                        <div style={{ display: "flex", justifyContent: "flex-end" }}>
                          <Link
                            href={`/workspace/contracts/drafts/${contract.id}`}
                            className={ui.secondaryButton}
                            aria-label={`Mở ${contract.name}`}
                          >
                            Mở
                          </Link>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </section>
      ) : (
        <section className={ui.card} style={{ padding: 20 }}>
          <div style={{ display: "grid", gap: 12, gridTemplateColumns: "repeat(auto-fill, minmax(220px, 1fr))" }}>
            {screens.map(({ label, icon: Icon, href }) => (
              <Link key={href} href={href} className={s.navActive}>
                <Icon size={19} />
                {label}
              </Link>
            ))}
          </div>
          {screens.length === 0 && (
            <div className={s.empty}>
              <strong>Tài khoản chưa được mở màn hình nào</strong>
              <p>Liên hệ Ban Giám Đốc để được xếp phòng ban.</p>
            </div>
          )}
        </section>
      )}
    </div>
  );
}
