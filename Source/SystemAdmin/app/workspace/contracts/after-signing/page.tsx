"use client";
import { Suspense, useEffect, useState, type ReactNode } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { AlarmClock, CheckCircle2, FileCheck2, FilePlus2, Files, Hourglass, PackageCheck, Stamp } from "lucide-react";
import { ListPager } from "@/components/scanned-contracts/list-pager";
import { SummaryCards } from "@/components/ui/custom/summary-cards";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { useInternalUser } from "@/components/internal/internal-shell";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import {
  ConfirmPayment,
  dayText,
  HandoverForm,
  paymentStates,
  PaymentStateBadge,
} from "@/components/internal/payment-state";
import { SignedPdf } from "@/components/internal/signed-pdf";
import { DependentDocumentDialog } from "@/components/internal/dependent-document-dialog";
import { DropdownMenuItem } from "@/components/ui/dropdown-menu";
import { RowMenu } from "@/components/internal/row-menu";
import s from "@/components/internal/workspace.module.css";
import { dateTime, internalApi, money, type EmployeeOption } from "@/services/internal-api";
import { onNotificationRefresh } from "../../../../../Shared/notification-navigation";

type Installment = {
  id: string;
  title: string;
  amount: number;
  dueDate: string | null;
  state: string;
  daysOverdue: number;
  paidAt: string | null;
};
type HandoverChange = {
  at: string;
  by: string;
  oldDate: string | null;
  newDate: string;
  note: string | null;
  reason: string | null;
};
type Row = {
  documentId: string;
  versionId: string;
  code: string;
  name: string;
  customer: string;
  owner: string;
  total: number;
  currency: string;
  paid: number;
  remaining: number;
  state: string;
  next: Installment | null;
  signedOn: string | null;
  effectiveOn: string | null;
  needsHandover: boolean;
  handoverOn: string | null;
  expireOn: string | null;
  installments: Installment[];
  handoverChanges: HandoverChange[];
  versionNo: string;
  paperSigned: boolean;
  canOpenSigned: boolean;
  /** Signed by OTP: its printed copy with the red seal is filed, or may still be added. */
  hasPaperCopy: boolean;
  canAddPaperCopy: boolean;
};
type Page = { items: Row[]; total: number; page: number; pageSize: number; counts: Record<string, number> };

const filters = ["OVERDUE", "DUE_SOON", "WAITING_HANDOVER", "NOT_DUE", "NO_DATE", "COLLECTED", "NO_SCHEDULE"];
const amount = (value: number, currency: string) =>
  `${money(value)} ${currency === "VND" || !currency ? "₫" : currency}`;

export default function AfterSigningPage() {
  return (
    <Suspense fallback={<p role="status">Đang tải hợp đồng…</p>}>
      <AfterSigning />
    </Suspense>
  );
}

/** ?documentId= (a notification, the expiry list) shows that contract alone. */
function AfterSigning() {
  const documentId = useSearchParams().get("documentId");
  return <AfterSigningList key={documentId} documentId={documentId} />;
}

