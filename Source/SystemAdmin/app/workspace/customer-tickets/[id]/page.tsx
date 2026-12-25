"use client";

import { useCallback, useEffect, useState } from "react";
import { useParams, useRouter } from "next/navigation";
import { ArrowLeft, Clock, FileText, Headset, History, Loader2, Users } from "lucide-react";

import {
  TicketNextStep, TicketPriorityBadge, TicketStatusBadge, ticketTaskHref, ticketTime,
} from "@/components/internal/customer-ticket";
import { CUSTOMER_TICKETS_PATH, isTicketDirector } from "@/components/internal/internal-nav";
import { useInternalUser } from "@/components/internal/internal-shell";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Dialog, DialogContent, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { cn } from "@/lib/utils";
import { directorTicketApi, type TicketDto } from "@/services/internal-ticket-api";

const BLUE = "border-blue-200 bg-blue-50 text-blue-700 dark:border-blue-500/20 dark:bg-blue-500/10 dark:text-blue-400";
/** What happened, by message type (the types SupportTicketService writes). */
const EVENTS: Record<string, [label: string, className: string]> = {
  INITIAL: ["Khởi tạo yêu cầu", "border-teal-200 bg-teal-50 text-teal-700 dark:border-teal-500/20 dark:bg-teal-500/10 dark:text-teal-400"],
  ASSIGNMENT: ["Phân công", "border-indigo-200 bg-indigo-50 text-indigo-700 dark:border-indigo-500/20 dark:bg-indigo-500/10 dark:text-indigo-400"],
  TRANSFER: ["Chuyển phòng ban", "border-amber-200 bg-amber-50 text-amber-700 dark:border-amber-500/20 dark:bg-amber-500/10 dark:text-amber-400"],
  STAFF_REPORT: ["Báo cáo chưa xử lý được", "border-rose-200 bg-rose-50 text-rose-700 dark:border-rose-500/20 dark:bg-rose-500/10 dark:text-rose-400"],
  STAFF_COMPLETION: ["Báo cáo kết quả nội bộ", "border-purple-200 bg-purple-50 text-purple-700 dark:border-purple-500/20 dark:bg-purple-500/10 dark:text-purple-400"],
  INTERNAL_NOTE: ["Ghi chú nội bộ", "border-border bg-muted text-muted-foreground"],
  RESOLUTION: ["Kết quả gửi khách hàng", "border-emerald-200 bg-emerald-50 text-emerald-700 dark:border-emerald-500/20 dark:bg-emerald-500/10 dark:text-emerald-400"],
};
/** Some old rows keep only the file name; that is not something an img can show. */
const images = (urls?: string[], single?: string | null) =>
  Array.from(new Set(urls?.length ? urls : single ? [single] : [])).filter((url) => /^(data:image\/|https?:\/\/|blob:)/.test(url.trim()));

