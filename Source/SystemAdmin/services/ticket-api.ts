export enum TicketStatus {
  Open = "Open",
  InProgress = "In_Progress",
  PendingHeadApproval = "PendingHeadApproval",
  Resolved = "Resolved",
}

export const TICKET_STATUS_LABELS: Record<TicketStatus, string> = {
  [TicketStatus.Open]: "Chờ Trưởng phòng tiếp nhận",
  [TicketStatus.InProgress]: "Đang xử lý (Đã giao nhân viên)",
  [TicketStatus.PendingHeadApproval]: "Chờ Trưởng phòng duyệt kết quả",
  [TicketStatus.Resolved]: "Đã hoàn thành",
};

export enum TicketPriority {
  Low = "Low",
  Medium = "Medium",
  High = "High",
  Urgent = "Urgent",
}

export const TICKET_PRIORITY_LABELS: Record<TicketPriority, string> = {
  [TicketPriority.Low]: "Thấp",
  [TicketPriority.Medium]: "Bình thường",
  [TicketPriority.High]: "Cao",
  [TicketPriority.Urgent]: "Khẩn cấp",
};

export interface TicketMessageDto {
  ticketMessageId: number;
  ticketSupportId: number;
  senderCustomerId?: number | null;
  senderEmployeeId?: number | null;
  senderName: string;
  isFromEmployee: boolean;
  ticketMessageContent: string;
  ticketMessageType: string;
  ticketMessageAttachmentUrl?: string | null;
  ticketMessageAttachmentName?: string | null;
  attachmentUrl?: string | null;
  attachmentName?: string | null;
  attachmentUrls?: string[];
  attachmentNames?: string[];
  createdAt: string;
}

export interface TicketEmployeeAssignmentDto {
  ticketSupportEmployeeId: number;
  ticketSupportId: number;
  employeeId: number;
  employeeName: string;
  employeeCode?: string | null;
  employeeEmail?: string | null;
  assignmentRole: string;
  assignedAt: string;
  unassignedAt?: string | null;
  assignedByEmployeeId?: number | null;
  assignedByName?: string | null;
}

export interface DepartmentStaffDto {
  employeeId: number;
  employeeName: string;
  employeeCode?: string | null;
  employeeEmail?: string | null;
  departmentId?: number | null;
  departmentName?: string | null;
  isManager: boolean;
  /** Ban Giám Đốc taking the ticket, not a member of the department. */
  isDirector?: boolean;
  employeePhone?: string | null;
  /** Open tickets this employee is assigned to. */
  activeTicketCount?: number;
}

/** A department a wrongly addressed ticket can go to; without a head it cannot receive tickets. */
export interface TicketTransferTargetDto {
  departmentId: number;
  departmentName: string;
  headName?: string | null;
}

export interface TicketDto {
  ticketSupportId: number;
  customerId?: number | null;
  tenantId?: number | null;
  tenantName: string;
  tenantCode: string;
  ticketCode: string;
  ticketSubject: string;
  ticketDescription: string;
  ticketPriority: TicketPriority;
  ticketStatus: TicketStatus;
  departmentId?: number | null;
  department: string;
  serviceId?: number | null;
  serviceName?: string | null;
  module?: string | null;
  createdByName?: string | null;
  ticketResolution?: string | null;
  ticketResolvedAt?: string | null;
  ticketClosedAt?: string | null;
  createdAt: string;
  updatedAt?: string | null;
  departmentHeadEmployeeId?: number | null;
  departmentHeadName?: string | null;
  assignedEmployeeId?: number | null;
  assignedEmployeeIds?: number[];
  assignedEmployeeName?: string | null;
  assignedAt?: string | null;
  viewerRole?: "DEPARTMENT_HEAD" | "STAFF" | "CUSTOMER" | "SYSADMIN" | string | null;
  viewerEmployeeId?: number | null;
  viewerDepartmentId?: number | null;
  attachmentUrl?: string | null;
  attachmentName?: string | null;
  attachmentUrls?: string[];
  attachmentNames?: string[];
  assignments?: TicketEmployeeAssignmentDto[];
  messages?: TicketMessageDto[];
}

export interface ReplyTicketRequestDto {
  messageContent: string;
  isInternalNote?: boolean;
  attachmentName?: string;
  attachmentUrl?: string;
  attachmentNames?: string[];
  attachmentUrls?: string[];
}

export interface UpdateTicketStatusRequestDto {
  status: TicketStatus;
  resolution?: string;
  assignedEmployeeId?: number;
}
