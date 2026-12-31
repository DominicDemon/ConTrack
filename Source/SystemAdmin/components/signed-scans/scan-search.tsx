"use client";

import { ListPager } from "@/components/scanned-contracts/list-pager";
import { DateInput } from "@/components/ui/custom/date-input";
import Link from "next/link";
import { useCallback, useEffect, useId, useRef, useState, type FormEvent } from "react";
import { ArrowUp, Eye, FileText, Mail, RotateCcw, ScanLine, Search, SlidersHorizontal, X } from "lucide-react";
import { Button } from "@/components/ui/button";
import { getScanErrorMessage } from "@/services/scans/http";
import {
  signedEvidenceApi,
  type OnlineContractMatch,
  type ScanSearchMatch,
  type BrowseQuery,
  type BrowseResult,
  type ScanSearchResult,
  type ScannedSearchResult,
  type ScanSearchType,
} from "@/services/scans/signed-scans";
import { contractHref } from "./contract-list";
import { formatDateTime, formatKeywordValue, formatSignDate, KEYWORD_TYPE_LABELS } from "./format";
import { Highlight } from "./highlight";
import { ScanEmailDialog, ScanReviewDialog, type ScanTarget } from "./scan-actions";
import { ContractStatusBadge, EvidenceStatusBadge, StatusBadge } from "./status-badge";

const FILTERS: { value: ScanSearchType; label: string }[] = [
  { value: "All", label: "Tất cả" },
  { value: "ContractCode", label: "Số hợp đồng" },
  { value: "TaxCode", label: "Mã số thuế" },
  { value: "PhoneNumber", label: "Số điện thoại" },
  { value: "CustomerName", label: "Tên khách hàng" },
  { value: "Email", label: "Email" },
];

/** The server needs this many characters to search. */
const MIN_LENGTH = 3;

/** Searching starts this long after the last key press, so typing does not send a request per letter. */
const TYPING_DELAY_MS = 300;

const describe = (match: ScanSearchMatch) => {
  const label = KEYWORD_TYPE_LABELS[match.type].toLowerCase();
  return match.page ? `${label}, trang ${match.page}` : `${label} thêm tay`;
};

/** The keywords that matched, with the typed part marked inside each one. */
function Matches({ matches, query }: { matches: ScanSearchMatch[]; query: string }) {
  return (
    <ul className="mt-2 flex flex-wrap gap-x-4 gap-y-1.5 text-sm">
      {matches.map((match, index) => (
        <li key={`${match.type}-${match.value}-${index}`}>
          <span className="rounded border bg-muted/50 px-1.5 py-0.5 tabular-nums">
            <Highlight text={formatKeywordValue(match.type, match.value)} query={query} />
          </span>{" "}
          <span className="text-muted-foreground">· {describe(match)}</span>
        </li>
      ))}
    </ul>
  );
}

/** What matched on a contract made online: where the value comes from, not an OCR page. */
function OnlineMatches({ matches, query }: { matches: OnlineContractMatch[]; query: string }) {
  return (
    <ul className="mt-2 flex flex-wrap gap-x-4 gap-y-1.5 text-sm">
      {matches.map((match, index) => {
        const label = match.type === "ContractName" ? "tên hợp đồng" : KEYWORD_TYPE_LABELS[match.type].toLowerCase();
        const where = match.source === "Customer" ? "hồ sơ khách hàng" : "trong hợp đồng";
        const value = match.type === "ContractName" ? match.value : formatKeywordValue(match.type, match.value);
        return (
          <li key={`${match.type}-${match.value}-${index}`}>
            <span className="rounded border bg-muted/50 px-1.5 py-0.5 tabular-nums">
              <Highlight text={value} query={query} />
            </span>{" "}
            <span className="text-muted-foreground">
              · {label}, {where}
            </span>
          </li>
        );
      })}
    </ul>
  );
}

