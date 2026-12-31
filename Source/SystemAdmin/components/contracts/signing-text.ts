import { dateTime, type SigningMonitorDetail } from "@/services/internal-api";

type TimelineEvent = SigningMonitorDetail["timeline"][number];

export const signingCategoryLabel: Record<string, string> = {
  contract: "Hồ sơ",
  review: "Trao đổi",
  approval: "Phê duyệt",
  signature: "Chữ ký",
  identity: "Xác minh",
  link: "Liên kết",
  file: "Tệp",
  audit: "Nhật ký",
};

const SIGNER_ROLE: Record<string, string> = {
  InternalEmployee: "Nhân viên công ty",
  ExternalCustomer: "Khách hàng ký điện tử",
};
export const signerRole = (role: string) => SIGNER_ROLE[role] ?? role;

/** Codes the system stores as the reason of a step; a code without words here is not shown. */
const REASON: Record<string, string> = {
  CUSTOMER_SIGNED: "Khách đã ký xong",
  CUSTOMER_ELECTRONIC_SIGNING: "Dùng để khách ký điện tử",
  NEGOTIATE: "Thương lượng tiếp",
  CLOSE: "Đóng hồ sơ",
};
const APPROVAL: Record<string, string> = { "0": "Đang chờ duyệt", "1": "Đã duyệt", "2": "Đã từ chối" };

export const fileSize = (bytes: number) =>
  bytes >= 1048576
    ? `${(bytes / 1048576).toLocaleString("vi-VN", { maximumFractionDigits: 1 })} MB`
    : `${Math.max(1, Math.round(bytes / 1024)).toLocaleString("vi-VN")} KB`;

/** The detail of a timeline event in words the staff read: no stored codes, ids, byte counts or UTC times. */
export function timelineDetail(event: TimelineEvent): string | null {
  const text = event.detail?.trim();
  if (!text || /^Phiên bản yêu cầu #/.test(text)) return null;
  const approval = /^Trạng thái phê duyệt: (\d+)$/.exec(text);
  if (approval) return APPROVAL[approval[1]] ?? null;
  const expiry = /^Hết hạn: (\d{4}-\d{2}-\d{2}) (\d{2}:\d{2}:\d{2})Z$/.exec(text);
  if (expiry) return `Hết hạn: ${dateTime(`${expiry[1]}T${expiry[2]}Z`)}`;
  const file = /^(.*) · (\d+) byte$/.exec(text);
  if (file) return `${file[1]} · ${fileSize(Number(file[2]))}`;
  return /^[A-Z][A-Z0-9_]+$/.test(text) ? (REASON[text] ?? null) : text;
}
