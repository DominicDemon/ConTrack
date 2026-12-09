import { redirect } from "next/navigation";

/** Thiết lập tham số hợp đồng now lives in the template editor (Quản lý văn bản → Sửa mẫu); old links land there. */
export default function ContractFormatPage() {
  redirect("/workspace/templates");
}
