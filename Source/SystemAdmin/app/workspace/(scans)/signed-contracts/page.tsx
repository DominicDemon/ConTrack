import { ContractList } from "@/components/signed-scans/contract-list";
import s from "@/components/internal/workspace.module.css";

/** The paper-signing queue: contracts signed on paper, waiting for their scan or for it to be checked. */
export default function SignedContractsPage() {
  return (
    <>
      <div className={s.titleRow}>
        <div>
          <span className={s.eyebrow}>Quản lý hợp đồng</span>
          <h1>Bản ký giấy</h1>
        </div>
      </div>
      <ContractList />
    </>
  );
}
