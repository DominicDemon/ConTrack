import {
  Building2,
  Contact,
  FileSignature,
  FileChartColumnIncreasing,
  Files,
  KeyRound,
  LockKeyhole,
  LayoutDashboard,
  LifeBuoy,
  ScanLine,
  Search,
  UsersRound,
  type LucideIcon,
} from "lucide-react";

/** One screen of the internal workspace (screens not moved to MASTER yet are listed in Backend/docs/REFACTOR-NOI-BO.md). permissions: any one grants it; empty = everyone. */
export type NavItem = { label: string; icon: LucideIcon; href: string; permissions: string[] };

/** Ban Giám Đốc handles the tickets of every department from its own list; a department head keeps Hỗ trợ khách hàng. */
export const CUSTOMER_TICKETS_PATH = "/workspace/customer-tickets";
export const isTicketDirector = (permissions: string[]) => permissions.includes("ticket.oversee");

/** Order follows the departments: Ban Giám Đốc, Kinh doanh, Kỹ thuật, Hành chính - Pháp chế (005-department-roles.sql). */
export const NAV_ITEMS: NavItem[] = [
  { label: "Tổng quan", icon: LayoutDashboard, href: "/workspace", permissions: [] },
  { label: "Quản lý văn bản", icon: Files, href: "/workspace/templates", permissions: ["template.manage"] },
  { label: "Loại văn bản", icon: Files, href: "/workspace/document-categories", permissions: ["template.manage"] },
  { label: "Quy tắc số hợp đồng", icon: Files, href: "/workspace/number-rules", permissions: ["contract.check", "contract.approve"] },
  { label: "Nhân viên & phân quyền", icon: UsersRound, href: "/workspace/admin/employees", permissions: ["employee.manage"] },
  { label: "Phòng ban", icon: Building2, href: "/workspace/admin/departments", permissions: ["department.manage"] },
  { label: "Quản lý hợp đồng", icon: FileSignature, href: "/workspace/contracts", permissions: ["draft.write", "contract.check", "contract.approve", "draft.manage.all"] },
  { label: "Báo cáo hợp đồng", icon: FileChartColumnIncreasing, href: "/workspace/contract-reports", permissions: ["draft.manage.all", "contract.approve"] },
  { label: "Hợp đồng giấy scan", icon: ScanLine, href: "/workspace/scanned-contracts", permissions: ["contract.scanned.view"] },
  { label: "Tìm hợp đồng", icon: Search, href: "/workspace/signed-contracts/search", permissions: ["contract.signed_evidence.view", "contract.scanned.view"] },
  { label: "Key của tôi", icon: LockKeyhole, href: "/workspace/my-key", permissions: ["contract.signed_evidence.view", "contract.scanned.view"] },
  { label: "Quản lý key", icon: KeyRound, href: "/workspace/encryption-keys", permissions: ["system.encryption_key.manage"] },
  { label: "Khách hàng", icon: Contact, href: "/workspace/customers", permissions: ["customer.manage", "customer.manage.all"] },
  // Sản phẩm và dịch vụ (/workspace/catalog) is hidden from the menu and the overview for now; the page still works by its URL.
  // To show it again: { label: "Sản phẩm và dịch vụ", icon: Package, href: "/workspace/catalog", permissions: ["product.read", "product.manage"] }
  { label: "Báo giá", icon: FileSignature, href: "/workspace/quotations", permissions: ["draft.write"] },
  { label: "Ticket khách hàng", icon: LifeBuoy, href: CUSTOMER_TICKETS_PATH, permissions: ["ticket.oversee"] },
  { label: "Hỗ trợ khách hàng", icon: LifeBuoy, href: "/workspace/support-tickets", permissions: ["ticket.handle", "ticket.manage.all"] },
];

/** The legal role receives only existing contract workflow screens, based on its assigned permission. */
const ADMIN_OFFICER_NAV_ITEMS: NavItem[] = [
  { label: "Tổng quan", icon: LayoutDashboard, href: "/workspace", permissions: [] },
  { label: "Quản lý hợp đồng", icon: FileSignature, href: "/workspace/contracts", permissions: ["legal.manage", "contract.read"] },
  { label: "Quản lý văn bản", icon: Files, href: "/workspace/templates", permissions: ["template.read", "template.manage"] },
  // Legal keeps the scans (the signed paper copies are under Quản lý hợp đồng): the same screens as the main menu, each still behind its permission.
  ...NAV_ITEMS.filter(item => ["/workspace/scanned-contracts", "/workspace/signed-contracts/search",
    "/workspace/my-key", "/workspace/encryption-keys"].includes(item.href)),
  // Hành chính manages every customer (customer.manage.all), as Sale manages its own.
  { label: "Khách hàng", icon: Contact, href: "/workspace/customers", permissions: ["customer.manage", "customer.manage.all"] },
  { label: "Hỗ trợ khách hàng", icon: LifeBuoy, href: "/workspace/support-tickets", permissions: ["ticket.handle", "ticket.manage.all"] },
];

/** Screens a set of permissions opens, in menu order. */
export const screensFor = (permissions: string[]) => {
  const items = permissions.includes("legal.manage") ? ADMIN_OFFICER_NAV_ITEMS : NAV_ITEMS;
  return items.filter(item => item.permissions.length === 0 || item.permissions.some(p => permissions.includes(p)));
};

export const isSalesWorkspace = (permissions: string[]) => permissions.includes("draft.write")
  && !["contract.check", "contract.approve", "legal.manage", "employee.manage"].some(permission => permissions.includes(permission));

export function groupedOverviewRole(permissions: string[]) {
  if (permissions.includes("legal.manage")) return "office";
  if (permissions.includes("contract.approve") || permissions.includes("employee.manage")) return "director";
  if (permissions.includes("contract.check")) return "office";
  return null;
}
