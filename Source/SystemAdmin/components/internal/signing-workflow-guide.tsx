import Link from "next/link";
import { Check } from "lucide-react";
import type { DraftRecord, InternalApprovalState, SigningMonitorDetail } from "@/services/internal-api";
import { useInternalUser } from "./internal-shell";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "./workspace.module.css";

export default function SigningWorkflowGuide({
  record,
  direct,
  director = false,
  business,
  approval,
  preSendStage = "DRAFT",
  reviewStatus,
  signingProgress,
  sendReady = false,
  draftIssue,
}: {
  record?: DraftRecord;
  sendReady?: boolean;
  draftIssue?: string | null;
  direct: boolean;
  /** A renewal the Sếp made: the Sếp sends it and signs it, with no Hành chính step. */
  director?: boolean;
  business: boolean;
  approval?: InternalApprovalState | null;
  preSendStage?: string;
  reviewStatus?: string;
  signingProgress?: SigningMonitorDetail | null;
}) {
  const user = useInternalUser();
  const status = record?.status ?? 0;
  const customerWaiting = reviewStatus === "SENT" || reviewStatus === "VIEWED";
  const awaitingInternalApproval = status === 2 && approval?.status === 0;
  const officeApproved = direct || preSendStage === "APPROVED" || preSendStage.startsWith("CUSTOMER_");
  const customerApproved = reviewStatus === "APPROVED";
  const signingComplete = status === 4 || status === 5;
  const paperWaiting = business && status === 3;
  const paperPending = paperWaiting && !!record?.paperEvidencePending;
  const prospect = !record?.customerHasAccount;
  const companySigned =
    signingComplete || !!signingProgress?.signers.some((signer) => signer.party === "Công ty" && signer.status === 1);
  // A person's contract signed by OTP must still file its printed copy with the red seal, checked by Hành chính.
  const stampedFiled = !business && signingComplete && !!record?.stampedCopyStatus;
  const stampedAccepted = !business && signingComplete && record?.stampedCopyStatus === "Accepted";
  const customerSigned =
    signingComplete ||
    !!signingProgress?.signers.some((signer) => signer.party === "Khách hàng" && signer.status === 1);

  const workflowSteps = [
    {
      title: "Hoàn thiện bản nháp",
      detail: !record
        ? "Nhập thông tin rồi bấm Lưu nháp."
        : draftIssue && !customerWaiting && status < 3
          ? draftIssue
          : direct && status === 0 && !sendReady
            ? (record.sendBlockedReason ?? "Hoàn thiện thông tin để gửi khách.")
            : "Phiên bản hợp đồng đã được lưu.",
      done: !!record && (status >= 3 || customerWaiting || (!draftIssue && (!direct || status !== 0 || sendReady))),
      current: !record || (!customerWaiting && !!draftIssue && status < 3) || (direct && status === 0 && !sendReady),
    },
    ...(!direct
      ? [
          {
            title: "Hành chính duyệt trước khi gửi",
            detail: officeApproved
              ? "Hành chính đã duyệt phiên bản này."
              : preSendStage === "OFFICE"
                ? "Đang chờ Hành chính duyệt."
                : preSendStage === "RETURNED"
                  ? "Hành chính trả lại, Sale chỉnh sửa rồi trình lại."
                  : "Sale bấm Trình Hành chính ở khung Duyệt nội bộ.",
            done: officeApproved,
            current: !!record && !draftIssue && !officeApproved,
          },
        ]
      : []),
    {
      title: customerWaiting || customerApproved ? "Khách hàng duyệt nội dung" : "Gửi khách xem",
      detail: customerApproved
        ? "Khách hàng đã đồng ý phiên bản này."
        : customerWaiting
          ? "Đang chờ khách xem và phản hồi."
          : sendReady
            ? "Bấm Gửi khách xem để gửi phiên bản này."
            : "Gửi phiên bản đã hoàn thiện để khách xác nhận nội dung.",
      done: customerApproved,
      current: customerWaiting || sendReady,
    },
    ...(!direct || awaitingInternalApproval
      ? [
          {
            title: "Hành chính duyệt bản chốt",
            detail:
              approval?.status === 1
                ? "Hành chính đã duyệt bản khách đồng ý."
                : awaitingInternalApproval
                  ? "Đang chờ Hành chính duyệt bản khách đã đồng ý."
                  : "Chỉ mở sau khi khách hàng đồng ý.",
            done: approval?.status === 1,
            current: awaitingInternalApproval,
          },
        ]
      : []),
    ...(business
      ? [
          {
            title: "In, ký và đóng dấu đỏ",
            detail: signingComplete
              ? "Hai bên đã ký giấy."
              : paperPending
                ? "Đã nộp bản scan để Hành chính kiểm tra."
                : approval?.status === 1
                  ? "In hợp đồng; đại diện hai bên ký, doanh nghiệp đóng dấu đỏ."
                  : direct
                    ? "Sau khi khách đồng ý, in hợp đồng để hai bên ký và đóng dấu."
                    : "Sau khi Hành chính duyệt bản chốt, in hợp đồng để Sếp ký và khách đóng dấu.",
            done: signingComplete || paperPending,
            current: paperWaiting && !paperPending,
          },
          {
            title: "Lưu bản ký giấy",
            detail: signingComplete
              ? "Bản scan đã được xác nhận, hồ sơ đã ký."
              : paperPending
                ? "Đang chờ Hành chính xác nhận bản ký giấy."
                : "Scan bản đã đóng dấu, tải lên màn Bản ký giấy và xác nhận.",
            done: signingComplete,
            current: paperPending,
          },
        ]
      : [
          {
            title: "Sếp ký cho công ty",
            detail: companySigned
              ? "Sếp đã ký."
              : approval?.signingStarted
                ? "Đang chờ Sếp ký trong hàng đợi Ký phía công ty."
                : director
                  ? "Sau khi khách đồng ý, Sếp bấm Tạo phiên ký rồi ký ở Chờ công ty ký."
                  : direct
                    ? "Sau khi khách đồng ý, Hành chính tạo phiên ký. Sếp mở Chờ công ty ký để ký."
                    : "Hành chính duyệt bản chốt và tạo phiên ký. Sếp mở Chờ công ty ký để ký.",
            done: companySigned,
            current: status === 3 && !companySigned,
          },
          {
            title: "Khách hàng ký",
            detail: customerSigned
              ? "Khách hàng đã ký bằng OTP."
              : companySigned
                ? prospect
                  ? "Công ty đã ký. Khách mở link trong email, xác minh OTP rồi ký."
                  : "Công ty đã ký. Khách đăng nhập Portal, mở hợp đồng và xác minh OTP để ký."
                : prospect
                  ? "Sau khi công ty ký, khách ký ngay trên link đã nhận qua email."
                  : "Sau khi công ty ký, khách đăng nhập Portal để tiếp tục ký.",
            done: customerSigned,
            current: companySigned && !customerSigned,
          },
          {
            title: "In và đóng dấu đỏ",
            detail: stampedFiled
              ? "Đã in, đóng dấu đỏ và nộp bản scan."
              : "Sau khi hai bên ký OTP: in bản đã ký ở màn Theo dõi sau ký và đóng dấu đỏ. Ngày ký không đổi.",
            done: stampedFiled,
            current: customerSigned && signingComplete && !stampedFiled,
          },
          {
            title: "Lưu bản đóng dấu",
            detail: stampedAccepted
              ? "Hành chính đã xác nhận bản đóng dấu, hồ sơ hoàn tất."
              : stampedFiled
                ? "Đang chờ Hành chính xác nhận bản đóng dấu."
                : "Scan bản đã đóng dấu, tải lên màn Bản ký giấy và xác nhận.",
            done: stampedAccepted,
            current: stampedFiled && !stampedAccepted,
          },
        ]),
  ];

  // Only the step to do now is explained; the others say theirs on hover.
  const now =
    workflowSteps.find((step) => step.current) ??
    workflowSteps.find((step) => !step.done) ??
    workflowSteps[workflowSteps.length - 1];

  return (
    <section className={s.workflowGuide} aria-label="Quy trình ký hợp đồng">
      <div className={s.workflowGuideHeader}>
        <strong>Quy trình ký hợp đồng</strong>
        {user.permissions.includes("contract.approve") && !business && approval?.signingStarted && !signingComplete && (
          <Link className={ui.secondaryButton} href="/workspace/contracts/company-signing">
            Mở hàng đợi ký công ty
          </Link>
        )}
      </div>
      <ol className={s.workflowSteps}>
        {workflowSteps.map((step, index) => (
          <li
            key={step.title}
            title={step.detail}
            aria-current={step === now ? "step" : undefined}
            className={`${s.workflowStep} ${step.done ? s.workflowStepDone : step.current ? s.workflowStepCurrent : ""}`}
          >
            <span className={s.workflowStepNumber}>{step.done ? <Check size={13} /> : index + 1}</span>
            <strong>{step.title}</strong>
          </li>
        ))}
      </ol>
      <p className={s.workflowNow}>
        <strong>{now.title}:</strong> {now.detail}
      </p>
    </section>
  );
}
