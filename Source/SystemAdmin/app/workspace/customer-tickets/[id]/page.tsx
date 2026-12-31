"use client";

import { useCallback, useEffect, useState } from "react";
import { useParams, useRouter } from "next/navigation";
import { Headset, Loader2 } from "lucide-react";

import { TicketNextStep, ticketTaskHref } from "@/components/internal/customer-ticket";
import { TicketHeader, TicketInfo } from "@/components/internal/ticket-info";
import { CUSTOMER_TICKETS_PATH, isTicketDirector } from "@/components/internal/internal-nav";
import { useInternalUser } from "@/components/internal/internal-shell";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { directorTicketApi, type TicketDto } from "@/services/internal-ticket-api";
import s from "@/components/internal/workspace.module.css";

/** Ban Giám Đốc: one customer ticket from the request to the result, then the next step: assign, or report the result (where it can be deleted). */
export default function CustomerTicketDetailPage() {
  const id = Number(useParams<{ id: string }>()?.id);
  const router = useRouter();
  const allowed = isTicketDirector(useInternalUser().permissions);
  const [ticket, setTicket] = useState<TicketDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState("");

  const load = useCallback(async () => {
    if (!allowed) return;
    setLoading(true);
    setError("");
    try {
      setTicket(await directorTicketApi.getById(id));
    } catch (err) {
      setError(err instanceof Error ? err.message : "Không tải được yêu cầu.");
    } finally {
      setLoading(false);
    }
  }, [allowed, id]);
  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- loads the ticket once
    void load();
  }, [load]);

  if (!allowed)
    return (
      <div className="flex flex-col items-center justify-center min-h-[400px] p-6 text-center">
        <Headset className="w-12 h-12 text-muted-foreground/40 mb-3" />
        <h2 className="text-lg font-semibold text-foreground mb-1">Không có quyền truy cập</h2>
        <p className="text-sm text-muted-foreground max-w-md">Màn hình này chỉ dành cho Ban Giám Đốc.</p>
      </div>
    );

  return (
    <div className={`${s.page} space-y-6`}>
      {loading ? (
        <Card className="p-12 text-center text-sm text-muted-foreground">
          <Loader2 className="mx-auto mb-2 size-6 animate-spin text-primary" />
          Đang tải yêu cầu…
        </Card>
      ) : !ticket || error ? (
        <Card className="space-y-3 p-12 text-center">
          <p role="alert" className="text-sm text-muted-foreground">
            {error || "Không tìm thấy yêu cầu."}
          </p>
          <div className="flex justify-center gap-2">
            <Button variant="outline" onClick={() => router.push(CUSTOMER_TICKETS_PATH)}>
              Quay lại danh sách
            </Button>
            <Button variant="outline" onClick={() => void load()}>
              Thử lại
            </Button>
          </div>
        </Card>
      ) : (
        <>
          <TicketHeader ticket={ticket} listHref={CUSTOMER_TICKETS_PATH}>
            <TicketNextStep status={ticket.ticketStatus} onOpen={(tab) => router.push(ticketTaskHref(id, tab))} />
          </TicketHeader>
          <TicketInfo ticket={ticket} />
        </>
      )}
    </div>
  );
}