const scanTarget = (scan: ScannedSearchResult): ScanTarget => ({
  kind: "scan",
  id: scan.jobId,
  title: scan.contractCode ?? scan.fileName,
  href: `/workspace/scanned-contracts/jobs/${scan.jobId}`,
  matches: scan.matches,
  emails: scan.emails ?? [],
  details: [
    { label: "Tệp", value: scan.fileName },
    { label: "Số hợp đồng", value: scan.contractCode ?? "" },
    { label: "Tên hợp đồng", value: scan.contractName ?? "" },
    { label: "Khách hàng", value: scan.customerName ?? "" },
    { label: "Người tải", value: scan.uploadedBy },
    { label: "Ngày tải", value: formatDateTime(scan.uploadedAt) },
  ].filter((detail) => detail.value),
});

const evidenceTarget = (item: ScanSearchResult): ScanTarget => ({
  kind: "evidence",
  id: item.evidenceId,
  title: item.documentCode ?? item.documentName,
  href: contractHref(item.documentId),
  matches: item.matches,
  emails: item.emails ?? [],
  details: [
    { label: "Số hợp đồng", value: item.documentCode ?? "" },
    { label: "Tên hợp đồng", value: item.documentName },
    { label: "Khách hàng", value: item.customerName },
    { label: "Ngày ký", value: formatSignDate(item.signDate) },
    { label: "Bản ký", value: `#${item.evidenceId}` },
  ].filter((detail) => detail.value),
});

/** Review and email: the same two actions on every result. */
function ResultActions({
  target,
  onReview,
  onEmail,
}: {
  target: ScanTarget;
  onReview: (target: ScanTarget) => void;
  onEmail: (target: ScanTarget) => void;
}) {
  return (
    <div className="mt-3 flex flex-wrap gap-2 border-t pt-3">
      <Button type="button" variant="outline" size="sm" onClick={() => onReview(target)}>
        <Eye aria-hidden="true" />
        Xem bản scan
      </Button>
      <Button type="button" variant="outline" size="sm" onClick={() => onEmail(target)}>
        <Mail aria-hidden="true" />
        Gửi email
      </Button>
    </div>
  );
}

const DEFAULTS: BrowseQuery = {
  q: "",
  type: "All",
  from: "",
  to: "",
  source: "All",
  status: "All",
  sort: "Newest",
  page: 1,
  pageSize: 10,
};
const PROMPTS: Record<ScanSearchType, string> = {
  All: "Tìm hợp đồng, khách hàng hoặc tệp scan",
  ContractCode: "Tìm theo số hợp đồng",
  TaxCode: "Tìm theo mã số thuế",
  PhoneNumber: "Tìm theo số điện thoại",
  CustomerName: "Tìm theo tên khách hàng",
  Email: "Tìm theo email",
};
const choice = "h-9 w-full min-w-0 rounded-md border border-input bg-card px-2 text-sm text-foreground";
const scrollMode = (): ScrollBehavior =>
  window.matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth";

