"use client";
import { Suspense, useEffect, useState } from "react";
import { ListPager } from "@/components/scanned-contracts/list-pager";
import { SortHeader, type SortState } from "@/components/internal/list-tools";
import Link from "next/link";
import { usePathname, useSearchParams } from "next/navigation";
import { CalendarClock, CheckCircle2, FilePlus2, Files, Hourglass, Trash2, XCircle } from "lucide-react";
import { SummaryCards } from "@/components/ui/custom/summary-cards";
import { internalApi, dateTime, type EmployeeOption } from "@/services/internal-api";
import { useInternalUser } from "./internal-shell";
import { DependentDocumentDialog } from "./dependent-document-dialog";
import { DropdownMenuItem } from "@/components/ui/dropdown-menu";
import { DateInput } from "@/components/ui/custom/date-input";
import { RowMenu } from "./row-menu";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "./workspace.module.css";

/** Every step a contract goes through, in order; the list filters on them. */
export const stages: Record<string, string> = {
  DRAFT: "Đang soạn",
  OFFICE: "Hành chính kiểm tra",
  RETURNED: "Trả lại chỉnh sửa",
  APPROVED: "Chờ Sale gửi",
  OFFICE_SEND: "Chờ Hành chính gửi",
  CUSTOMER: "Chờ khách phản hồi",
  CHANGES: "Khách yêu cầu xử lý",
  FINAL_CHECK: "Duyệt bản chốt",
  SIGNATURE: "Chờ ký",
  PAPER_SIGNATURE: "Chờ nộp bản ký giấy",
  PAPER_REVIEW: "Chờ xác nhận bản ký giấy",
  SIGNED: "Đã ký",
  CANCELLED: "Đã hủy",
  REJECTED: "Bị từ chối",
};
const finished = ["SIGNED", "CANCELLED", "REJECTED"];
type ExpiringContract = {
  kind: "CONTRACT_DOCUMENT" | "CONTRACT";
  id: string;
  code: string;
  name: string;
  expireDate: string;
  daysLeft: number;
  employeeName: string | null;
  renewable: boolean;
  renewalId: string | null;
  renewalCode: string | null;
};

type Row = {
  id: string;
  code: string;
  name: string;
  customer: string;
  ownerId: string;
  owner: string;
  stage: string;
  department: string;
  enteredAt: string | null;
  lastActor: string | null;
  status: number;
  canDelete: boolean;
  createdAt: string | null;
  documentType?: number;
};
type Page = {
  items: Row[];
  total: number;
  page: number;
  pageSize: number;
  counts: Record<string, number>;
  serverTime: string;
  sentCount: number;
};

/** The first filter may come from the address (?stage=OFFICE, from Tổng quan). */
export default function ProgressList() {
  return (
    <Suspense>
      <ProgressListContent />
    </Suspense>
  );
}

