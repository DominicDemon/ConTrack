import { ContractList } from "@/components/signed-scans/contract-list";

/** The paper-signing queue: contracts signed on paper, waiting for their scan or for it to be checked. */
export default function SignedContractsPage() {
  return (
    <>
      <div>
        <h1 className="text-2xl font-bold tracking-tight text-foreground">Bản ký giấy</h1>
        <p className="mt-1 text-sm text-muted-foreground">
          Bản scan hợp đồng giấy của cả doanh nghiệp và cá nhân. Doanh nghiệp: in hợp đồng đã thống nhất, hai bên ký và đóng dấu, scan
          và tải lên; Hành chính xác nhận thì hợp đồng chuyển sang Đã ký. Cá nhân đã ký OTP: khi cần, in bản đã ký, đóng dấu đỏ rồi nộp
          bản scan từ màn Theo dõi sau ký (nút Tải bản đóng dấu); bản này chỉ lưu thêm vào hồ sơ, ngày ký không đổi.
        </p>
      </div>
      <ContractList />
    </>
  );
}