export function ScanSearch() {
  const [filters, setFilters] = useState(DEFAULTS);
  const [ready, setReady] = useState(false);
  const [expanded, setExpanded] = useState(false);
  const [response, setResponse] = useState<BrowseResult | null>(null);
  const [error, setError] = useState("");
  const [loading, setLoading] = useState(true);
  const [revision, setRevision] = useState(0);
  const [showTop, setShowTop] = useState(false);
  const [reviewing, setReviewing] = useState<ScanTarget | null>(null);
  const [emailing, setEmailing] = useState<ScanTarget | null>(null);
  const closeReview = useCallback(() => setReviewing(null), []);
  const closeEmail = useCallback(() => setEmailing(null), []);
  const panel = useRef<HTMLFormElement>(null);
  const results = useRef<HTMLDivElement>(null);
  const input = useRef<HTMLInputElement>(null);
  const restore = useRef<number | null>(null);
  const move = useRef(false);
  const delay = useRef(0);
  const inputId = useId();
  const groupId = useId();
  const typed = filters.q.trim();
  const tooShort = typed.length > 0 && typed.length < MIN_LENGTH;
  const marked = response?.query ?? "";
  const page = response?.page ?? filters.page;
  const total = response?.total ?? 0;

  // Scope the snapshot to this history entry. Search terms never go into the address bar.
  useEffect(() => {
    const snapshot = window.history.state?.contractBrowse;
    if (snapshot) {
      setFilters(snapshot.filters);
      setExpanded(snapshot.expanded);
      restore.current = snapshot.y;
    }
    setReady(true);
    const track = () => setShowTop(window.scrollY > 400);
    track();
    window.addEventListener("scroll", track, { passive: true });
    return () => window.removeEventListener("scroll", track);
  }, []);

  function remember() {
    window.history.replaceState(
      { ...window.history.state, contractBrowse: { filters: { ...filters, page }, expanded, y: window.scrollY } },
      "",
    );
  }

  useEffect(() => {
    if (!ready || tooShort) return;
    const controller = new AbortController();
    const timer = window.setTimeout(async () => {
      try {
        const data = await signedEvidenceApi.browse({ ...filters, q: filters.q.trim() }, controller.signal);
        if (!controller.signal.aborted) setResponse(data);
      } catch (e) {
        if (!controller.signal.aborted) setError(getScanErrorMessage(e, "Không tải được danh sách hợp đồng."));
      } finally {
        if (!controller.signal.aborted) setLoading(false);
      }
    }, delay.current);
    return () => {
      window.clearTimeout(timer);
      controller.abort();
    };
  }, [filters, revision, ready, tooShort]);

  useEffect(() => {
    if (loading || !response || error) return;
    const frame = requestAnimationFrame(() => {
      if (restore.current !== null) {
        window.scrollTo({ top: restore.current, behavior: "instant" });
        restore.current = null;
      } else if (move.current && results.current) {
        const top =
          results.current.getBoundingClientRect().top + window.scrollY - (panel.current?.offsetHeight ?? 0) - 12;
        window.scrollTo({ top: Math.max(0, top), behavior: scrollMode() });
        if (!panel.current?.contains(document.activeElement)) results.current.focus({ preventScroll: true });
      }
      move.current = false;
    });
    return () => cancelAnimationFrame(frame);
  }, [loading, response, error]);

  function change(patch: Partial<BrowseQuery>, wait = 0) {
    const next = { ...filters, page: 1, ...patch };
    const length = next.q.trim().length;
    delay.current = wait;
    restore.current = null;
    move.current = patch.page !== undefined || window.scrollY > 400;
    setError("");
    setLoading(length === 0 || length >= MIN_LENGTH);
    setFilters(next);
    if (patch.page !== undefined) setExpanded(false);
    if (!length || length >= MIN_LENGTH) return;
    setResponse(null);
  }
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (tooShort) {
      input.current?.focus();
      return;
    }
    change({});
  }
  function reset() {
    change(DEFAULTS);
    setRevision((v) => v + 1);
  }
  const filterCount = [
    filters.status !== "All",
    filters.source !== "All",
    filters.from,
    filters.to,
    filters.sort !== "Newest",
  ].filter(Boolean).length;
  return (
    <div
      onClickCapture={(e) => {
        if ((e.target as HTMLElement).closest("a[href]")) remember();
      }}
    >
      <form
        ref={panel}
        role="search"
        onSubmit={submit}
        className="sticky top-0 z-20 -mx-4 -mt-4 space-y-3 rounded-t-xl border-b bg-card p-4 shadow-sm"
      >
        <div className="flex flex-wrap items-center gap-2">
          <select
            aria-label="Tìm theo"
            value={filters.type}
            onChange={(e) => change({ type: e.target.value as ScanSearchType })}
            className={choice + " order-2 max-w-[46%] flex-1 sm:order-none sm:max-w-44"}
          >
            {FILTERS.map((f) => (
              <option key={f.value} value={f.value}>
                {f.value === "All" ? "Tất cả trường" : f.label}
              </option>
            ))}
          </select>
          <div className="relative order-first min-w-0 basis-full sm:order-none sm:flex-1">
            <Search
              className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted-foreground"
              aria-hidden
            />
            <input
              id={inputId}
              ref={input}
              value={filters.q}
              maxLength={150}
              aria-label="Từ khóa"
              autoComplete="off"
              aria-describedby={tooShort ? inputId + "-hint" : undefined}
              placeholder={PROMPTS[filters.type]}
              title={PROMPTS[filters.type]}
              className="h-9 w-full rounded-md border border-input bg-card px-9 text-base shadow-xs placeholder:text-muted-foreground focus-visible:outline-2 focus-visible:outline-ring md:text-sm"
              onChange={(e) => change({ q: e.target.value }, e.target.value.trim() ? TYPING_DELAY_MS : 0)}
            />
            {filters.q && (
              <button
                className="absolute inset-y-0 right-0 grid w-9 place-items-center text-muted-foreground hover:text-foreground"
                type="button"
                aria-label="Xóa từ khóa"
                onClick={() => {
                  change({ q: "" });
                  input.current?.focus();
                }}
              >
                <X className="size-4" />
              </button>
            )}
          </div>
          <Button
            type="button"
            size="sm"
            variant="outline"
            className="order-3 lg:hidden"
            aria-expanded={expanded}
            aria-controls={groupId}
            onClick={() => setExpanded(!expanded)}
          >
            <SlidersHorizontal />
            Lọc{filterCount ? ` (${filterCount})` : ""}
          </Button>
          <Button type="submit" size="sm" className="order-4 h-9" disabled={tooShort}>
            Tìm
          </Button>
        </div>
        {tooShort && (
          <p id={inputId + "-hint"} className="text-xs text-muted-foreground">
            Nhập ít nhất 3 ký tự.
          </p>
        )}
        <div
          id={groupId}
          className={`${expanded ? "grid" : "hidden"} grid-cols-2 items-end gap-x-3 gap-y-2 lg:grid lg:grid-cols-[1fr_1fr_1fr_1fr_1fr_auto] max-lg:max-h-[36vh] max-lg:overflow-y-auto`}
        >
          <label className="min-w-0 space-y-1">
            <span className="block text-xs text-muted-foreground">Nguồn</span>
            <select
              aria-label="Nguồn"
              className={choice}
              value={filters.source}
              onChange={(e) => change({ source: e.target.value as BrowseQuery["source"], status: "All" })}
            >
              <option value="All">Tất cả</option>
              <option value="Online">Online</option>
              <option value="Paper">Bản ký giấy</option>
              <option value="Scan">Bản scan</option>
            </select>
          </label>
          <label className="min-w-0 space-y-1">
            <span className="block text-xs text-muted-foreground">Trạng thái</span>
            <select
              aria-label="Trạng thái"
              className={choice}
              value={filters.status}
              onChange={(e) => change({ status: e.target.value as BrowseQuery["status"] })}
            >
              <option value="All">Tất cả</option>
              {filters.source !== "Scan" && (
                <>
                  <option value="Draft">Nháp</option>
                  <option value="Negotiating">Đang đàm phán</option>
                  <option value="PendingApproval">Chờ duyệt</option>
                  <option value="PendingSignature">Chờ ký</option>
                  <option value="Signed">Đã ký</option>
                  <option value="Completed">Hoàn thành</option>
                  <option value="Cancelled">Đã hủy</option>
                  <option value="Failed">Thất bại</option>
                </>
              )}
              <option value="Expired">Hết hạn</option>
              {(filters.source === "All" || filters.source === "Scan") && (
                <>
                  <option value="Linked">Đã lập hợp đồng</option>
                  <option value="Unlinked">Chưa lập hợp đồng</option>
                </>
              )}
            </select>
          </label>
          <label className="min-w-0 space-y-1">
            <span className="block text-xs text-muted-foreground">Từ ngày</span>
            <DateInput
              key={"from" + revision}
              aria-label="Từ ngày"
              value={filters.from ?? ""}
              max={filters.to || undefined}
              onChange={(from) => change({ from })}
              className="w-full"
            />
          </label>
          <label className="min-w-0 space-y-1">
            <span className="block text-xs text-muted-foreground">Đến ngày</span>
            <DateInput
              key={"to" + revision}
              aria-label="Đến ngày"
              value={filters.to ?? ""}
              min={filters.from || undefined}
              onChange={(to) => change({ to })}
              className="w-full"
            />
          </label>
          <label className="min-w-0 space-y-1">
            <span className="block text-xs text-muted-foreground">Sắp xếp</span>
            <select
              aria-label="Sắp xếp"
              className={choice}
              value={filters.sort}
              onChange={(e) => change({ sort: e.target.value as BrowseQuery["sort"] })}
            >
              <option value="Newest">Mới nhất</option>
              <option value="Oldest">Cũ nhất</option>
              <option value="Name">Tên A–Z</option>
            </select>
          </label>
          <Button type="button" variant="ghost" className="px-2" onClick={reset} aria-label="Đặt lại bộ lọc">
            <RotateCcw />
            Đặt lại
          </Button>
        </div>
      </form>
      <div className="pt-4 outline-none" tabIndex={-1} ref={results} aria-busy={loading}>
        {error ? (
          <div role="alert" className="flex flex-wrap items-center justify-between gap-2 text-sm text-destructive">
            {error}
            <Button variant="outline" onClick={() => change({ page })}>
              Thử lại
            </Button>
          </div>
        ) : tooShort ? null : loading ? (
          <div role="status" aria-label="Đang tải hợp đồng" className="space-y-3 min-h-[65vh]">
            {Array.from({ length: 5 }, (_, i) => (
              <div key={i} className="space-y-3 rounded-xl border p-4 motion-safe:animate-pulse">
                <div className="h-4 w-1/3 rounded bg-muted" />
                <div className="h-3 w-2/3 rounded bg-muted" />
              </div>
            ))}
          </div>
        ) : (
          response && (
            <>
              <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
                <strong role="status" aria-live="polite" className="text-sm">
                  {total} kết quả
                </strong>
                <select
                  aria-label="Số kết quả mỗi trang"
                  value={filters.pageSize}
                  className={choice + " w-auto! text-xs!"}
                  onChange={(e) => change({ pageSize: Number(e.target.value) })}
                >
                  {[10, 20, 50].map((n) => (
                    <option key={n} value={n}>
                      {n} / trang
                    </option>
                  ))}
                </select>
              </div>
              {!total && (
                <div className="py-12 text-center text-sm">
                  <p className="mb-3">
                    {typed || filterCount ? "Không có kết quả phù hợp." : "Chưa có hợp đồng để hiển thị."}
                  </p>
                  {(!!typed || !!filterCount) && (
                    <Button variant="outline" onClick={reset}>
                      Xóa bộ lọc
                    </Button>
                  )}
                </div>
              )}
              <ul className="space-y-3">
                {response.rows.map(({ contract, scan, evidence: item, expired }) => {
                  if (contract)
                    return (
                      <li
                        key={`online-${contract.documentId}`}
                        className="rounded-xl border p-4 transition-colors hover:bg-accent/30"
                      >
                        <div className="flex flex-col gap-2 lg:flex-row lg:items-start lg:justify-between">
                          <div className="min-w-0">
                            <div className="flex flex-wrap items-center gap-2">
                              <FileText className="size-4 text-primary" aria-hidden="true" />
                              <Link
                                href={
                                  contract.hasDraft === false
                                    ? contractHref(contract.documentId)
                                    : `/workspace/contracts/drafts/${contract.documentId}`
                                }
                                className="font-semibold [overflow-wrap:anywhere] text-primary hover:underline"
                              >
                                <Highlight text={contract.documentCode ?? contract.documentName} query={marked} />
                              </Link>
                              <ContractStatusBadge status={contract.contractStatus} />
                              {expired && <StatusBadge tone="danger">Hết hạn</StatusBadge>}
                            </div>
                            <p className="mt-1 text-sm [overflow-wrap:anywhere]">
                              <Highlight text={contract.documentName} query={marked} />
                              {" · "}
                              <Highlight text={contract.customerName} query={marked} />
                            </p>
                          </div>
                          <div className="flex flex-wrap items-center gap-2 text-xs text-muted-foreground">
                            <StatusBadge tone="neutral">Hợp đồng online</StatusBadge>
                            {contract.versionNo ? `phiên bản ${contract.versionNo} · ` : ""}cập nhật{" "}
                            {formatDateTime(contract.updatedAt)}
                          </div>
                        </div>
                        {contract.matches.length > 0 && <OnlineMatches matches={contract.matches} query={marked} />}
                      </li>
                    );
                  if (scan)
                    return (
                      <li
                        key={`scan-${scan.jobId}`}
                        className="rounded-xl border p-4 transition-colors hover:bg-accent/30"
                      >
                        <div className="flex flex-col gap-2 lg:flex-row lg:items-start lg:justify-between">
                          <div className="min-w-0">
                            <div className="flex flex-wrap items-center gap-2">
                              <ScanLine className="size-4 text-primary" aria-hidden="true" />
                              <Link
                                href={`/workspace/scanned-contracts/jobs/${scan.jobId}`}
                                className="font-semibold [overflow-wrap:anywhere] text-primary hover:underline"
                              >
                                <Highlight text={scan.contractCode ?? scan.fileName} query={marked} />
                              </Link>
                              {scan.contractId ? (
                                <StatusBadge tone="success">Hợp đồng scan</StatusBadge>
                              ) : (
                                <StatusBadge tone="info">Bản scan</StatusBadge>
                              )}
                              {expired && <StatusBadge tone="danger">Hết hạn</StatusBadge>}
                            </div>
                            {scan.contractId ? (
                              <p className="mt-1 text-sm [overflow-wrap:anywhere]">
                                <Highlight text={scan.contractName ?? ""} query={marked} />
                                {scan.customerName && (
                                  <>
                                    {" · "}
                                    <Highlight text={scan.customerName} query={marked} />
                                  </>
                                )}
                              </p>
                            ) : null}
                          </div>
                          <div className="break-words text-xs text-muted-foreground">
                            {scan.uploadedBy} · {formatDateTime(scan.uploadedAt)}
                          </div>
                        </div>
                        {scan.matches.length > 0 && <Matches matches={scan.matches} query={marked} />}
                        <ResultActions target={scanTarget(scan)} onReview={setReviewing} onEmail={setEmailing} />
                      </li>
                    );
                  if (item)
                    return (
                      <li key={item.evidenceId} className="rounded-xl border p-4 transition-colors hover:bg-accent/30">
                        <div className="flex flex-col gap-2 lg:flex-row lg:items-start lg:justify-between">
                          <div className="min-w-0">
                            <div className="flex flex-wrap items-center gap-2">
                              <Link
                                href={contractHref(item.documentId)}
                                className="font-semibold text-primary hover:underline"
                              >
                                <Highlight text={item.documentCode ?? item.documentName} query={marked} />
                              </Link>
                              <ContractStatusBadge status={item.contractStatus} />
                              {expired && <StatusBadge tone="danger">Hết hạn</StatusBadge>}
                            </div>
                            <p className="mt-1 text-sm">
                              <Highlight text={item.documentName} query={marked} />
                              {" · "}
                              <Highlight text={item.customerName} query={marked} />
                            </p>
                          </div>
                          <div className="flex flex-wrap items-center gap-2 text-xs text-muted-foreground">
                            <StatusBadge tone="neutral">Bản ký giấy</StatusBadge>
                            <EvidenceStatusBadge status={item.evidenceStatus} />
                            Ngày ký {formatSignDate(item.signDate)}
                          </div>
                        </div>
                        {item.matches.length > 0 && <Matches matches={item.matches} query={marked} />}
                        <ResultActions target={evidenceTarget(item)} onReview={setReviewing} onEmail={setEmailing} />
                      </li>
                    );
                  return null;
                })}
              </ul>
              <ListPager
                page={page}
                pageSize={filters.pageSize}
                total={total}
                onPage={(page) => change({ page })}
                label="kết quả"
              />
            </>
          )
        )}
      </div>
      {showTop && (
        <Button
          type="button"
          aria-label="Lên đầu trang"
          title="Lên đầu trang"
          className="fixed right-5 bottom-6 z-30 size-11 rounded-full shadow-lg"
          onClick={() => window.scrollTo({ top: 0, behavior: scrollMode() })}
        >
          <ArrowUp className="size-5" />
        </Button>
      )}
      <ScanReviewDialog
        target={reviewing}
        query={marked}
        onClose={closeReview}
        onEmail={(target) => {
          setReviewing(null);
          setEmailing(target);
        }}
      />
      <ScanEmailDialog target={emailing} onClose={closeEmail} />
    </div>
  );
}