function ProgressListContent() {
  // Quản lý hợp đồng: every contract whatever its status; a rejected or cancelled one can be deleted for good.
  const expiryOnly = usePathname() === "/workspace/contracts/expiring";
  const user = useInternalUser();
  const [data, setData] = useState<Page | null>(null);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [busy, setBusy] = useState(true);
  const [acting, setActing] = useState(false);
  const [employees, setEmployees] = useState<EmployeeOption[]>([]);
  const [search, setSearch] = useState("");
  const [owner, setOwner] = useState("");
  const [stage, setStage] = useState(useSearchParams().get("stage") ?? "");
  type Column = "name" | "customer" | "owner" | "stage" | "department" | "updated";
  const [sort, setSort] = useState<SortState<Column>>({ key: "updated", dir: "desc" });
  const sortBy = (key: Column, firstDir: "asc" | "desc" = "asc") => {
    setPage(1);
    setSort((old) => (old.key === key ? { key, dir: old.dir === "asc" ? "desc" : "asc" } : { key, dir: firstDir }));
  };
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [page, setPage] = useState(1);
  const [reload, setReload] = useState(0);
  const [items, setItems] = useState<ExpiringContract[] | null>(null);
  const [expiryError, setExpiryError] = useState("");
  const [expiryPage, setExpiryPage] = useState(1);
  const [expired, setExpired] = useState(false);
  const showExpiry = stage === "EXPIRING";
  const [dependent, setDependent] = useState<Row | null>(null);
  /** A signed contract (not an appendix or a record) may get its own dependent documents. */
  const canAddDependent = (row: Row) =>
    row.stage === "SIGNED" && (row.documentType ?? 1) === 1 && (user.canWrite || user.canCheck);
  useEffect(() => {
    let active = true;
    setItems(null);
    setExpiryError("");
    setExpiryPage(1);
    void internalApi<ExpiringContract[]>(expired ? "/contracts/expiring?expired=true" : "/contracts/expiring").then(
      (result) => {
        if (active) setItems(result);
      },
      (error) => {
        if (active) setExpiryError(error.message);
      },
    );
    return () => {
      active = false;
    };
  }, [reload, expired]);
  const badRange = !!from && !!to && from > to;
  useEffect(() => {
    if (!expiryOnly && user.canManageAll)
      internalApi<EmployeeOption[]>("/employees")
        .then(setEmployees)
        .catch((e) => setError(e.message));
  }, [user.canManageAll, expiryOnly]);
  useEffect(() => {
    let active = true;
    if (badRange || expiryOnly) return;
    const timer = setTimeout(() => {
      const params = new URLSearchParams({ page: String(page) });
      if (search.trim()) params.set("search", search.trim());
      if (owner) params.set("ownerId", owner);
      if (stage && stage !== "EXPIRING") params.set("stage", stage);
      if (from) params.set("from", from);
      if (to) params.set("to", to);
      params.set("sort", sort.key);
      params.set("desc", String(sort.dir === "desc"));
      setBusy(true);
      internalApi<Page>(`/contract-progress?${params}`)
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
  }, [search, owner, stage, page, reload, from, to, badRange, expiryOnly, sort]);

  const counts = data?.counts ?? {};
  const count = (keys: string[]) => keys.reduce((n, k) => n + (counts[k] ?? 0), 0);
  const total = Object.values(counts).reduce((n, value) => n + value, 0);
  const filtered = !!(search || owner || stage || from || to);
  const filter = (next: string) => {
    setStage(next);
    setPage(1);
    setExpiryPage(1);
  };
  const remove = (row: Row) => {
    if (
      !confirm(
        `Xóa hẳn ${row.name}${row.code ? ` (${row.code})` : ""}? Mọi phiên bản, bình luận, tệp và lịch sử gửi khách của hợp đồng sẽ bị xóa và không khôi phục được.`,
      )
    )
      return;
    setActing(true);
    setError("");
    setNotice("");
    void internalApi<void>(`/contract-drafts/${row.id}`, "DELETE")
      .then(() => {
        setNotice(`Đã xóa hẳn ${row.name}.`);
        setReload((n) => n + 1);
      })
      .catch((e) => setError(e.message))
      .finally(() => setActing(false));
  };

  const renderExpiry = () => {
    if (expiryError)
      return (
        <p role="alert" className={ui.error}>
          {expiryError}
        </p>
      );
    if (!items)
      return (
        <div className={s.empty} role="status">
          Đang tải hợp đồng…
        </div>
      );
    if (!items.length)
      return (
        <div className={s.empty}>
          <CalendarClock size={36} strokeWidth={1.4} />
          <strong>{expired ? "Không có hợp đồng đã hết hạn." : "Không có hợp đồng hết hạn trong 30 ngày tới."}</strong>
        </div>
      );
    const current = Math.min(expiryPage, Math.ceil(items.length / 10));
    return (
      <>
        <div className={s.tableWrap}>
          <table aria-label="Danh sách hợp đồng theo thời hạn" className={`${s.table} ${s.cards}`}>
            <thead>
              <tr>
                <th>Hợp đồng</th>
                <th>Phụ trách</th>
                <th>Ngày hết hạn</th>
                <th>Thời hạn</th>
                {expiryOnly && <th className="text-right">Thao tác</th>}
              </tr>
            </thead>
            <tbody>
              {items.slice((current - 1) * 10, current * 10).map((c) => (
                <tr key={`${c.kind}-${c.id}`}>
                  <td className="min-w-60">
                    <Link
                      href={
                        c.kind === "CONTRACT_DOCUMENT"
                          ? `/workspace/contracts/after-signing?documentId=${c.id}`
                          : "/workspace/scanned-contracts"
                      }
                    >
                      {c.name}
                    </Link>
                    <div className="mt-1 text-xs text-muted-foreground">{c.code}</div>
                  </td>
                  <td data-label="Phụ trách">{c.employeeName || "—"}</td>
                  <td data-label="Ngày hết hạn" className="whitespace-nowrap tabular-nums">
                    {c.expireDate.split("-").reverse().join("/")}
                  </td>
                  <td data-label="Thời hạn">
                    <span className={`${s.badge} ${c.daysLeft < 0 ? s.danger : c.daysLeft <= 7 ? s.warning : ""}`}>
                      {c.daysLeft < 0
                        ? `Quá hạn ${-c.daysLeft} ngày`
                        : c.daysLeft === 0
                          ? "Hết hạn hôm nay"
                          : `Còn ${c.daysLeft} ngày`}
                    </span>
                  </td>
                  {expiryOnly && (
                    <td className="text-right">
                      {c.renewalId ? (
                        <Link
                          className={`${ui.secondaryButton} whitespace-nowrap`}
                          href={`/workspace/contracts/drafts/${c.renewalId}`}
                        >
                          Tiếp tục gia hạn
                        </Link>
                      ) : c.kind === "CONTRACT" ? (
                        <small className={s.muted}>Cần dữ liệu soạn thảo để gia hạn bản scan.</small>
                      ) : !c.renewable ? (
                        <small className={s.muted}>Hồ sơ chưa đủ điều kiện gia hạn.</small>
                      ) : user.canWrite || user.canCheck || user.canApprove ? (
                        <Link
                          className={`${ui.primaryButton} !text-primary-foreground whitespace-nowrap`}
                          href={`/workspace/contracts/drafts/new?renew=${c.id}`}
                        >
                          Gia hạn
                        </Link>
                      ) : (
                        <small className={s.muted}>Cần quyền tạo hợp đồng nháp.</small>
                      )}
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        {items.length > 10 && (
          <div className="px-4 pb-4">
            <ListPager page={current} pageSize={10} total={items.length} onPage={setExpiryPage} label="hợp đồng" />
          </div>
        )}
      </>
    );
  };

  if (expiryOnly)
    return (
      <div className={s.page}>
        <div className={s.titleRow}>
          <div>
            <span className={s.eyebrow}>Quản lý hợp đồng</span>
            <h1>Gia hạn hợp đồng</h1>
          </div>
        </div>
        <section className={ui.card}>
          <div className="flex flex-wrap items-center justify-between gap-3 border-b border-border p-4">
            <div role="group" aria-label="Lọc theo thời hạn" className="flex flex-wrap gap-2">
              <button
                type="button"
                aria-pressed={!expired}
                className={!expired ? ui.primaryButton : ui.secondaryButton}
                onClick={() => setExpired(false)}
              >
                Sắp hết hạn (30 ngày tới)
              </button>
              <button
                type="button"
                aria-pressed={expired}
                className={expired ? ui.primaryButton : ui.secondaryButton}
                onClick={() => setExpired(true)}
              >
                Đã hết hạn
              </button>
            </div>
            {items && <span className="text-sm text-muted-foreground">{items.length} hợp đồng</span>}
          </div>
          {renderExpiry()}
        </section>
      </div>
    );
  return (
    <div className={s.page}>
      <div className={s.titleRow}>
        <div>
          <span className={s.eyebrow}>Hợp đồng</span>
          <h1>Quản lý hợp đồng</h1>
        </div>
        {(user.canWrite || user.canCheck) && (
          <Link href="/workspace/contracts/drafts/new" className={ui.primaryButton}>
            <FilePlus2 size={18} />
            Tạo hợp đồng
          </Link>
        )}
      </div>
      <div style={{ marginBottom: 16 }}>
        <SummaryCards
          isLoading={busy && !data}
          items={[
            {
              title: "Tổng hợp đồng",
              value: total,
              icon: <Files size={24} />,
              iconWrapperClassName: "bg-blue-100 text-blue-700 dark:bg-blue-500/15 dark:text-blue-400",
            },
            {
              title: "Đang xử lý",
              value: total - count(finished),
              icon: <Hourglass size={24} />,
              iconWrapperClassName: "bg-amber-100 text-amber-700 dark:bg-amber-500/15 dark:text-amber-400",
            },
            {
              title: "Đã ký",
              value: count(["SIGNED"]),
              icon: <CheckCircle2 size={24} />,
              iconWrapperClassName: "bg-emerald-100 text-emerald-700 dark:bg-emerald-500/15 dark:text-emerald-400",
            },
            {
              title: "Đã hủy / bị từ chối",
              value: count(["CANCELLED", "REJECTED"]),
              icon: <XCircle size={24} />,
              iconWrapperClassName: "bg-rose-100 text-rose-700 dark:bg-rose-500/15 dark:text-rose-400",
            },
          ]}
        />
      </div>

      {error && (
        <p role="alert" className={ui.error} style={{ marginBottom: 16 }}>
          {error}
        </p>
      )}
      {notice && (
        <p role="status" className={ui.notice} style={{ marginBottom: 16 }}>
          {notice}
        </p>
      )}
      <section className={ui.card}>
        <div className={s.contractFilters}>
          {!showExpiry && (
            <input
              aria-label="Tìm hợp đồng"
              className={ui.field}
              placeholder="Tìm tên, số, khách hàng, mã số thuế…"
              value={search}
              onChange={(e) => {
                setSearch(e.target.value);
                setPage(1);
              }}
            />
          )}
          <select
            aria-label="Lọc trạng thái"
            className={ui.field}
            value={stage}
            onChange={(e) => filter(e.target.value)}
          >
            <option value="">Tất cả trạng thái</option>
            <option value="SENT">Đã gửi khách</option>
            <option value="EXPIRING">Sắp hết hạn (30 ngày tới)</option>
            {Object.entries(stages).map(([key, label]) => (
              <option value={key} key={key}>
                {label}
                {counts[key] ? ` (${counts[key]})` : ""}
              </option>
            ))}
          </select>
          {!showExpiry && user.canManageAll && (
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
          {!showExpiry && (
            <>
              <div className={s.filterDate}>
                <span>Từ ngày</span>
                <DateInput
                  aria-label="Tạo từ ngày"
                  className={ui.field}
                  value={from}
                  max={to || undefined}
                  onChange={(v) => {
                    setFrom(v);
                    setPage(1);
                  }}
                />
              </div>
              <div className={s.filterDate}>
                <span>Đến ngày</span>
                <DateInput
                  aria-label="Tạo đến ngày"
                  className={ui.field}
                  value={to}
                  min={from || undefined}
                  onChange={(v) => {
                    setTo(v);
                    setPage(1);
                  }}
                />
              </div>
            </>
          )}
        </div>
        {!showExpiry && badRange && (
          <p role="alert" className={ui.error} style={{ marginBottom: 12 }}>
            “Từ ngày” phải trước hoặc bằng “Đến ngày”.
          </p>
        )}
        {showExpiry ? (
          renderExpiry()
        ) : busy && !data ? (
          <div className={s.empty}>Đang tải hợp đồng…</div>
        ) : !data || data.items.length === 0 ? (
          <div className={s.empty}>
            <Files size={42} strokeWidth={1.3} />
            <strong>{filtered ? "Không tìm thấy hợp đồng phù hợp" : "Chưa có hợp đồng"}</strong>
            <p>{filtered ? "Thử đổi từ khóa hoặc bộ lọc." : "Bấm Tạo hợp đồng để soạn hợp đồng đầu tiên."}</p>
          </div>
        ) : (
          <div className={s.tableWrap}>
            <table className={`${s.table} ${s.cards}`}>
              <thead>
                <tr>
                  <SortHeader label="Hợp đồng" column="name" sort={sort} onSort={sortBy} />
                  <SortHeader label="Khách hàng" column="customer" sort={sort} onSort={sortBy} />
                  <SortHeader label="Phụ trách" column="owner" sort={sort} onSort={sortBy} />
                  <SortHeader label="Trạng thái" column="stage" sort={sort} onSort={sortBy} />
                  <SortHeader label="Bộ phận đang xử lý" column="department" sort={sort} onSort={sortBy} />
                  <SortHeader label="Cập nhật" column="updated" sort={sort} onSort={sortBy} firstDir="desc" />
                  <th>
                    <span className="sr-only">Thao tác</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((row) => (
                  <tr key={row.id}>
                    <td>
                      <Link href={`/workspace/contracts/drafts/${row.id}`}>
                        <strong>{row.name}</strong>
                      </Link>
                      {row.code && (
                        <div className={s.muted} style={{ fontSize: 13, marginTop: 4 }}>
                          {row.code}
                        </div>
                      )}
                    </td>
                    <td data-label="Khách hàng">{row.customer}</td>
                    <td data-label="Phụ trách">{row.owner}</td>
                    <td data-label="Trạng thái">
                      <span
                        className={`${s.badge} ${row.stage === "CANCELLED" || row.stage === "REJECTED" ? s.danger : row.stage === "SIGNED" ? s.good : ""}`}
                      >
                        {stages[row.stage] ?? row.stage}
                      </span>
                      {row.lastActor && (
                        <div className={s.muted} style={{ fontSize: 13, marginTop: 4 }}>
                          Duyệt gần nhất · {row.lastActor}
                        </div>
                      )}
                    </td>
                    <td data-label="Bộ phận đang xử lý" className={s.muted}>
                      {row.department}
                    </td>
                    <td data-label="Cập nhật" className={s.muted}>
                      {(row.enteredAt ?? row.createdAt) ? dateTime((row.enteredAt ?? row.createdAt)!) : "—"}
                    </td>
                    <td>
                      <div style={{ display: "flex", gap: 8, justifyContent: "flex-end" }}>
                        <Link className={ui.secondaryButton} href={`/workspace/contracts/drafts/${row.id}`}>
                          Mở
                        </Link>
                        {(canAddDependent(row) || row.canDelete) && (
                          <RowMenu name={row.name} disabled={acting}>
                            {canAddDependent(row) && (
                              <DropdownMenuItem onSelect={() => setDependent(row)}>
                                <FilePlus2 />
                                Tạo văn bản phụ thuộc
                              </DropdownMenuItem>
                            )}
                            {row.canDelete && (
                              <DropdownMenuItem variant="destructive" onSelect={() => remove(row)}>
                                <Trash2 />
                                Xóa hẳn
                              </DropdownMenuItem>
                            )}
                          </RowMenu>
                        )}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {!showExpiry && !!data && (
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
      {dependent && (
        <DependentDocumentDialog
          contractId={dependent.id}
          contractName={dependent.name}
          close={() => setDependent(null)}
        />
      )}
    </div>
  );
}
