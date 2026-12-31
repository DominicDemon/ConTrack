"use client";
import { useEffect, useState } from "react";
import Link from "next/link";
import { useParams } from "next/navigation";
import { ArrowLeft, ArrowRight, Check, CircleAlert, Clock3, FileCheck2, RefreshCw } from "lucide-react";
import { useInternalUser } from "@/components/internal/internal-shell";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "@/components/internal/workspace.module.css";
import { fileSize, signerRole, signingCategoryLabel, timelineDetail } from "@/components/contracts/signing-text";
import { internalApi, dateTime, documentStatusLabel, type SigningMonitorDetail } from "@/services/internal-api";

const signatureStatus = (status: number) => (status === 1 ? "Đã ký" : status === 2 ? "Từ chối" : "Đang chờ");

export default function ContractSigningDetailPage() {
  const user = useInternalUser();
  const params = useParams<{ id: string }>();
  const validId = /^\d+$/.test(params.id);
  const [record, setRecord] = useState<SigningMonitorDetail | null>(null);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(true);
  const [reload, setReload] = useState(0);

  useEffect(() => {
    if (!user.canManageAll || !validId) return;
    let active = true;
    void internalApi<SigningMonitorDetail>(`/contract-signing-monitor/${params.id}`)
      .then((data) => {
        if (active) setRecord(data);
      })
      .catch((e) => {
        if (active) setError(e.message);
      })
      .finally(() => {
        if (active) setBusy(false);
      });
    return () => {
      active = false;
    };
  }, [user.canManageAll, params.id, reload, validId]);

  if (!user.canManageAll)
    return (
      <div className={s.page}>
        <p role="alert" className={ui.error}>
          Theo dõi ký chỉ dành cho quản trị viên công ty.
        </p>
      </div>
    );
  if (!validId)
    return (
      <div className={s.page}>
        <p role="alert" className={ui.error}>
          Mã hồ sơ không hợp lệ.
        </p>
      </div>
    );
  if (busy)
    return (
      <div className={s.page}>
        <div className={s.signingEmpty}>Đang tải hồ sơ…</div>
      </div>
    );
  if (error || !record)
    return (
      <div className={s.page}>
        <Link href="/workspace/contracts/signing" className={s.signingBack}>
          <ArrowLeft size={16} /> Danh sách theo dõi ký
        </Link>
        <p role="alert" className={ui.error}>
          {error || "Không tìm thấy hồ sơ."}
        </p>
      </div>
    );

  // The audit rows repeat the steps above them with stored codes; they stay available below, closed.
  const timeline = record.timeline.filter((event) => event.category !== "audit");
  const audit = record.timeline.filter((event) => event.category === "audit");
  const hasSignatureEvents = record.signers.length > 0;
  const signedCount = record.signers.filter((signer) => signer.status === 1).length;
  const signatureRelevant = [3, 4, 5].includes(record.status);

  return (
    <div className={`${s.page} ${s.signingPage}`} data-ui="signing-detail">
      <Link href="/workspace/contracts/signing" className={s.signingBack}>
        <ArrowLeft size={16} /> Theo dõi ký
      </Link>
      <div className={s.signingHeading}>
        <div>
          <div className={s.signingKicker}>
            <FileCheck2 size={15} /> {record.code || `HỒ SƠ #${record.id}`}
          </div>
          <h1>{record.name}</h1>
          <p className={s.muted}>
            {record.customerName} <i>·</i> Phụ trách {record.employeeName}
          </p>
        </div>
        <div style={{ display: "flex", flexWrap: "wrap", gap: 8 }}>
          <Link className={ui.primaryButton} href={`/workspace/contracts/drafts/${encodeURIComponent(record.id)}`}>
            <ArrowRight size={16} />
            {record.status === 0 ? "Mở bản nháp để tiếp tục" : "Mở hồ sơ xử lý"}
          </Link>
          {user.permissions.includes("contract.approve") && record.status === 3 && (
            <Link className={ui.secondaryButton} href="/workspace/contracts/company-signing">
              Hàng đợi ký công ty
            </Link>
          )}
          <button
            className={ui.secondaryButton}
            disabled={busy}
            onClick={() => {
              setBusy(true);
              setError("");
              setReload((v) => v + 1);
            }}
          >
            <RefreshCw size={15} /> Làm mới
          </button>
        </div>
      </div>
      {record.status === 0 && (
        <div className={s.signingNotice} role="status">
          <CircleAlert size={18} />
          <div>
            <strong>Hồ sơ đang là bản nháp</strong>
            <p>Chưa có chữ ký ở trạng thái này. Mở hồ sơ để hoàn thiện nội dung, lưu nháp rồi gửi khách hàng duyệt.</p>
          </div>
        </div>
      )}

      <div className={s.signingDetailStrip}>
        <div>
          <small>Trạng thái hồ sơ</small>
          <strong>{documentStatusLabel[record.status] ?? `Trạng thái ${record.status}`}</strong>
        </div>
        <div>
          <small>Phiên bản</small>
          <strong>
            {record.versionNo}
            {record.versionLocked ? " · Đã khóa" : ""}
          </strong>
        </div>
        <div>
          <small>Chữ ký đã ghi nhận</small>
          <strong>
            {signedCount} / {record.signers.length}
          </strong>
        </div>
        <div>
          <small>Ngày tạo</small>
          <strong>{dateTime(record.createdAt)}</strong>
        </div>
      </div>

      {signatureRelevant && !hasSignatureEvents && (
        <div className={s.signingNotice} role="status">
          <CircleAlert size={18} />
          <div>
            <strong>Chưa có chữ ký điện tử nào</strong>
            <p>Hợp đồng ký giấy thì xem bản ký ở mục Bản ký giấy.</p>
          </div>
        </div>
      )}

      <div className={s.signingDetailGrid}>
        <section className={s.signingSection}>
          <header>
            <div>
              <h2>Các bên ký</h2>
            </div>
          </header>
          {record.signers.length === 0 ? (
            <div className={s.signingSectionEmpty}>Chưa có chữ ký nào.</div>
          ) : (
            <div className={s.signerList}>
              {record.signers.map((signer) => (
                <article key={signer.id} className={s.signerRow}>
                  <div>
                    <span className={s.signerParty}>
                      {signerRole(signer.role)} · Phiên bản {signer.versionNo}
                    </span>
                    <strong>{signer.name}</strong>
                    <small>{signer.title || signer.email || ""}</small>
                  </div>
                  <span
                    className={
                      signer.status === 1
                        ? s.signingStepDone
                        : signer.status === 2
                          ? s.signingWarning
                          : s.signingStepCurrent
                    }
                  >
                    {signer.status === 1 ? <Check size={14} /> : <Clock3 size={14} />} {signatureStatus(signer.status)}
                  </span>
                  {signer.signedAt && <time>{dateTime(signer.signedAt)}</time>}
                  {signer.rejectReason && <p className={s.signerReject}>{signer.rejectReason}</p>}
                </article>
              ))}
            </div>
          )}
        </section>

        <section className={s.signingSection}>
          <header>
            <div>
              <h2>Tệp của hồ sơ</h2>
            </div>
          </header>
          {record.artifacts.length === 0 ? (
            <div className={s.signingSectionEmpty}>Chưa có tệp đính kèm.</div>
          ) : (
            <div className={s.artifactList}>
              {record.artifacts.map((file, index) => (
                <article key={`${file.fileName}-${index}`}>
                  <strong>{file.fileName}</strong>
                  <span>
                    {fileSize(Number(file.size))} · Thêm lúc {dateTime(file.addedAt)}
                    {file.primary ? " · Tệp chính" : ""}
                  </span>
                </article>
              ))}
            </div>
          )}
        </section>
      </div>

      <section className={s.signingTimelineSection}>
        <header>
          <div>
            <h2>Diễn biến hồ sơ</h2>
          </div>
        </header>
        {timeline.length === 0 ? (
          <div className={s.signingSectionEmpty}>Chưa có sự kiện.</div>
        ) : (
          <ol className={s.signingTimeline}>
            {timeline.map((event, index) => (
              <li
                key={`${event.at}-${event.category}-${index}`}
                className={
                  event.state === "failed" ? s.timelineFailed : event.state === "pending" ? s.timelinePending : ""
                }
              >
                <span className={s.timelineMarker}>
                  {event.state === "complete" ? <Check size={12} /> : <Clock3 size={12} />}
                </span>
                <div>
                  <div className={s.timelineMeta}>
                    <span>{signingCategoryLabel[event.category] ?? "Hồ sơ"}</span>
                    <time>{dateTime(event.at)}</time>
                  </div>
                  <strong>{event.title}</strong>
                  {timelineDetail(event) && <p>{timelineDetail(event)}</p>}
                </div>
              </li>
            ))}
          </ol>
        )}
      </section>
      {(audit.length > 0 || record.snapshotHash || record.artifacts.length > 0) && (
        <details className={s.signingTechnical}>
          <summary>Thông tin kỹ thuật để đối chiếu</summary>
          <dl>
            {record.snapshotHash && (
              <div>
                <dt>Mã kiểm tra nội dung phiên bản {record.versionNo}</dt>
                <dd>
                  <code>{record.snapshotHash}</code>
                </dd>
              </div>
            )}
            {record.artifacts.map((file, index) => (
              <div key={`hash-${index}`}>
                <dt>Mã kiểm tra tệp {file.fileName}</dt>
                <dd>
                  <code>{file.sha256}</code>
                </dd>
              </div>
            ))}
            {audit.map((event, index) => (
              <div key={`audit-${index}`}>
                <dt>{dateTime(event.at)}</dt>
                <dd>
                  <code>
                    {event.title.replace(/^Thao tác: /, "")}
                    {event.detail ? ` · ${event.detail}` : ""}
                  </code>
                </dd>
              </div>
            ))}
          </dl>
        </details>
      )}
    </div>
  );
}
