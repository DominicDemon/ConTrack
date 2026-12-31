export enum TicketStatus {
  Open = "Open",
  InProgress = "In_Progress",
  PendingHeadApproval = "PendingHeadApproval",
  Resolved = "Resolved",
}

export enum TicketPriority {
  Low = "Low",
  Medium = "Medium",
  High = "High",
  Urgent = "Urgent",
}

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

export interface TicketAssignmentDto {
  ticketSupportEmployeeId: number;
  ticketSupportId: number;
  employeeId: number;
  employeeName: string;
  employeeCode?: string | null;
  employeeEmail?: string | null;
  assignmentRole: string; // "DEPARTMENT_HEAD", "ASSIGNEE"
  assignedAt?: string | null;
  unassignedAt?: string | null;
  assignedByEmployeeId?: number | null;
  assignedByName?: string | null;
}

export interface SupportServiceItemDto {
  serviceId: number;
  serviceCode?: string | null;
  serviceName: string;
  description?: string | null;
}

export interface TicketDto {
  ticketSupportId: number;
  customerId?: number | null;
  tenantId?: number | null;
  tenantName: string;
  tenantCode: string;
  createdByName?: string | null;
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
  ticketResolution?: string | null;
  ticketResolvedAt?: string | null;
  ticketClosedAt?: string | null;
  createdAt: string;
  updatedAt?: string | null;
  departmentHeadEmployeeId?: number | null;
  departmentHeadName?: string | null;
  assignedEmployeeId?: number | null;
  assignedEmployeeName?: string | null;
  assignedAt?: string | null;
  viewerRole?: "DEPARTMENT_HEAD" | "STAFF" | "CUSTOMER" | "SYSADMIN" | string | null;
  viewerEmployeeId?: number | null;
  viewerDepartmentId?: number | null;
  attachmentUrl?: string | null;
  attachmentName?: string | null;
  attachmentUrls?: string[];
  attachmentNames?: string[];
  assignments?: TicketAssignmentDto[];
  messages?: TicketMessageDto[];
}

export interface CreateSupportTicketRequestDto {
  subject: string;
  description: string;
  priority?: TicketPriority;
  departmentId?: number;
  department: string;
  serviceId?: number | null;
  serviceName?: string;
  module?: string;
  attachmentNames?: string[];
  attachmentUrls?: string[];
}
