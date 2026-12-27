import { ContractList } from "@/components/signed-scans/contract-list";

/** The paper-signing queue: contracts signed on paper, waiting for their scan or for it to be checked. */
export default function SignedContractsPage() {
  return (
    <>
      <div>
        <h1 className="text-2xl font-bold tracking-tight text-foreground">Bản ký giấy</h1>
      </div>
      <ContractList />
    </>
  );
}
