import type { ServerPage } from "@/components/internal/server-list";
import { internalApi } from "./internal-api";
import type {
  DepartmentStaffDto,
  TicketDto,
  TicketPriority,
  TicketTransferTargetDto,
  UpdateTicketStatusRequestDto,
} from "./ticket-api";

// Same names and types as main's ticket-api.ts, served by /api/internal/tickets with the internal session.
// Unlike main's version there is no mock fallback: a failed request is shown to the user instead of sample data.
export * from "./ticket-api";

/** Without messages and images: the detail has them. `counts`: tickets of each status, whatever the filters. */
export type TicketPage = ServerPage<TicketDto> & { departments: string[] };

/** Ban Giám Đốc (ticket.oversee): every ticket customers sent, read only, and deleting one. */
export const directorTicketApi = {
  page: (query = "page=1") => internalApi<TicketPage>(`/director/tickets?${query}`),
  getById: (id: number) => internalApi<TicketDto>(`/director/tickets/${id}`),
  remove: (id: number) => internalApi<void>(`/director/tickets/${id}/delete`, "POST"),
};

export const ticketApi = {
  page: (query = "page=1") => internalApi<TicketPage>(`/tickets?${query}`),
  getById: (id: number) => internalApi<TicketDto>(`/tickets/${id}`),
  updateStatus: async (id: number, payload: UpdateTicketStatusRequestDto) => {
    await internalApi<TicketDto>(`/tickets/${id}/status`, "PATCH", payload);
  },
  getDepartmentStaff: (ticketId: number) => internalApi<DepartmentStaffDto[]>(`/tickets/${ticketId}/staff`),
  assignToStaff: (
    ticketId: number,
    payload: {
      staffEmployeeId?: number;
      staffEmployeeIds?: number[];
      priority?: TicketPriority | string;
      note?: string;
    },
  ) => internalApi<TicketDto>(`/tickets/${ticketId}/assign`, "POST", payload),
  getTransferTargets: (ticketId: number) =>
    internalApi<TicketTransferTargetDto[]>(`/tickets/${ticketId}/transfer-targets`),
  /** Sent to the wrong department: the new head and the customer are told. */
  transfer: (ticketId: number, payload: { departmentId: number; reason: string }) =>
    internalApi<TicketDto>(`/tickets/${ticketId}/transfer`, "POST", payload),
  staffComplete: (
    ticketId: number,
    payload: { resolution: string; reportType?: "COMPLETED" | "UNRESOLVED"; note?: string },
  ) => internalApi<TicketDto>(`/tickets/${ticketId}/staff-complete`, "POST", payload),
  headResolve: (ticketId: number, payload: { resolution: string; messageToCustomer?: string; closeTicket?: boolean }) =>
    internalApi<TicketDto>(`/tickets/${ticketId}/resolve`, "POST", payload),
};
