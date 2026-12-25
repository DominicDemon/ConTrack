"use client";

import { Suspense, useCallback, useEffect, useMemo, useState } from "react";
import { useRouter, useSearchParams } from "next/navigation";
import type { Column, ColumnDef, Row } from "@tanstack/react-table";
import { ArrowDown, ArrowUp, ArrowUpDown, CheckCircle2, Clock, Copy, Eye, Headset, Loader2, RefreshCw, Trash2 } from "lucide-react";

import {
  DeleteTicketDialog, PRIORITY_OPTIONS, STATUS_OPTIONS, TicketPriorityBadge, TicketStatusBadge, ticketTaskHref, ticketTime,
} from "@/components/internal/customer-ticket";
import { CUSTOMER_TICKETS_PATH, isTicketDirector } from "@/components/internal/internal-nav";
import { useInternalUser } from "@/components/internal/internal-shell";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { DataTable } from "@/components/ui/custom/data-table";
import { SelectFilter } from "@/components/ui/custom/select-filter";
import { SplitActionMenu } from "@/components/ui/custom/split-action-menu";
import { SummaryCards, type SummaryCardItem } from "@/components/ui/custom/summary-cards";
import { toast } from "@/components/ui/sonner";
import { cn } from "@/lib/utils";
import { directorTicketApi, TicketStatus, type TicketDto } from "@/services/internal-ticket-api";

const sortable = (label: string, align?: "center") => function SortableHeader({ column }: { column: Column<TicketDto, unknown> }) {
  const state = column.getIsSorted(); const Icon = state === "asc" ? ArrowUp : state === "desc" ? ArrowDown : ArrowUpDown;
  return <button type="button" title="Bấm để sắp xếp" onClick={() => column.toggleSorting(state === "asc")}
    className={cn("inline-flex items-center gap-1 whitespace-nowrap font-medium", align === "center" && "w-full justify-center")}>
    {label}<Icon className={cn("size-3.5", !state && "opacity-40")} aria-hidden/></button>;
};
const PRIORITY_RANK: Record<string, number> = { Urgent: 4, High: 3, Medium: 2, Low: 1 };
const customerOf = (t: TicketDto) => t.createdByName || t.tenantName || "Khách hàng";

