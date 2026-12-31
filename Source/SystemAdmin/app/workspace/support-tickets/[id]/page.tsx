"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { useVisiblePolling } from "@/hooks/use-visible-polling";
import { onNotificationRefresh } from "../../../../../Shared/notification-navigation";
import { useParams, useRouter, useSearchParams } from "next/navigation";
import {
  AlertTriangle,
  CheckCircle2,
  ClipboardCheck,
  Headset,
  Loader2,
  Lock,
  Send,
  Trash2,
  UserPlus,
} from "lucide-react";
import { toast } from "@/components/ui/sonner";

import { Button } from "@/components/ui/button";
import { StatusBadge } from "@/components/signed-scans/status-badge";
import { Card, CardContent, CardHeader, CardTitle } from "@/components/ui/card";
import { Label } from "@/components/ui/label";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/components/ui/select";
import { Textarea } from "@/components/ui/textarea";
import { TicketHeader, TicketInfo } from "@/components/internal/ticket-info";
import { DeleteTicketDialog, TicketNextStep, ticketTime } from "@/components/internal/customer-ticket";
import { CUSTOMER_TICKETS_PATH } from "@/components/internal/internal-nav";
import { useTicketUser } from "@/components/internal/ticket-user";
import StaffPicker from "@/components/internal/staff-picker";
import TicketTransfer from "@/components/internal/ticket-transfer";
import s from "@/components/internal/workspace.module.css";
import { cn } from "@/lib/utils";
import {
  DepartmentStaffDto,
  ticketApi,
  TicketDto,
  TicketMessageDto,
  TicketPriority,
  TicketStatus,
  TICKET_PRIORITY_LABELS,
} from "@/services/internal-ticket-api";
import { MAX_NOTE_LENGTH } from "../../../../../Shared/note-limits";

const QUICK_RESOLUTION_TEMPLATES = [
  "Phòng ban chuyên môn đã trực tiếp kiểm tra và xử lý hoàn tất yêu cầu của Quý khách trên hệ thống. Quý khách vui lòng đăng nhập và kiểm tra lại dịch vụ.",
  "Sự cố kỹ thuật liên quan đến dịch vụ của Quý khách đã được khắc phục triệt để. Hệ thống hiện hoạt động ổn định bình thường.",
  "Yêu cầu điều chỉnh/hỗ trợ thông tin hợp đồng & dịch vụ của Quý khách đã được thực hiện thành công theo đúng đề nghị.",
];

type AdminTabType = "assign" | "resolve" | "history";
/** Ban Giám Đốc does what a department head does, on the tickets of every department. */
const actsAsHead = (role: string) => role === "DEPARTMENT_HEAD" || role === "DIRECTOR";

