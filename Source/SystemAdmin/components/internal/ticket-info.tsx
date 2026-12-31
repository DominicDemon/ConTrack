"use client";

import { useState, type ReactNode } from "react";
import Link from "next/link";
import { ArrowLeft, Clock, FileText, History, Users, ZoomIn, ZoomOut } from "lucide-react";

import { StatusBadge } from "@/components/signed-scans/status-badge";
import type { StatusTone } from "@/components/signed-scans/format";
import { TicketPriorityBadge, TicketStatusBadge, ticketTime } from "@/components/internal/customer-ticket";
import { Button } from "@/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Dialog, DialogContent, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { cn } from "@/lib/utils";
import type { TicketDto } from "@/services/internal-ticket-api";
import s from "./workspace.module.css";

/** What happened, by message type (the types SupportTicketService writes). */
const EVENTS: Record<string, [label: string, tone: StatusTone]> = {
  INITIAL: ["Khởi tạo yêu cầu", "neutral"],
  ASSIGNMENT: ["Phân công", "info"],
  TRANSFER: ["Chuyển phòng ban", "pending"],
  STAFF_REPORT: ["Báo cáo chưa xử lý được", "danger"],
  STAFF_COMPLETION: ["Báo cáo kết quả nội bộ", "info"],
  INTERNAL_NOTE: ["Ghi chú nội bộ", "neutral"],
  RESOLUTION: ["Kết quả gửi khách hàng", "success"],
};
/** Some old rows keep only the file name; that is not something an img can show. */
const images = (urls?: string[], single?: string | null) =>
  Array.from(new Set(urls?.length ? urls : single ? [single] : [])).filter((url) =>
    /^(\/api\/|data:image\/|https?:\/\/|blob:)/.test(url.trim()),
  );

/** The top of every page about one ticket: back to the list, code, subject, badges, and the actions of the page on the right. */
export function TicketHeader({
  ticket,
  listHref,
  children,
}: {
  ticket: TicketDto;
  listHref: string;
  children?: ReactNode;
}) {
  return (
    <div>
      <Link href={listHref} className={s.signingBack}>
        <ArrowLeft size={16} /> Yêu cầu hỗ trợ
      </Link>
      <div className={s.titleRow}>
        <div className="min-w-0">
          <span className={s.eyebrow}>{ticket.ticketCode}</span>
          <h1 className="break-words">{ticket.ticketSubject}</h1>
          <div className="mt-2 flex flex-wrap items-center gap-2">
            <TicketStatusBadge status={ticket.ticketStatus} />
            <TicketPriorityBadge priority={ticket.ticketPriority} named />
          </div>
        </div>
        {children && <div className="flex shrink-0 flex-wrap gap-2">{children}</div>}
      </div>
    </div>
  );
}