/** Ban Giám Đốc: one customer ticket from the request to the result, then the next step: assign, or report the result (where it can be deleted). */
export default function CustomerTicketDetailPage() {
  const id = Number(useParams<{ id: string }>()?.id);
  const router = useRouter();
  const allowed = isTicketDirector(useInternalUser().permissions);
  const [ticket, setTicket] = useState<TicketDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");
  const [image, setImage] = useState<string | null>(null);

  const load = useCallback(async () => {
    if (!allowed) return;
    setLoading(true);
    setError("");
    try {
      setTicket(await directorTicketApi.getById(id));
    } catch (err) {
      setError(err instanceof Error ? err.message : "Không tải được ticket.");
    } finally {
      setLoading(false);
    }
  }, [allowed, id]);
  // eslint-disable-next-line react-hooks/set-state-in-effect -- loads the ticket once
  useEffect(() => { void load(); }, [load]);

  const thumbnails = (urls: string[], className: string) => urls.length > 0 && (
    <div className="flex flex-wrap gap-3">
      {urls.map((url, index) => (
        <button key={index} type="button" onClick={() => setImage(url)} title="Xem ảnh lớn"
          className="overflow-hidden rounded-xl border bg-muted transition-all hover:ring-2 hover:ring-primary">
          {/* eslint-disable-next-line @next/next/no-img-element -- images are data URLs */}
          <img src={url} alt={`Ảnh đính kèm ${index + 1}`} className={cn("object-cover", className)} />
        </button>
      ))}
    </div>
  );

  if (!allowed) return (
    <div className="flex flex-col items-center justify-center min-h-[400px] p-6 text-center">
      <Headset className="w-12 h-12 text-muted-foreground/40 mb-3" />
      <h2 className="text-lg font-semibold text-foreground mb-1">Không có quyền truy cập</h2>
      <p className="text-sm text-muted-foreground max-w-md">Màn hình này chỉ dành cho Ban Giám Đốc.</p>
    </div>
  );

  const first = ticket?.messages?.find((message) => message.ticketMessageType === "INITIAL");
  const requestImages = Array.from(new Set([...images(ticket?.attachmentUrls, ticket?.attachmentUrl), ...images(first?.attachmentUrls, first?.ticketMessageAttachmentUrl)]));
  const facts: [string, string | null | undefined][] = ticket ? [
    ["Khách hàng", ticket.createdByName || ticket.tenantName],
    ["Số điện thoại", ticket.tenantCode],
    ["Dịch vụ", ticket.serviceName || ticket.module],
    ["Phòng ban", ticket.department],
    ["Trưởng phòng", ticket.departmentHeadName],
    ["Nhân viên phụ trách", ticket.assignedEmployeeName || "Chưa phân công"],
    ["Gửi lúc", ticketTime(ticket.createdAt)],
    ["Hoàn thành lúc", ticket.ticketResolvedAt ? ticketTime(ticket.ticketResolvedAt) : "Chưa hoàn thành"],
  ] : [];

  return (
    <div className="grow overflow-y-auto bg-slate-50/50 p-4 lg:p-8 dark:bg-background">
      <div className="mx-auto max-w-6xl space-y-6">
        {loading ? (
          <Card className="border-border p-12 text-center text-sm text-muted-foreground shadow-xs">
            <Loader2 className="mx-auto mb-2 size-6 animate-spin text-primary" />
            Đang tải ticket...
          </Card>
        ) : !ticket || error ? (
          <Card className="space-y-3 border-border p-12 text-center shadow-xs">
            <p role="alert" className="text-sm text-muted-foreground">{error || "Không tìm thấy ticket."}</p>
            <div className="flex justify-center gap-2">
              <Button variant="outline" size="sm" onClick={() => router.push(CUSTOMER_TICKETS_PATH)}>Quay lại danh sách</Button>
              <Button variant="outline" size="sm" onClick={() => void load()}>Thử lại</Button>
            </div>
          </Card>
        ) : (
          <>
            <div className="flex flex-col gap-4 rounded-xl border bg-card p-5 shadow-xs md:flex-row md:items-start md:justify-between">
              <div className="min-w-0 space-y-1.5">
                <button type="button" onClick={() => router.push(CUSTOMER_TICKETS_PATH)}
                  className="inline-flex items-center gap-1.5 text-xs font-medium text-muted-foreground hover:text-foreground">
                  <ArrowLeft className="size-3.5" />
                  Quay lại danh sách ticket
                </button>
                <div className="flex flex-wrap items-center gap-2.5">
                  <span className="font-mono text-xl font-bold text-primary">#{ticket.ticketCode}</span>
                  <TicketStatusBadge status={ticket.ticketStatus} />
                  <TicketPriorityBadge priority={ticket.ticketPriority} />
                </div>
                <h1 className="text-lg font-bold text-foreground break-words">{ticket.ticketSubject}</h1>
              </div>
              <TicketNextStep status={ticket.ticketStatus} onOpen={(tab) => router.push(ticketTaskHref(id, tab))} />
            </div>

            <Card className="border-border shadow-xs">
              <CardHeader className="border-b pb-3">
                <CardTitle className="flex items-center gap-2 text-base font-bold"><FileText className="size-5 text-primary" />Thông tin ticket</CardTitle>
              </CardHeader>
              <CardContent className="space-y-5 pt-4">
                <dl className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
                  {facts.map(([label, value]) => (
                    <div key={label} className="min-w-0">
                      <dt className="text-xs text-muted-foreground">{label}</dt>
                      <dd className="mt-0.5 text-sm font-medium text-foreground break-words">{value || "—"}</dd>
                    </div>
                  ))}
                </dl>
                <div className="space-y-2">
                  <h2 className="text-xs font-semibold text-muted-foreground">Nội dung khách hàng gửi</h2>
                  <p className="rounded-xl border bg-muted/40 p-4 text-sm leading-relaxed whitespace-pre-wrap break-words text-foreground">{ticket.ticketDescription || "—"}</p>
                  {thumbnails(requestImages, "h-32 w-44")}
                </div>
                {ticket.ticketResolution && (
                  <div className="space-y-2">
                    <h2 className="text-xs font-semibold text-muted-foreground">Kết quả xử lý</h2>
                    <p className="rounded-xl border border-emerald-200 bg-emerald-50/70 p-4 text-sm leading-relaxed whitespace-pre-wrap break-words text-emerald-950 dark:border-emerald-800 dark:bg-emerald-950/30 dark:text-emerald-100">{ticket.ticketResolution}</p>
                  </div>
                )}
              </CardContent>
            </Card>

            <Card className="border-border shadow-xs">
              <CardHeader className="border-b pb-3">
                <CardTitle className="flex items-center gap-2 text-base font-bold"><Users className="size-5 text-primary" />Người xử lý</CardTitle>
              </CardHeader>
              <CardContent className="space-y-2 pt-4">
                {!ticket.assignments?.length ? <p className="text-sm text-muted-foreground">Chưa có ai được giao ticket này.</p>
                  : ticket.assignments.map((a, index) => (
                    <div key={`${a.ticketSupportEmployeeId}-${index}`} className={cn("flex flex-wrap items-center justify-between gap-2 rounded-xl border p-3", a.unassignedAt && "bg-muted/40")}>
                      <div className="space-y-0.5">
                        <p className="text-sm font-semibold text-foreground">{a.employeeName}{a.employeeCode && <span className="ml-1.5 font-mono text-xs font-normal text-muted-foreground">({a.employeeCode})</span>}</p>
                        <p className="text-xs text-muted-foreground">
                          Giao lúc {ticketTime(a.assignedAt)}{a.assignedByName && ` • Bởi ${a.assignedByName}`}{a.unassignedAt && ` • Bàn giao lúc ${ticketTime(a.unassignedAt)}`}
                        </p>
                      </div>
                      <Badge variant="outline">{a.assignmentRole === "DEPARTMENT_HEAD" ? "Trưởng phòng" : "Nhân viên"} • {a.unassignedAt ? "đã bàn giao" : "đang phụ trách"}</Badge>
                    </div>
                  ))}
              </CardContent>
            </Card>

            <Card className="border-border shadow-xs">
              <CardHeader className="border-b pb-3">
                <CardTitle className="flex items-center gap-2 text-base font-bold"><History className="size-5 text-primary" />Lịch sử xử lý</CardTitle>
              </CardHeader>
              <CardContent className="space-y-3 pt-4">
                {!ticket.messages?.length ? <p className="text-sm text-muted-foreground">Chưa có hoạt động nào.</p>
                  : ticket.messages.map((message, index) => {
                    const [label, className] = EVENTS[message.ticketMessageType] ?? ["Trao đổi với khách hàng", BLUE];
                    return (
                      <div key={`${message.ticketMessageId}-${index}`} className="space-y-2 rounded-xl border bg-background p-3.5">
                        <div className="flex flex-wrap items-center justify-between gap-2">
                          <div className="flex flex-wrap items-center gap-2">
                            <span className="text-sm font-semibold text-foreground">{message.senderName}</span>
                            <Badge variant="outline" className={cn("font-medium", className)}>{label}</Badge>
                          </div>
                          <span className="flex items-center gap-1 text-xs text-muted-foreground"><Clock className="size-3" />{ticketTime(message.createdAt)}</span>
                        </div>
                        {message.ticketMessageContent && <p className="text-sm leading-relaxed whitespace-pre-line break-words text-foreground">{message.ticketMessageContent}</p>}
                        {/* The images of the first message are shown above. */}
                        {message.ticketMessageType !== "INITIAL" && thumbnails(images(message.attachmentUrls, message.ticketMessageAttachmentUrl), "h-20 w-28")}
                      </div>
                    );
                  })}
              </CardContent>
            </Card>
          </>
        )}
      </div>

      <Dialog open={image !== null} onOpenChange={(open) => { if (!open) setImage(null); }}>
        <DialogContent className="max-h-[92vh] overflow-auto sm:max-w-5xl">
          <DialogHeader><DialogTitle>Ảnh đính kèm</DialogTitle></DialogHeader>
          {/* eslint-disable-next-line @next/next/no-img-element -- images are data URLs */}
          {image && <img src={image} alt="Ảnh đính kèm" className="mx-auto max-h-[78vh] rounded-lg object-contain" />}
        </DialogContent>
      </Dialog>
    </div>
  );
}