export default function AdminSupportTicketDetailPage() {
  const params = useParams<{ id: string }>();
  const searchParams = useSearchParams();
  const router = useRouter();
  const ticketId = Number(params?.id);
  const user = useTicketUser();

  const [ticket, setTicket] = useState<TicketDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [activeTab, setActiveTab] = useState<AdminTabType>(() => {
    // A ticket opens on its information first; the next step is a button there.
    const tab = searchParams?.get("tab");
    return tab === "assign" || tab === "resolve" ? tab : "history";
  });

  const [deleting, setDeleting] = useState(false);

  const [departmentStaff, setDepartmentStaff] = useState<DepartmentStaffDto[]>([]);
  const [loadingStaff, setLoadingStaff] = useState(false);
  const [selectedStaffIds, setSelectedStaffIds] = useState<number[]>([]);
  const [selectedPriority, setSelectedPriority] = useState<TicketPriority>(TicketPriority.Medium);
  const [assignNote, setAssignNote] = useState("");
  const [assigning, setAssigning] = useState(false);

  const [staffResolution, setStaffResolution] = useState("");
  const [staffReportType, setStaffReportType] = useState<"COMPLETED" | "UNRESOLVED">("COMPLETED");
  const [staffCompleting, setStaffCompleting] = useState(false);

  const [headResolution, setHeadResolution] = useState("");
  const [resolving, setResolving] = useState(false);

  const initializedResolutionRef = useRef<boolean>(false);

  const canAccess = Boolean(user?.canAccess);
  const isDirector = user.isDirector;
  const listHref = isDirector ? CUSTOMER_TICKETS_PATH : "/workspace/support-tickets";

  useEffect(() => {
    if (!canAccess) {
      router.replace("/workspace");
    }
  }, [canAccess, router]);

  // The director reads the history on the ticket's own information page (where it can be deleted).
  useEffect(() => {
    if (isDirector && activeTab === "history") router.replace(`${CUSTOMER_TICKETS_PATH}/${ticketId}`);
  }, [isDirector, activeTab, ticketId, router]);

  // Listen to sidebar dropdown selection event
  useEffect(() => {
    const onSelectTab = (ev: Event) => {
      const detail = (ev as CustomEvent<{ tab?: AdminTabType }>).detail;
      if (detail?.tab) {
        setActiveTab(detail.tab);
      }
    };
    window.addEventListener("support-ticket-select-tab", onSelectTab);
    return () => window.removeEventListener("support-ticket-select-tab", onSelectTab);
  }, []);

  // Sync URL ?tab=... parameter
  useEffect(() => {
    const tabParam = searchParams?.get("tab") as AdminTabType | null;
    if (tabParam && ["assign", "resolve", "history"].includes(tabParam)) {
      setActiveTab(tabParam);
    }
  }, [searchParams]);

  // Notify sidebar when activeTab changes
  useEffect(() => {
    if (typeof window !== "undefined") {
      window.sessionStorage.setItem("contrack_support_ticket_tab", activeTab);
      window.dispatchEvent(
        new CustomEvent("support-ticket-tab-changed", {
          detail: { tab: activeTab },
        }),
      );
    }
  }, [activeTab]);

  const loadStaffList = useCallback(async () => {
    if (!canAccess || !ticketId) return;
    setLoadingStaff(true);
    try {
      const staff = await ticketApi.getDepartmentStaff(ticketId);
      setDepartmentStaff(staff);
    } catch {
      toast.error("Không thể tải danh sách nhân sự trong phòng ban");
    } finally {
      setLoadingStaff(false);
    }
  }, [ticketId, canAccess]);

  const loadTicket = useCallback(
    async (silent = false) => {
      if (!canAccess || !Number.isFinite(ticketId) || ticketId <= 0) return;
      if (!silent) setLoading(true);
      try {
        const data = await ticketApi.getById(ticketId);
        if (data) {
          setTicket(data);
          if (!silent) {
            if (data.assignedEmployeeIds && data.assignedEmployeeIds.length > 0) {
              setSelectedStaffIds(data.assignedEmployeeIds);
            } else if (data.assignedEmployeeId) {
              setSelectedStaffIds([data.assignedEmployeeId]);
            }
            if (data.ticketPriority) {
              setSelectedPriority(data.ticketPriority);
            }
          }
          if (!initializedResolutionRef.current && data.ticketResolution) {
            initializedResolutionRef.current = true;
            const resolution = data.ticketResolution;
            setHeadResolution((current) => current || resolution);
            setStaffResolution((current) => current || resolution);
          }
        }
      } catch {
        if (!silent) {
          toast.error("Không tìm thấy yêu cầu hỗ trợ hoặc bạn không có quyền xem yêu cầu này");
          setTicket(null);
        }
      } finally {
        if (!silent) setLoading(false);
      }
    },
    [ticketId, canAccess],
  );

  useEffect(() => {
    void loadTicket(false);
  }, [loadTicket]);

  useEffect(() => onNotificationRefresh(() => void loadTicket(true)), [loadTicket]);

  const refreshTicket = useCallback(() => void loadTicket(true), [loadTicket]);
  useVisiblePolling(refreshTicket, 2500);

  const effectiveRole = ticket?.viewerRole || user?.supportRole || "STAFF";
  const isDepartmentHead = actsAsHead(effectiveRole);
  const isStaff = !isDepartmentHead;
  const isTicketResolved = ticket?.ticketStatus === TicketStatus.Resolved;
  const needsAssignment = ticket?.ticketStatus === TicketStatus.Open;

  // Nhân viên chỉ vào các tab xử lý và lịch sử
  useEffect(() => {
    if (isStaff && activeTab === "assign") {
      setActiveTab("resolve");
    }
  }, [isStaff, activeTab]);

  useEffect(() => {
    if (ticket && isDepartmentHead) {
      void loadStaffList();
    }
  }, [ticket?.ticketSupportId, isDepartmentHead, loadStaffList]);

  const internalReports = (ticket?.messages ?? []).filter(
    (m) =>
      m.ticketMessageType === "STAFF_REPORT" ||
      m.ticketMessageType === "STAFF_COMPLETION" ||
      m.ticketMessageType === "ASSIGNMENT" ||
      m.ticketMessageType === "INTERNAL_NOTE",
  );

  const staffOnlyReports = (ticket?.messages ?? []).filter(
    (m) => m.ticketMessageType === "STAFF_REPORT" || m.ticketMessageType === "STAFF_COMPLETION",
  );

  const toggleStaffSelection = (empId: number) => {
    if (isTicketResolved) return;
    setSelectedStaffIds((prev) => (prev.includes(empId) ? prev.filter((id) => id !== empId) : [...prev, empId]));
  };

  const handleAssignToStaff = async () => {
    if (isTicketResolved) {
      toast.error("Yêu cầu hỗ trợ đã hoàn thành và đóng, không thể phân công.");
      return;
    }
    if (requiresTransferReason && !assignNote.trim()) {
      toast.error("Nhập lý do chuyển người xử lý.");
      return;
    }
    if (selectedStaffIds.length === 0) {
      toast.error("Vui lòng chọn ít nhất 1 nhân sự phụ trách xử lý.");
      return;
    }
    setAssigning(true);
    try {
      const updated = await ticketApi.assignToStaff(ticketId, {
        staffEmployeeId: selectedStaffIds[0],
        staffEmployeeIds: selectedStaffIds,
        priority: selectedPriority,
        note: assignNote.trim(),
      });
      const chosenMembers = departmentStaff.filter((s) => selectedStaffIds.includes(s.employeeId));
      const isOnlyMe = selectedStaffIds.length === 1 && selectedStaffIds[0] === updated.viewerEmployeeId;

      if (isOnlyMe) {
        toast.success("Bạn đã nhận xử lý yêu cầu này!");
        setTicket(updated);
        setAssignNote("");
      } else {
        const names = chosenMembers.map((m) => m.employeeName).join(", ");
        toast.success(
          `Đã phân công xử lý cho: ${names || "nhân sự đã chọn"} (Độ ưu tiên: ${TICKET_PRIORITY_LABELS[selectedPriority]})!`,
        );
        setTicket(updated);
        setAssignNote("");
      }
      // Assigning is done: the next step is the result.
      openTab("resolve");
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Không thể thực hiện phân công xử lý.");
    } finally {
      setAssigning(false);
    }
  };

  const openTab = (tab: AdminTabType) => {
    setActiveTab(tab);
    router.push(`/workspace/support-tickets/${ticketId}?tab=${tab}`, { scroll: false });
  };

  const handleStaffSendToHead = async () => {
    if (isTicketResolved) {
      toast.error("Yêu cầu hỗ trợ đã hoàn thành và đóng.");
      return;
    }
    if (!staffResolution.trim()) {
      toast.error(
        staffReportType === "UNRESOLVED"
          ? "Vui lòng nhập lý do chưa xử lý được để Trưởng phòng nắm thông tin chuyển giao."
          : "Vui lòng nhập nội dung kết quả xử lý trước khi gửi.",
      );
      return;
    }
    setStaffCompleting(true);
    try {
      const updated = await ticketApi.staffComplete(ticketId, {
        resolution: staffResolution.trim(),
        reportType: staffReportType,
      });
      if (staffReportType === "UNRESOLVED") {
        toast.success("Đã gửi báo cáo đề xuất chuyển người xử lý lên Trưởng phòng!");
      } else {
        toast.success("Đã gửi báo cáo kết quả xử lý lên Trưởng phòng!");
      }
      setTicket(updated);
      setHeadResolution(staffResolution.trim());
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Lỗi khi gửi báo cáo lên Trưởng phòng.");
    } finally {
      setStaffCompleting(false);
    }
  };

  const handleSendResultToCustomer = async (contentText: string) => {
    if (isTicketResolved) {
      toast.error("Yêu cầu hỗ trợ đã hoàn thành và đóng.");
      return;
    }
    if (!contentText.trim()) {
      toast.error("Vui lòng nhập nội dung kết quả xử lý để gửi cho khách hàng.");
      return;
    }
    setResolving(true);
    try {
      const updated = await ticketApi.headResolve(ticketId, {
        resolution: contentText.trim(),
        closeTicket: true,
      });
      toast.success("Đã gửi kết quả xử lý cho khách hàng và đóng yêu cầu!");
      setTicket(updated);
    } catch (err) {
      toast.error(err instanceof Error ? err.message : "Lỗi khi gửi kết quả xử lý cho khách hàng.");
    } finally {
      setResolving(false);
    }
  };

  const viewerEmpId = ticket?.viewerEmployeeId || 0;
  const activeAssigneeRecords = (ticket?.assignments ?? []).filter(
    (a) => a.assignmentRole === "ASSIGNEE" && !a.unassignedAt,
  );
  const requiresTransferReason = activeAssigneeRecords.some((a) => !selectedStaffIds.includes(a.employeeId));
  const pastAssigneeRecords = (ticket?.assignments ?? []).filter(
    (a) => a.assignmentRole === "ASSIGNEE" && Boolean(a.unassignedAt),
  );
  const isCurrentlyAssignedStaff =
    !isStaff ||
    ticket?.assignedEmployeeId === viewerEmpId ||
    Boolean(ticket?.assignedEmployeeIds?.includes(viewerEmpId)) ||
    activeAssigneeRecords.some((a) => a.employeeId === viewerEmpId);

  const wasPreviouslyAssignedAndHandedOver =
    isStaff && !isCurrentlyAssignedStaff && pastAssigneeRecords.some((a) => a.employeeId === viewerEmpId);

  if (!canAccess) {
    return (
      <div className="flex flex-col items-center justify-center min-h-[400px] p-6 text-center">
        <Headset className="w-12 h-12 text-muted-foreground/40 mb-3" />
        <h2 className="text-lg font-semibold text-foreground mb-1">Không có quyền truy cập</h2>
        <p className="text-sm text-muted-foreground max-w-md">
          Màn Yêu cầu hỗ trợ chỉ dành cho nhân sự thuộc Phòng Kỹ Thuật & Hỗ Trợ và Phòng Hành Chính - Pháp Chế.
        </p>
      </div>
    );
  }

  /** Internal messages between the department head and the staff, oldest first. */
  const reports = (title: string, messages: TicketMessageDto[], reuse = false) =>
    messages.length > 0 && (
      <div className="space-y-2">
        <p className="text-sm font-semibold text-foreground">{title}</p>
        {messages.map((rep) => {
          const unresolved = rep.ticketMessageType === "STAFF_REPORT";
          return (
            <div key={rep.ticketMessageId} className="space-y-2 rounded-lg border p-3.5">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="text-sm font-semibold text-foreground">{rep.senderName}</span>
                  {unresolved ? (
                    <StatusBadge tone="danger">Chưa xử lý được, cần chuyển người</StatusBadge>
                  ) : rep.ticketMessageType === "STAFF_COMPLETION" ? (
                    <StatusBadge tone="success">Đã báo cáo kết quả</StatusBadge>
                  ) : (
                    <StatusBadge tone="info">Phân công</StatusBadge>
                  )}
                </div>
                <span className="text-xs text-muted-foreground">{ticketTime(rep.createdAt)}</span>
              </div>
              <p className="text-sm leading-relaxed whitespace-pre-line break-words text-foreground">
                {rep.ticketMessageContent}
              </p>
              {reuse && !isTicketResolved && !unresolved && (
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  onClick={() =>
                    setHeadResolution(
                      rep.ticketMessageContent.replace(/^\[BÁO CÁO KẾT QUẢ XỬ LÝ TỪ NHÂN VIÊN\]\s*/i, ""),
                    )
                  }
                >
                  Dùng nội dung này báo khách hàng
                </Button>
              )}
            </div>
          );
        })}
      </div>
    );

  return (
    <div className={`${s.page} space-y-6`}>
      {loading && !ticket ? (
        <Card className="p-12 text-center text-sm text-muted-foreground">
          <Loader2 className="mx-auto mb-2 size-6 animate-spin text-primary" />
          Đang tải yêu cầu…
        </Card>
      ) : !ticket ? (
        <Card className="space-y-3 p-12 text-center">
          <p role="alert" className="text-sm text-muted-foreground">
            Không tìm thấy yêu cầu này hoặc yêu cầu không thuộc phạm vi phụ trách của bạn.
          </p>
          <div className="flex justify-center">
            <Button variant="outline" onClick={() => router.push(listHref)}>
              Quay lại danh sách
            </Button>
          </div>
        </Card>
      ) : (
        <>
          <TicketHeader ticket={ticket} listHref={listHref}>
            {activeTab === "history" && (
              <TicketNextStep status={ticket.ticketStatus} staff={isStaff} onOpen={openTab} />
            )}
            {activeTab === "resolve" && isDepartmentHead && !isTicketResolved && !needsAssignment && (
              <Button type="button" variant="outline" className="gap-1.5" onClick={() => openTab("assign")}>
                <UserPlus className="size-4" />
                Phân công lại
              </Button>
            )}
            {activeTab === "resolve" && isDirector && (
              <Button
                type="button"
                variant="outline"
                className="gap-1.5 text-destructive hover:text-destructive"
                onClick={() => setDeleting(true)}
              >
                <Trash2 className="size-4" />
                Xóa yêu cầu
              </Button>
            )}
          </TicketHeader>

          {isTicketResolved && activeTab !== "history" && (
            <div
              role="status"
              className="flex items-start gap-3 rounded-lg bg-[var(--success-soft)] p-4 text-sm text-foreground"
            >
              <Lock className="mt-0.5 size-4 shrink-0 text-[var(--success-ink)]" />
              <p>
                Yêu cầu đã hoàn thành lúc {ticketTime(ticket.ticketResolvedAt || ticket.updatedAt)} và đã đóng. Bạn chỉ
                xem lại được, không cập nhật thêm.
              </p>
            </div>
          )}

          {/* Phân công: chỉ Trưởng phòng và Ban Giám Đốc */}
          {activeTab === "assign" && isDepartmentHead && (
            <>
              {staffOnlyReports.length > 0 && (
                <Card>
                  <CardContent className="pt-1">
                    {reports("Báo cáo từ nhân viên phụ trách", staffOnlyReports)}
                  </CardContent>
                </Card>
              )}
              <Card>
                <CardHeader className="border-b pb-3">
                  <CardTitle className="flex items-center gap-2 text-base">
                    <UserPlus className="size-5 text-primary" />
                    Phân công xử lý
                  </CardTitle>
                  <p className="text-sm text-muted-foreground">
                    {ticket.department} · Đang phụ trách: {ticket.assignedEmployeeName || "chưa có ai"}
                  </p>
                </CardHeader>
                <CardContent className="space-y-5 pt-5 text-sm">
                  <div className="grid grid-cols-1 gap-5 lg:grid-cols-12">
                    {/* Trưởng phòng tự xử lý, một người, nhiều người, hoặc chuyển sang người khác */}
                    <div className="space-y-2 lg:col-span-7">
                      <div className="flex items-center justify-between gap-2">
                        <Label>Người xử lý *</Label>
                        <span className="text-xs text-muted-foreground">Đã chọn {selectedStaffIds.length} người</span>
                      </div>
                      {loadingStaff ? (
                        <p className="flex items-center gap-2 text-sm text-muted-foreground">
                          <Loader2 className="size-4 animate-spin text-primary" />
                          Đang tải danh sách nhân sự…
                        </p>
                      ) : departmentStaff.length === 0 ? (
                        <p className="text-sm text-muted-foreground">Phòng ban chưa có nhân sự nào nhận việc được.</p>
                      ) : (
                        <StaffPicker
                          staff={departmentStaff}
                          selected={selectedStaffIds}
                          onToggle={toggleStaffSelection}
                          disabled={isTicketResolved}
                          activeIds={activeAssigneeRecords.map((a) => a.employeeId)}
                          pastIds={pastAssigneeRecords.map((a) => a.employeeId)}
                        />
                      )}
                      <p className="text-xs text-muted-foreground">
                        Chọn được nhiều người{isDirector ? ", kể cả chính bạn và Trưởng phòng" : ", kể cả chính bạn"}.
                      </p>
                    </div>

                    <div className="space-y-4 lg:col-span-5">
                      <div className="space-y-2">
                        <Label htmlFor="ticket-priority">Độ ưu tiên</Label>
                        <Select
                          disabled={isTicketResolved}
                          value={selectedPriority}
                          onValueChange={(val) => setSelectedPriority(val as TicketPriority)}
                        >
                          <SelectTrigger id="ticket-priority" className="h-10 w-full bg-card text-sm">
                            <SelectValue placeholder="Chọn độ ưu tiên" />
                          </SelectTrigger>
                          <SelectContent>
                            <SelectItem value={TicketPriority.Urgent}>Khẩn cấp: xử lý ngay</SelectItem>
                            <SelectItem value={TicketPriority.High}>Cao: xử lý trước</SelectItem>
                            <SelectItem value={TicketPriority.Medium}>Bình thường: theo thứ tự</SelectItem>
                            <SelectItem value={TicketPriority.Low}>Thấp: khi xong việc gấp</SelectItem>
                          </SelectContent>
                        </Select>
                      </div>
                      <div className="space-y-2">
                        <Label htmlFor="ticket-assign-note">
                          {requiresTransferReason ? "Lý do chuyển người xử lý *" : "Ghi chú bàn giao"}
                        </Label>
                        <Textarea
                          id="ticket-assign-note"
                          disabled={isTicketResolved}
                          value={assignNote}
                          onChange={(e) => setAssignNote(e.target.value)}
                          className="min-h-[110px] resize-y bg-card text-sm"
                          maxLength={MAX_NOTE_LENGTH}
                        />
                      </div>
                    </div>
                  </div>

                  {!isTicketResolved && (
                    <div className="flex justify-end border-t pt-4">
                      <Button
                        type="button"
                        className="gap-2"
                        onClick={() => void handleAssignToStaff()}
                        disabled={
                          assigning || selectedStaffIds.length === 0 || (requiresTransferReason && !assignNote.trim())
                        }
                      >
                        {assigning ? <Loader2 className="size-4 animate-spin" /> : <UserPlus className="size-4" />}
                        {activeAssigneeRecords.length > 0 ? "Cập nhật phân công" : "Phân công"}
                      </Button>
                    </div>
                  )}
                </CardContent>
              </Card>

              {!isTicketResolved && (
                <TicketTransfer ticket={ticket} staysVisible={isDirector} onTransferred={() => router.push(listHref)} />
              )}
            </>
          )}

          {/* Trưởng phòng: xem báo cáo rồi báo kết quả cho khách */}
          {activeTab === "resolve" && isDepartmentHead && needsAssignment && (
            <Card className="p-8 text-center">
              <div>
                <p className="text-sm font-semibold text-foreground">Yêu cầu này chưa được phân công</p>
                <p className="mt-1 mb-4 text-sm text-muted-foreground">
                  Phân công người xử lý trước (có thể chọn chính bạn), rồi mới báo kết quả cho khách hàng.
                </p>
                <Button type="button" className="gap-1.5" onClick={() => openTab("assign")}>
                  <UserPlus className="size-4" />
                  Phân công xử lý
                </Button>
              </div>
            </Card>
          )}
          {activeTab === "resolve" && isDepartmentHead && !needsAssignment && (
            <Card>
              <CardHeader className="border-b pb-3">
                <CardTitle className="flex items-center gap-2 text-base">
                  <CheckCircle2 className="size-5 text-primary" />
                  Báo kết quả cho khách hàng
                </CardTitle>
                <p className="text-sm text-muted-foreground">
                  Người phụ trách: {ticket.assignedEmployeeName || "chưa có ai"}
                </p>
              </CardHeader>
              <CardContent className="space-y-5 pt-4 text-sm">
                {reports("Báo cáo từ nhân viên", staffOnlyReports, true)}
                {!isTicketResolved && (
                  <div className="space-y-2">
                    <Label>Mẫu trả lời nhanh</Label>
                    <div className="flex flex-wrap gap-2">
                      {QUICK_RESOLUTION_TEMPLATES.map((tpl, idx) => (
                        <button
                          key={idx}
                          type="button"
                          title={tpl}
                          onClick={() => setHeadResolution(tpl)}
                          className="max-w-full truncate rounded-lg border bg-card px-3 py-2 text-left text-xs text-foreground transition-colors hover:bg-accent"
                        >
                          {tpl.slice(0, 62)}…
                        </button>
                      ))}
                    </div>
                  </div>
                )}
                <div className="space-y-2">
                  <Label htmlFor="ticket-head-result">Nội dung gửi khách hàng</Label>
                  <Textarea
                    id="ticket-head-result"
                    disabled={isTicketResolved}
                    value={headResolution}
                    onChange={(e) => setHeadResolution(e.target.value)}
                    className="min-h-[150px] resize-y bg-card text-sm leading-relaxed"
                    maxLength={MAX_NOTE_LENGTH}
                  />
                </div>
                {!isTicketResolved && (
                  <div className="flex justify-end">
                    <Button
                      type="button"
                      className="gap-2"
                      onClick={() => void handleSendResultToCustomer(headResolution)}
                      disabled={resolving || !headResolution.trim()}
                    >
                      {resolving ? <Loader2 className="size-4 animate-spin" /> : <Send className="size-4" />}
                      Gửi kết quả và đóng yêu cầu
                    </Button>
                  </div>
                )}
              </CardContent>
            </Card>
          )}

          {/* Nhân viên: chỉ báo cáo lên Trưởng phòng, không nhắn khách hàng */}
          {activeTab === "resolve" && isStaff && (
            <Card>
              <CardHeader className="border-b pb-3">
                <CardTitle className="flex flex-wrap items-center gap-2 text-base">
                  <ClipboardCheck className="size-5 text-primary" />
                  Báo cáo kết quả cho Trưởng phòng
                  {wasPreviouslyAssignedAndHandedOver && <StatusBadge tone="neutral">Đã bàn giao, chỉ xem</StatusBadge>}
                </CardTitle>
              </CardHeader>
              <CardContent className="space-y-5 pt-4 text-sm">
                {reports("Trao đổi nội bộ", internalReports)}
                {isTicketResolved ? (
                  <div className="space-y-2">
                    <p className="text-sm font-semibold text-foreground">Kết quả đã gửi khách hàng</p>
                    <p className="rounded-lg bg-[var(--success-soft)] p-4 leading-relaxed whitespace-pre-wrap break-words text-foreground">
                      {ticket.ticketResolution || "Yêu cầu hỗ trợ đã hoàn thành."}
                    </p>
                  </div>
                ) : !isCurrentlyAssignedStaff ? (
                  <p className="rounded-lg bg-[var(--warning-soft)] p-4 text-foreground">
                    Yêu cầu này đã được chuyển cho <strong>{ticket.assignedEmployeeName || "nhân sự khác"}</strong> xử
                    lý tiếp. Bạn chỉ theo dõi được tiến độ và lịch sử.
                  </p>
                ) : (
                  <>
                    <div className="space-y-2">
                      <Label>Tình trạng công việc</Label>
                      <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                        {(
                          [
                            ["COMPLETED", CheckCircle2, "Đã xử lý xong", "Trưởng phòng duyệt rồi báo khách hàng."],
                            [
                              "UNRESOLVED",
                              AlertTriangle,
                              "Chưa xử lý được",
                              "Trưởng phòng chuyển người khác hoặc tự xử lý.",
                            ],
                          ] as const
                        ).map(([type, Icon, title, hint]) => (
                          <button
                            key={type}
                            type="button"
                            aria-pressed={staffReportType === type}
                            onClick={() => setStaffReportType(type)}
                            className={cn(
                              "flex items-start gap-2.5 rounded-lg border p-3 text-left transition-colors",
                              staffReportType === type
                                ? "border-primary bg-secondary ring-1 ring-primary"
                                : "border-border bg-card hover:bg-accent",
                            )}
                          >
                            <Icon
                              className={cn(
                                "mt-0.5 size-4 shrink-0",
                                staffReportType === type ? "text-primary" : "text-muted-foreground",
                              )}
                            />
                            <span>
                              <span className="block text-sm font-semibold text-foreground">{title}</span>
                              <span className="block text-xs text-muted-foreground">{hint}</span>
                            </span>
                          </button>
                        ))}
                      </div>
                    </div>
                    <div className="space-y-2">
                      <Label htmlFor="ticket-staff-result">
                        {staffReportType === "UNRESOLVED"
                          ? "Lý do chưa xử lý được và nội dung bàn giao *"
                          : "Kết quả xử lý *"}
                      </Label>
                      <Textarea
                        id="ticket-staff-result"
                        value={staffResolution}
                        onChange={(e) => setStaffResolution(e.target.value)}
                        className="min-h-[150px] resize-y bg-card text-sm leading-relaxed"
                        maxLength={MAX_NOTE_LENGTH}
                      />
                    </div>
                    <div className="flex justify-end">
                      <Button
                        type="button"
                        className="gap-2"
                        onClick={() => void handleStaffSendToHead()}
                        disabled={staffCompleting || !staffResolution.trim()}
                      >
                        {staffCompleting ? <Loader2 className="size-4 animate-spin" /> : <Send className="size-4" />}
                        Gửi Trưởng phòng
                      </Button>
                    </div>
                  </>
                )}
              </CardContent>
            </Card>
          )}

          {activeTab === "history" && <TicketInfo ticket={ticket} />}
        </>
      )}

      <DeleteTicketDialog
        ticket={deleting ? ticket : null}
        onClose={() => setDeleting(false)}
        onDeleted={() => router.replace(listHref)}
      />
    </div>
  );
}