/** The request, who handles it, and everything that happened: the same for Ban Giám Đốc, department heads and staff. */
export function TicketInfo({ ticket }: { ticket: TicketDto }) {
  const [image, setImage] = useState<string | null>(null);
  const [zoom, setZoom] = useState(1);
  const show = (url: string | null) => {
    setZoom(1);
    setImage(url);
  };

  const thumbnails = (urls: string[], className: string) =>
    urls.length > 0 && (
      <div className="flex flex-wrap gap-3">
        {urls.map((url, index) => (
          <button
            key={index}
            type="button"
            onClick={() => show(url)}
            title="Xem ảnh lớn"
            className="overflow-hidden rounded-lg border bg-muted transition-all hover:ring-2 hover:ring-primary"
          >
            {/* eslint-disable-next-line @next/next/no-img-element -- images need the session, and older ones are data URLs */}
            <img src={url} alt={`Ảnh đính kèm ${index + 1}`} className={cn("object-cover", className)} />
          </button>
        ))}
      </div>
    );

  const first = ticket.messages?.find((message) => message.ticketMessageType === "INITIAL");
  const requestImages = Array.from(
    new Set([
      ...images(ticket.attachmentUrls, ticket.attachmentUrl),
      ...images(first?.attachmentUrls, first?.ticketMessageAttachmentUrl),
    ]),
  );
  const facts: [string, string | null | undefined][] = [
    ["Khách hàng", ticket.createdByName || ticket.tenantName],
    ["Số điện thoại", ticket.tenantCode],
    ["Dịch vụ", ticket.serviceName || ticket.module],
    ["Phòng ban", ticket.department],
    ["Trưởng phòng", ticket.departmentHeadName],
    ["Nhân viên phụ trách", ticket.assignedEmployeeName || "Chưa phân công"],
    ["Gửi lúc", ticketTime(ticket.createdAt)],
    ["Hoàn thành lúc", ticket.ticketResolvedAt ? ticketTime(ticket.ticketResolvedAt) : "Chưa hoàn thành"],
  ];

  return (
    <>
      <Card>
        <CardHeader className="border-b pb-3">
          <CardTitle className="flex items-center gap-2 text-base">
            <FileText className="size-5 text-primary" />
            Thông tin yêu cầu
          </CardTitle>
        </CardHeader>
        <CardContent className="space-y-5 pt-4">
          <dl className="grid grid-cols-2 gap-4 lg:grid-cols-4">
            {facts.map(([label, value]) => (
              <div key={label} className="min-w-0">
                <dt className="text-xs text-muted-foreground">{label}</dt>
                <dd className="mt-0.5 text-sm font-medium text-foreground break-words">{value || "—"}</dd>
              </div>
            ))}
          </dl>
          <div className="space-y-2">
            <h2 className="text-xs font-semibold text-muted-foreground">Nội dung khách hàng gửi</h2>
            <p className="rounded-lg border bg-muted/40 p-4 text-sm leading-relaxed whitespace-pre-wrap break-words text-foreground">
              {ticket.ticketDescription || "—"}
            </p>
            {thumbnails(requestImages, "h-32 w-44")}
          </div>
          {ticket.ticketResolution && (
            <div className="space-y-2">
              <h2 className="text-xs font-semibold text-muted-foreground">Kết quả xử lý</h2>
              <p className="rounded-lg bg-[var(--success-soft)] p-4 text-sm leading-relaxed whitespace-pre-wrap break-words text-foreground">
                {ticket.ticketResolution}
              </p>
            </div>
          )}
        </CardContent>
      </Card>

      <Card>
        <CardHeader className="border-b pb-3">
          <CardTitle className="flex items-center gap-2 text-base">
            <Users className="size-5 text-primary" />
            Người xử lý
          </CardTitle>
        </CardHeader>
        <CardContent className="space-y-2 pt-4">
          {!ticket.assignments?.length ? (
            <p className="text-sm text-muted-foreground">Chưa có ai được giao yêu cầu này.</p>
          ) : (
            ticket.assignments.map((a, index) => (
              <div
                key={`${a.ticketSupportEmployeeId}-${index}`}
                className={cn(
                  "flex flex-wrap items-center justify-between gap-2 rounded-lg border p-3",
                  a.unassignedAt && "bg-muted/40",
                )}
              >
                <div className="space-y-0.5">
                  <p className="text-sm font-semibold text-foreground">
                    {a.employeeName}
                    {a.employeeCode && (
                      <span className="ml-1.5 text-xs font-normal text-muted-foreground">({a.employeeCode})</span>
                    )}
                  </p>
                  <p className="text-xs text-muted-foreground">
                    {a.assignmentRole === "DEPARTMENT_HEAD" ? "Trưởng phòng" : "Nhân viên"} · Giao lúc{" "}
                    {ticketTime(a.assignedAt)}
                    {a.assignedByName && ` · Bởi ${a.assignedByName}`}
                    {a.unassignedAt && ` · Bàn giao lúc ${ticketTime(a.unassignedAt)}`}
                  </p>
                </div>
                <StatusBadge tone={a.unassignedAt ? "neutral" : "info"}>
                  {a.unassignedAt ? "Đã bàn giao" : "Đang phụ trách"}
                </StatusBadge>
              </div>
            ))
          )}
        </CardContent>
      </Card>

      <Card>
        <CardHeader className="border-b pb-3">
          <CardTitle className="flex items-center gap-2 text-base">
            <History className="size-5 text-primary" />
            Lịch sử xử lý
          </CardTitle>
        </CardHeader>
        <CardContent className="space-y-3 pt-4">
          {!ticket.messages?.length ? (
            <p className="text-sm text-muted-foreground">Chưa có hoạt động nào.</p>
          ) : (
            ticket.messages.map((message, index) => {
              const [label, tone] = EVENTS[message.ticketMessageType] ?? ["Trao đổi với khách hàng", "info"];
              return (
                <div key={`${message.ticketMessageId}-${index}`} className="space-y-2 rounded-lg border p-3.5">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <div className="flex flex-wrap items-center gap-2">
                      <span className="text-sm font-semibold text-foreground">{message.senderName}</span>
                      <StatusBadge tone={tone}>{label}</StatusBadge>
                    </div>
                    <span className="flex items-center gap-1 text-xs text-muted-foreground">
                      <Clock className="size-3" />
                      {ticketTime(message.createdAt)}
                    </span>
                  </div>
                  {message.ticketMessageContent && (
                    <p className="text-sm leading-relaxed whitespace-pre-line break-words text-foreground">
                      {message.ticketMessageContent}
                    </p>
                  )}
                  {/* The images of the first message are shown above. */}
                  {message.ticketMessageType !== "INITIAL" &&
                    thumbnails(images(message.attachmentUrls, message.ticketMessageAttachmentUrl), "h-20 w-28")}
                </div>
              );
            })
          )}
        </CardContent>
      </Card>

      <Dialog
        open={image !== null}
        onOpenChange={(open) => {
          if (!open) show(null);
        }}
      >
        <DialogContent className="max-h-[92vh] sm:max-w-5xl">
          <DialogHeader>
            <DialogTitle>Ảnh đính kèm</DialogTitle>
          </DialogHeader>
          <div className="flex items-center justify-center gap-2">
            <Button
              type="button"
              variant="outline"
              size="icon"
              aria-label="Thu nhỏ"
              disabled={zoom <= 0.5}
              onClick={() => setZoom((z) => z - 0.25)}
            >
              <ZoomOut className="size-4" />
            </Button>
            <span className="min-w-12 text-center text-sm tabular-nums">{Math.round(zoom * 100)}%</span>
            <Button
              type="button"
              variant="outline"
              size="icon"
              aria-label="Phóng to"
              disabled={zoom >= 3}
              onClick={() => setZoom((z) => z + 0.25)}
            >
              <ZoomIn className="size-4" />
            </Button>
          </div>
          <div className="max-h-[70vh] overflow-auto">
            {image && (
              // eslint-disable-next-line @next/next/no-img-element -- images are data URLs
              <img
                src={image}
                alt="Ảnh đính kèm"
                style={{ width: `${zoom * 100}%`, maxWidth: "none" }}
                className={cn("mx-auto rounded-lg object-contain", zoom === 1 && "max-h-[68vh]")}
              />
            )}
          </div>
        </DialogContent>
      </Dialog>
    </>
  );
}
