import { redirect } from "next/navigation";
/** Quản lý hợp đồng opens on the list of every contract. */
export default function ContractsPage() {
  redirect("/workspace/contracts/drafts");
}