function AfterSigningList({ documentId }: { documentId: string | null }) {
  const user = useInternalUser();
  const [search, setSearch] = useState("");
  const [state, setState] = useState("");
  const [owner, setOwner] = useState("");
  const [method, setMethod] = useState("");
  const [page, setPage] = useState(1);
  const [reload, setReload] = useState(0);
  const [data, setData] = useState<Page | null>(null);
  const [busy, setBusy] = useState(true);
  const [error, setError] = useState("");
  const [employees, setEmployees] = useState<EmployeeOption[]>([]);
  const [openId, setOpenId] = useState<string | null>(null);
  const [pdf, setPdf] = useState<Row | null>(null);
  const [dependent, setDependent] = useState<Row | null>(null);
  useEffect(() => onNotificationRefresh(() => setReload((n) => n + 1)), []);
  useEffect(() => {
    if (user.canManageAll)
      internalApi<EmployeeOption[]>("/employees")
        .then(setEmployees)
        .catch((e) => setError(e.message));
  }, [user.canManageAll]);
  useEffect(() => {
    let active = true;
    const timer = setTimeout(() => {
      const params = new URLSearchParams({ page: String(page) });
      if (search.trim()) params.set("search", search.trim());
      if (state) params.set("state", state);
      if (owner) params.set("ownerId", owner);
      if (method) params.set("method", method);
      if (documentId) params.set("documentId", documentId);
      setBusy(true);
      internalApi<Page>(`/contract-after-signing?${params}`)
        .then((v) => {
          if (active) {
            setData(v);
            setError("");
          }
        })
        .catch((e) => {
          if (active) setError(e.message);
        })
        .finally(() => {
          if (active) setBusy(false);
        });
    }, 250);
    return () => {
      active = false;
      clearTimeout(timer);
    };
  }, [search, state, owner, method, documentId, page, reload]);
  const counts = data?.counts ?? {};
  const filtered = !!(search || state || owner || method);
  const opened = data?.items.find((row) => row.documentId === openId) ?? null;

  const canSeePaper = user.permissions.includes("contract.signed_evidence.view");
  /** What a signed contract also offers beside Chi tiết, each only when this user may do it. */
  const rowActions = (row: Row) =>
    [
      row.paperSigned
        ? canSeePaper && (
            <DropdownMenuItem key="paper" asChild>
              <Link href={`/workspace/signed-contracts/${row.documentId}`}>
                <Files />
                Mở hồ sơ ký giấy
              </Link>
            </DropdownMenuItem>
          )
        : row.canOpenSigned && (
            <DropdownMenuItem key="signed" onSelect={() => setPdf(row)}>
              <FileCheck2 />
              Xem bản đã ký
            </DropdownMenuItem>
          ),
      (row.hasPaperCopy || row.canAddPaperCopy) && canSeePaper && (
        <DropdownMenuItem key="stamped" asChild>
          <Link href={`/workspace/signed-contracts/${row.documentId}`}>
            <Stamp />
            {row.hasPaperCopy ? "Mở bản đóng dấu" : "Tải bản đóng dấu"}
          </Link>
        </DropdownMenuItem>
      ),
      (user.canWrite || user.canCheck) && (
        <DropdownMenuItem key="dependent" onSelect={() => setDependent(row)}>
          <FilePlus2 />
          Tạo văn bản phụ thuộc
        </DropdownMenuItem>
      ),
    ].filter(Boolean);

  return (
    <div className={s.page}>
      <div className={s.titleRow}>
        <div>
          <span className={s.eyebrow}>Quản lý hợp đồng</span>
          <h1>Theo dõi sau ký</h1>
        </div>
      </div>
      <div style={{ marginBottom: 16 }}>
        <SummaryCards
          isLoading={busy && !data}
          count={4}
          items={[
            {
              title: "Quá hạn thanh toán",
              value: counts.OVERDUE ?? 0,
              icon: <AlarmClock size={24} />,
              iconWrapperClassName: "bg-rose-100 text-rose-700 dark:bg-rose-500/15 dark:text-rose-400",
            },
            {
              title: "Sắp đến hạn (7 ngày)",
              value: counts.DUE_SOON ?? 0,
              icon: <Hourglass size={24} />,
              iconWrapperClassName: "bg-amber-100 text-amber-700 dark:bg-amber-500/15 dark:text-amber-400",
            },
            {
              title: "Chờ bàn giao",
              value: counts.WAITING_HANDOVER ?? 0,
              icon: <PackageCheck size={24} />,
              iconWrapperClassName: "bg-blue-100 text-blue-700 dark:bg-blue-500/15 dark:text-blue-400",
            },
            {
              title: "Đã thu đủ",
              value: counts.COLLECTED ?? 0,
              icon: <CheckCircle2 size={24} />,
              iconWrapperClassName: "bg-emerald-100 text-emerald-700 dark:bg-emerald-500/15 dark:text-emerald-400",
            },
          ]}
        />
      </div>
      {error && (
        <p role="alert" className={ui.error} style={{ marginBottom: 16 }}>
          {error}
        </p>
      )}
      <section className={ui.card}>
        {documentId ? (
          <div className={s.toolbar}>
            <Link href="/workspace/contracts/after-signing">Xem tất cả hợp đồng đã ký</Link>
          </div>
        ) : (
          <div className={s.contractFilters}>
            <input
              aria-label="Tìm hợp đồng"
              className={ui.field}
              placeholder="Tên, số hợp đồng hoặc khách hàng…"
              value={search}
              onChange={(e) => {
                setSearch(e.target.value);
                setPage(1);
              }}
            />
            <select
              aria-label="Lọc trạng thái"
              className={ui.field}
              value={state}
              onChange={(e) => {
                setState(e.target.value);
                setPage(1);
              }}
            >
              <option value="">Tất cả trạng thái</option>
              {filters.map((key) => (
                <option key={key} value={key}>
                  {paymentStates[key]}
                  {counts[key] ? ` (${counts[key]})` : ""}
                </option>
              ))}
            </select>
            {user.canManageAll && (
              <select
                aria-label="Nhân viên phụ trách"
                className={ui.field}
                value={owner}
                onChange={(e) => {
                  setOwner(e.target.value);
                  setPage(1);
                }}
              >
                <option value="">Mọi nhân viên</option>
                {employees.map((e) => (
                  <option key={e.id} value={e.id}>
                    {e.name}
                  </option>
                ))}
              </select>
            )}
            <select
              aria-label="Lọc cách ký"
              className={ui.field}
              value={method}
              onChange={(e) => {
                setMethod(e.target.value);
                setPage(1);
              }}
            >
              <option value="">Ký điện tử và ký giấy</option>
              <option value="ELECTRONIC">Ký điện tử</option>
              <option value="PAPER">Ký giấy, đóng dấu</option>
            </select>
          </div>
        )}
        {!data ? (
          busy && (
            <div className={s.empty} role="status">
              Đang tải hợp đồng…
            </div>
          )
        ) : data.items.length === 0 ? (
          <div className={s.empty}>
            <Files size={42} strokeWidth={1.3} />
            <strong>{filtered ? "Không tìm thấy hợp đồng phù hợp" : "Chưa có hợp đồng đã ký"}</strong>
            <p>{filtered ? "Thử đổi từ khóa hoặc bộ lọc." : "Hợp đồng ký đủ hai bên sẽ xuất hiện tại đây."}</p>
          </div>
        ) : (
          <div className={s.tableWrap}>
            <table className={`${s.table} ${s.cards}`}>
              <thead>
                <tr>
                  <th>Hợp đồng</th>
                  <th>Khách hàng</th>
                  <th>Giá trị</th>
                  <th>Đã thu / Còn lại</th>
                  <th>Đợt kế tiếp</th>
                  <th>Trạng thái</th>
                  <th>Hết hạn HĐ</th>
                  <th>
                    <span className="sr-only">Thao tác</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((row) => (
                  <tr key={row.documentId}>
                    <td>
                      <strong>{row.name}</strong>
                      <div className={s.muted} style={{ fontSize: 13, marginTop: 4 }}>
                        {row.code} · v{row.versionNo} · {row.paperSigned ? "Ký giấy" : "Ký điện tử"}{" "}
                        {dayText(row.signedOn)}
                      </div>
                    </td>
                    <td data-label="Khách hàng">
                      {row.customer}
                      <div className={s.muted} style={{ fontSize: 13, marginTop: 4 }}>
                        Phụ trách · {row.owner}
                      </div>
                    </td>
                    <td data-label="Giá trị" className="whitespace-nowrap tabular-nums">
                      {amount(row.total, row.currency)}
                    </td>
                    <td data-label="Đã thu / Còn lại" className="whitespace-nowrap tabular-nums">
                      {row.installments.length ? (
                        <>
                          {amount(row.paid, row.currency)}
                          <div className={s.muted}>{amount(row.remaining, row.currency)}</div>
                        </>
                      ) : (
                        "—"
                      )}
                    </td>
                    <td data-label="Đợt kế tiếp">
                      {row.next ? (
                        <>
                          {row.next.title}
                          <div className={`${s.muted} whitespace-nowrap`}>
                            {row.next.dueDate ? `Hạn ${dayText(row.next.dueDate)}` : "Chưa có hạn"}
                          </div>
                        </>
                      ) : (
                        "—"
                      )}
                    </td>
                    <td data-label="Trạng thái">
                      <PaymentStateBadge state={row.state} daysOverdue={row.next?.daysOverdue} />
                    </td>
                    <td data-label="Hết hạn HĐ" className="whitespace-nowrap tabular-nums">
                      {dayText(row.expireOn)}
                    </td>
                    <td>
                      <div className="flex justify-end gap-2">
                        <button type="button" className={ui.secondaryButton} onClick={() => setOpenId(row.documentId)}>
                          Chi tiết
                        </button>
                        {rowActions(row).length > 0 && <RowMenu name={row.name}>{rowActions(row)}</RowMenu>}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {!!data && (
          <ListPager
            page={page}
            pageSize={data.pageSize}
            total={data.total}
            onPage={setPage}
            label="hợp đồng"
            disabled={busy}
          />
        )}
      </section>
      {opened && (
        <Details
          row={opened}
          canRecord={user.canCheck}
          close={() => setOpenId(null)}
          onSaved={() => setReload((n) => n + 1)}
        />
      )}
      {pdf && <SignedPdf entry={pdf} close={() => setPdf(null)} />}
      {dependent && (
        <DependentDocumentDialog
          contractId={dependent.documentId}
          contractName={dependent.name}
          close={() => setDependent(null)}
        />
      )}
    </div>
  );
}

/** The contract over time: signed, effective, handover, each installment, expiry. */
function Details({
  row,
  canRecord,
  close,
  onSaved,
}: {
  row: Row;
  canRecord: boolean;
  close: () => void;
  onSaved: () => void;
}) {
  return (
    <Dialog
      open
      onOpenChange={(open) => {
        if (!open) close();
      }}
    >
      <DialogContent className="max-h-[90vh] overflow-y-auto sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>{row.name}</DialogTitle>
          <DialogDescription>
            {row.code} · {row.customer}
          </DialogDescription>
        </DialogHeader>
        <ol className="grid gap-4 border-l border-border pl-4">
          <Step title="Ký đủ hai bên" day={dayText(row.signedOn)} />
          <Step title="Hiệu lực" day={dayText(row.effectiveOn)} />
          {row.needsHandover && (
            <Step title="Bàn giao/nghiệm thu" day={row.handoverOn ? dayText(row.handoverOn) : "Chưa ghi nhận"}>
              {row.handoverChanges.map((change) => (
                <p key={change.at} className={`${s.muted} mt-1 text-sm`}>
                  {dateTime(change.at)} · {change.by}:{" "}
                  {change.oldDate
                    ? `sửa ${dayText(change.oldDate)} thành ${dayText(change.newDate)}`
                    : `ghi nhận ${dayText(change.newDate)}`}
                  {change.reason && ` · Lý do: ${change.reason}`}
                  {change.note && ` · ${change.note}`}
                </p>
              ))}
              {canRecord && (
                <div className="mt-2">
                  <HandoverForm
                    documentId={row.documentId}
                    versionId={row.versionId}
                    current={row.handoverOn}
                    signedOn={row.signedOn}
                    onSaved={onSaved}
                  />
                </div>
              )}
            </Step>
          )}
          {row.installments.map((item) => (
            <Step key={item.id} title={item.title} day={item.dueDate ? `Hạn ${dayText(item.dueDate)}` : "Chưa có hạn"}>
              <p className="mt-1 flex flex-wrap items-center gap-2 text-sm">
                <span className="tabular-nums">{amount(item.amount, row.currency)}</span>
                <PaymentStateBadge state={item.state} daysOverdue={item.daysOverdue} />
                {item.paidAt && <span className={s.muted}>{dateTime(item.paidAt)}</span>}
              </p>
              {canRecord && item.state !== "PAID" && (
                <div className="mt-2">
                  <ConfirmPayment
                    documentId={row.documentId}
                    versionId={row.versionId}
                    installmentId={item.id}
                    onSaved={onSaved}
                  />
                </div>
              )}
            </Step>
          ))}
          <Step title="Hết hạn hợp đồng" day={dayText(row.expireOn)} />
        </ol>
      </DialogContent>
    </Dialog>
  );
}

function Step({ title, day, children }: { title: string; day: string; children?: ReactNode }) {
  return (
    <li>
      <div className="flex flex-wrap justify-between gap-2">
        <strong>{title}</strong>
        <span className="tabular-nums">{day}</span>
      </div>
      {children}
    </li>
  );
}
