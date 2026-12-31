"use client";

import { use, useCallback, useEffect, useState } from "react";
import { useVisiblePolling } from "@/hooks/use-visible-polling";
import { onNotificationRefresh } from "../../../../../Shared/notification-navigation";
import Link from "next/link";
import { ArrowLeft, ArrowRightLeft, CheckCircle2, Loader2 } from "lucide-react";
import { toast } from "@/components/ui/sonner";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "@/components/internal/workspace.module.css";
import ImageViewer from "@/components/portal/image-viewer";
import PortalHeader from "@/components/portal/portal-header";
import TicketReopen from "@/components/portal/ticket-reopen";
import { TicketStatusBadge } from "@/components/portal/ticket-status";
import { dateTime } from "@/services/internal-api";
import { customerTicketApi, TicketDto, TicketStatus } from "@/services/portal-ticket-api";

export default function CustomerSupportTicketDetailPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = use(params);
  const ticketId = Number(id);

  const [ticket, setTicket] = useState<TicketDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [previewImage, setPreviewImage] = useState<string | null>(null);

  const loadDetail = useCallback(
    async (silent = false) => {
      if (!silent) setLoading(true);
      try {
        const data = await customerTicketApi.getById(ticketId);
        if (data) {
          setTicket(data);
        }
      } catch {
        if (!silent) {
          toast.error("Không thể tải chi tiết yêu cầu hỗ trợ");
        }
      } finally {
        if (!silent) setLoading(false);
      }
    },
    [ticketId],
  );

  useEffect(() => {
    void loadDetail(false);
  }, [loadDetail]);

  useEffect(() => onNotificationRefresh(() => void loadDetail(true)), [loadDetail]);

  const refreshDetail = useCallback(() => void loadDetail(true), [loadDetail]);
  useVisiblePolling(refreshDetail, 2500);

  if (loading || !ticket)
    return (
      <>
        <PortalHeader loadName />
        <div className={s.page}>
          <Link href="/portal/support" className={s.signingBack}>
            <ArrowLeft size={16} /> Yêu cầu hỗ trợ
          </Link>
          <section className={ui.card}>
            <div className={s.empty}>
              {loading ? (
                <>
                  <Loader2 className="size-6 animate-spin text-primary" />
                  Đang tải yêu cầu…
                </>
              ) : (
                <strong>Không tìm thấy yêu cầu hỗ trợ hoặc bạn không có quyền xem</strong>
              )}
            </div>
          </section>
        </div>
      </>
    );

  const isResolved = ticket.ticketStatus === TicketStatus.Resolved;
  // Sent to the wrong department: the latest move says where it went, who has it and why.
  const transfer = ticket.messages?.filter((m) => m.ticketMessageType === "TRANSFER").at(-1);
  const images = (ticket.attachmentUrls ?? []).filter((u) => /^(data:image|http|\/)/.test(u ?? ""));
  const facts: [string, string][] = [
    ["Dịch vụ", ticket.serviceName || ticket.module || "Dịch vụ chung"],
    ["Phòng ban tiếp nhận", ticket.department],
    ["Trưởng phòng phụ trách", ticket.departmentHeadName || "Đang điều phối"],
    ["Gửi lúc", dateTime(ticket.createdAt)],
    ["Hoàn thành lúc", ticket.ticketResolvedAt ? dateTime(ticket.ticketResolvedAt) : "Chưa hoàn thành"],
  ];

  return (
    <>
      <PortalHeader loadName />
      <div className={s.page}>
        <Link href="/portal/support" className={s.signingBack}>
          <ArrowLeft size={16} /> Yêu cầu hỗ trợ
        </Link>
        <div className={s.titleRow}>
          <div className="min-w-0">
            <span className={s.eyebrow}>{ticket.ticketCode}</span>
            <h1 className="break-words">{ticket.ticketSubject}</h1>
            <div className="mt-2">
              <TicketStatusBadge status={ticket.ticketStatus} />
            </div>
          </div>
        </div>
        <div className="space-y-4">
          {transfer && (
            <section
              className="flex items-start gap-3 rounded-lg p-4 text-sm text-foreground"
              style={{ background: "var(--warning-soft)" }}
            >
              <ArrowRightLeft className="mt-0.5 size-5 shrink-0" style={{ color: "var(--warning-ink)" }} />
              <div className="space-y-1">
                <strong>Yêu cầu của bạn đã được chuyển sang {ticket.department}</strong>
                <p className="whitespace-pre-line">{transfer.ticketMessageContent}</p>
                <p>Bạn không cần gửi lại. Lần sau với nội dung tương tự, hãy chọn {ticket.department}.</p>
                <p className={s.muted}>{dateTime(transfer.createdAt)}</p>
              </div>
            </section>
          )}
          {ticket.ticketResolution && (
            <section
              className="flex items-start gap-3 rounded-lg p-4 text-sm text-foreground"
              style={{ background: "var(--success-soft)" }}
            >
              <CheckCircle2 className="mt-0.5 size-5 shrink-0" style={{ color: "var(--success-ink)" }} />
              <div className="space-y-1">
                <strong>Kết quả từ {ticket.department}</strong>
                <p className="whitespace-pre-line break-words">{ticket.ticketResolution}</p>
              </div>
            </section>
          )}
          {isResolved && <TicketReopen ticketId={ticket.ticketSupportId} onReopened={setTicket} />}
          <div className="grid items-start gap-4 md:grid-cols-3">
            <section className={`${ui.card} md:col-span-2`} style={{ padding: 20 }}>
              <h2 className="mb-3 text-base font-semibold">Nội dung bạn đã gửi</h2>
              <p className="text-sm leading-relaxed whitespace-pre-line break-words">{ticket.ticketDescription}</p>
              {images.length > 0 && (
                <div className="mt-4 grid grid-cols-2 gap-3 sm:grid-cols-3">
                  {images.map((url, index) => (
                    <button
                      key={index}
                      type="button"
                      title="Xem ảnh lớn"
                      onClick={() => setPreviewImage(url)}
                      className="h-40 overflow-hidden rounded-lg border bg-muted transition-all hover:ring-2 hover:ring-primary"
                    >
                      {/* eslint-disable-next-line @next/next/no-img-element -- images are data URLs */}
                      <img src={url} alt={`Ảnh đính kèm ${index + 1}`} className="h-full w-full object-cover" />
                    </button>
                  ))}
                </div>
              )}
            </section>
            <section className={ui.card} style={{ padding: 20 }}>
              <h2 className="mb-3 text-base font-semibold">Thông tin yêu cầu</h2>
              <dl className="grid gap-3 text-sm">
                {facts.map(([label, value]) => (
                  <div key={label}>
                    <dt className="text-xs text-muted-foreground">{label}</dt>
                    <dd className="font-medium break-words">{value}</dd>
                  </div>
                ))}
              </dl>
            </section>
          </div>
        </div>
        <ImageViewer url={previewImage} onClose={() => setPreviewImage(null)} />
      </div>
    </>
  );
}