/** Ban Giám Đốc: every ticket customers sent, in every department, each opening its information page first. */
function CustomerTickets() {
  const router = useRouter();
  const allowed = isTicketDirector(useInternalUser().permissions);
  const section = useSearchParams().get("tab");
  const [tickets, setTickets] = useState<TicketDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [failed, setFailed] = useState(false);
  const [status, setStatus] = useState("All");
  const [priority, setPriority] = useState("All");
  const [department, setDepartment] = useState("All");
  const [deleting, setDeleting] = useState<TicketDto | null>(null);
  const [openingId, setOpeningId] = useState<number | null>(null);

  const load = useCallback(async () => {
    if (!allowed) return;
    setLoading(true);
    try {
      setTickets(await directorTicketApi.getAll());
      setFailed(false);
    } catch (err) {
      setFailed(true);
      toast.error(err instanceof Error ? err.message : "Không tải được danh sách ticket.");
    } finally {
      setLoading(false);
    }
  }, [allowed]);
  // eslint-disable-next-line react-hooks/set-state-in-effect -- loads the list once, like the other lists
  useEffect(() => { void load(); }, [load]);

  // Opened from "Phân công xử lý" or "Xử lý & Báo khách hàng" in the menu: the chosen ticket goes straight there.
  const task = section === "assign" || section === "resolve" ? section : null;
  const view = useCallback((id: number) => {
    setOpeningId(id);
    router.push(task ? ticketTaskHref(id, task) : `${CUSTOMER_TICKETS_PATH}/${id}`);
  }, [router, task]);

  const departments = useMemo(() => [{ label: "Tất cả phòng ban", value: "All" },
    ...Array.from(new Set(tickets.map((t) => t.department).filter(Boolean))).sort((a, b) => a.localeCompare(b, "vi")).map((name) => ({ label: name, value: name }))], [tickets]);
  const rows = useMemo(() => tickets.filter((t) => (status === "All" || t.ticketStatus === status)
    && (priority === "All" || t.ticketPriority === priority) && (department === "All" || t.department === department)), [tickets, status, priority, department]);

  const summary: SummaryCardItem[] = useMemo(() => {
    const count = (...of: TicketStatus[]) => tickets.filter((t) => of.includes(t.ticketStatus)).length;
    return [
      { title: "Tổng ticket", value: tickets.length, icon: <Headset className="w-6 h-6" />, iconWrapperClassName: "bg-primary/10 text-primary" },
      { title: "Chờ tiếp nhận", value: count(TicketStatus.Open), icon: <Clock className="w-6 h-6" />, iconWrapperClassName: "bg-amber-500/10 text-amber-600 dark:text-amber-500" },
      // Waiting for the head's approval is still being handled: the three groups add up to the total.
      { title: "Đang xử lý", value: count(TicketStatus.InProgress, TicketStatus.PendingHeadApproval), icon: <Loader2 className="w-6 h-6" />, iconWrapperClassName: "bg-blue-500/10 text-blue-600 dark:text-blue-500" },
      { title: "Đã xử lý", value: count(TicketStatus.Resolved), icon: <CheckCircle2 className="w-6 h-6" />, iconWrapperClassName: "bg-emerald-500/10 text-emerald-600 dark:text-emerald-500" },
    ];
  }, [tickets]);

  const columns: ColumnDef<TicketDto>[] = useMemo(() => [
    {
      id: "ticketInfo",
      accessorFn: (t) => [t.ticketCode, t.ticketSubject, customerOf(t), t.tenantCode, t.department, t.assignedEmployeeName].filter(Boolean).join(" "),
      header: sortable("Mã ticket"),
      cell: ({ row }) => (
        <div className="flex flex-col">
          <span className="font-mono text-xs font-semibold text-foreground whitespace-nowrap">{row.original.ticketCode}</span>
          <span className="mt-1 text-xs text-muted-foreground whitespace-nowrap">{ticketTime(row.original.createdAt)}</span>
        </div>
      ),
      sortingFn: (a, b) => Date.parse(a.original.createdAt) - Date.parse(b.original.createdAt),
    },
    {
      id: "customer",
      accessorFn: customerOf,
      header: sortable("Khách hàng"),
      cell: ({ row }) => (
        <div className="max-w-[220px]">
          <span className="font-medium text-foreground block truncate">{customerOf(row.original)}</span>
          {row.original.tenantCode && <span className="text-xs text-muted-foreground">{row.original.tenantCode}</span>}
        </div>
      ),
    },
    {
      accessorKey: "ticketSubject",
      header: sortable("Nội dung"),
      cell: ({ row }) => (
        <div className="max-w-[320px]">
          <div className="font-medium text-foreground truncate">{row.original.ticketSubject}</div>
          <div className="text-xs text-muted-foreground line-clamp-1 mt-0.5">{row.original.ticketDescription}</div>
        </div>
      ),
    },
    {
      accessorKey: "department",
      header: sortable("Phòng ban & phụ trách"),
      cell: ({ row }) => (
        <div className="flex flex-col max-w-[220px]">
          <span className="text-sm text-foreground truncate">{row.original.department}</span>
          <span className="text-xs text-muted-foreground truncate mt-0.5">
            {row.original.assignedEmployeeName ? `NV: ${row.original.assignedEmployeeName}` : "Chưa phân công NV"}
          </span>
        </div>
      ),
    },
    {
      accessorKey: "ticketPriority",
      header: sortable("Độ ưu tiên", "center"),
      sortingFn: (a, b) => (PRIORITY_RANK[a.original.ticketPriority] ?? 0) - (PRIORITY_RANK[b.original.ticketPriority] ?? 0),
      cell: ({ row }) => <div className="flex justify-center"><TicketPriorityBadge priority={row.original.ticketPriority} /></div>,
    },
    {
      accessorKey: "ticketStatus",
      header: sortable("Trạng thái", "center"),
      cell: ({ row }) => <div className="flex justify-center"><TicketStatusBadge status={row.original.ticketStatus} /></div>,
    },
    {
      id: "action",
      header: () => <div className="text-right pr-4">Thao tác</div>,
      cell: ({ row }) => (
        <SplitActionMenu
          primaryLabel="Chi tiết"
          primaryIcon={<Eye className="w-4 h-4" />}
          onPrimaryClick={() => view(row.original.ticketSupportId)}
          isLoading={openingId === row.original.ticketSupportId}
          menuItems={[
            { label: "Sao chép mã ticket", icon: <Copy className="w-4 h-4" />, onClick: () => {
              void navigator.clipboard.writeText(row.original.ticketCode); toast.success(`Đã sao chép mã ticket: ${row.original.ticketCode}`); } },
            { label: "Xóa ticket", icon: <Trash2 className="w-4 h-4" />, isDestructive: true, onClick: () => setDeleting(row.original) },
          ]}
        />
      ),
    },
  ], [openingId, view]);

  if (!allowed) return (
    <div className="flex flex-col items-center justify-center min-h-[400px] p-6 text-center">
      <Headset className="w-12 h-12 text-muted-foreground/40 mb-3" />
      <h2 className="text-lg font-semibold text-foreground mb-1">Không có quyền truy cập</h2>
      <p className="text-sm text-muted-foreground max-w-md">Màn hình này chỉ dành cho Ban Giám Đốc.</p>
    </div>
  );

  return (
    <div className="grow overflow-y-auto p-2 lg:p-10 space-y-6">
      <div className="flex flex-col md:flex-row md:items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-bold tracking-tight text-foreground">Ticket khách hàng</h1>
          {task && <p role="status" className="mt-2 text-sm font-medium text-primary">Chọn một ticket để mở mục {task === "assign" ? "Phân công xử lý" : "Xử lý & Báo khách hàng"}.</p>}
          <p className="text-sm text-muted-foreground mt-1">Toàn bộ ticket khách hàng gửi đến các phòng ban.</p>
        </div>
        <Button variant="outline" size="sm" onClick={() => void load()} disabled={loading} className="h-9 gap-1.5">
          <RefreshCw className={cn("w-4 h-4", loading && "animate-spin")} />
          <span>Làm mới</span>
        </Button>
      </div>

      {failed && !loading && <p role="alert" className="rounded-lg border border-destructive/30 bg-destructive/5 p-3 text-sm text-destructive">
        Không tải được danh sách ticket. Bấm Làm mới để thử lại.</p>}

      <SummaryCards items={summary} isLoading={loading} />

      <Card className="border-border shadow-sm bg-card min-h-[500px] flex flex-col gap-0 p-0">
        <CardContent className="p-4 flex flex-col justify-between flex-1 pb-0">
          <DataTable
            columns={columns}
            data={rows}
            searchKey="ticketInfo"
            searchPlaceholder="Tìm mã ticket, tiêu đề, khách hàng, số điện thoại, nhân viên..."
            filterSlot={<>
              <SelectFilter value={department} onChange={setDepartment} options={departments} placeholder="Phòng ban" />
              <SelectFilter value={status} onChange={setStatus} options={STATUS_OPTIONS} placeholder="Trạng thái" />
              <SelectFilter value={priority} onChange={setPriority} options={PRIORITY_OPTIONS} placeholder="Độ ưu tiên" />
            </>}
            isLoading={loading}
            onRowClick={(row) => view(row.ticketSupportId)}
            mobileCardRenderer={(row: Row<TicketDto>) => (
              <div className="rounded-xl border border-border bg-card p-4 shadow-sm transition-colors active:bg-secondary/40">
                <div className="flex items-start justify-between gap-3">
                  <div className="min-w-0">
                    <span className="font-mono text-xs font-semibold text-primary">{row.original.ticketCode}</span>
                    <p className="font-medium text-foreground truncate mt-0.5">{row.original.ticketSubject}</p>
                    <p className="text-xs text-muted-foreground truncate mt-0.5">{customerOf(row.original)} • {row.original.department}</p>
                  </div>
                  <TicketStatusBadge status={row.original.ticketStatus} />
                </div>
              </div>
            )}
          />
        </CardContent>
      </Card>

      <DeleteTicketDialog ticket={deleting} onClose={() => setDeleting(null)}
        onDeleted={(gone) => setTickets((all) => all.filter((t) => t.ticketSupportId !== gone.ticketSupportId))} />

    </div>
  );
}

export default function CustomerTicketsPage() {
  return <Suspense fallback={<div className="p-8 text-sm text-muted-foreground">Đang tải...</div>}><CustomerTickets /></Suspense>;
}
