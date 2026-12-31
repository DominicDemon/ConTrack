"use client";

import { useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { downloadBlob } from "./download-blob";
import { blobErrorMessage, FileKeyCancelled, useFileKey } from "@/components/internal/file-key";
import { toast } from "@/components/ui/sonner";
import { Download, Eye } from "lucide-react";
import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Card, CardContent } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { cn } from "@/lib/utils";
import { signedEvidenceApi, type ContractListItem } from "@/services/scans/signed-scans";
import { ListPager } from "../scanned-contracts/list-pager";
import { SortHeader } from "@/components/internal/list-tools";
import { useServerList } from "@/components/internal/server-list";
import { Input } from "@/components/ui/input";
import { formatMoney, type StatusTone } from "./format";
import { PaperCopiesStatus } from "./paper-copies-card";
import { StatusBadge } from "./status-badge";

export const contractHref = (documentId: string) => `/workspace/signed-contracts/${documentId}`;

/**
 * Where a contract stands in paper signing. The server lists contracts signed on paper, and a person's contracts signed
 * by OTP, which must still file their printed copy with the red seal: waiting for their copy, or with one. "Chờ ký" alone would read as "go and sign"; the paper is often signed already and only the scan is missing.
 */
type Step = ContractListItem["step"];

const STEPS: Record<Step, { label: string; tone: StatusTone; hint: string }> = {
  review: {
    label: "Chờ kiểm tra",
    tone: "pending",
    hint: "Đã có bản scan: kiểm tra chữ ký, con dấu rồi xác nhận.",
  },
  resend: { label: "Cần nộp lại", tone: "danger", hint: "Bản scan trước không hợp lệ: nộp bản scan khác." },
  upload: { label: "Chờ nộp bản ký", tone: "info", hint: "In, hai bên ký và đóng dấu, rồi scan và tải lên." },
  accepted: { label: "Đã xác nhận", tone: "success", hint: "Bản ký giấy hợp lệ, hợp đồng đã ký." },
  other: { label: "Khác", tone: "neutral", hint: "" },
};

/** Signed by OTP: the copy filed here is the printed contract with the red seal, not the signing itself. */
const stampedCopy = (item: ContractListItem) => item.signedOnline && item.contractStatus === "Signed";

type Filter = "todo" | "review" | "upload" | "accepted" | "copies" | "overdue" | "all";
const FILTERS: { value: Filter; label: string }[] = [
  { value: "todo", label: "Cần xử lý" },
  { value: "review", label: "Chờ kiểm tra" },
  { value: "upload", label: "Chờ nộp bản ký" },
  { value: "accepted", label: "Đã xác nhận" },
  { value: "copies", label: "Chưa nhận đủ bản giấy" },
  { value: "overdue", label: "Quá hạn nhận lại" },
  { value: "all", label: "Tất cả" },
];

type Party = "" | ContractListItem["partyType"];
const PARTY_LABEL: Record<ContractListItem["partyType"], string> = { BUSINESS: "Doanh nghiệp", PERSON: "Cá nhân" };

function StepBadge({ item }: { item: ContractListItem }) {
  const step = STEPS[item.step];
  const hint =
    stampedCopy(item) && item.step === "upload"
      ? "Đã ký OTP: in bản đã ký, đóng dấu đỏ, rồi scan và tải lên."
      : step.hint;
  return (
    <span title={hint}>
      <StatusBadge tone={step.tone}>{step.label}</StatusBadge>
    </span>
  );
}

/** The paper-signing queue: copies to check first, then contracts waiting for their signed copy. */
export function ContractList() {
  const router = useRouter();
  const { withFileKey } = useFileKey();
  const [loadingFile, setLoadingFile] = useState<string | null>(null);

  async function download(item: ContractListItem) {
    setLoadingFile(item.documentId);
    try {
      const data = await signedEvidenceApi.getOverview(item.documentId);
      const status = item.step === "accepted" ? "Accepted" : "PendingReview";
      const matches = data.evidences.filter(
        (e) => e.status === status && e.versionId === data.currentVersion?.versionId,
      );
      if (matches.length !== 1) {
        toast.info("Kiểm tra phiên bản và chọn bản ký cần tải trong chi tiết hợp đồng.");
        router.push(contractHref(item.documentId));
        return;
      }
      const file = await withFileKey((key) => signedEvidenceApi.downloadFile(matches[0].evidenceId, key, true));
      downloadBlob(file.blob, file.fileName);
    } catch (error) {
      if (!(error instanceof FileKeyCancelled)) toast.error(await blobErrorMessage(error, "Không tải được bản ký."));
    } finally {
      setLoadingFile(null);
    }
  }
  const [filter, setFilter] = useState<Filter>("todo");
  const [search, setSearch] = useState("");
  const [party, setParty] = useState<Party>("");

  const list = useServerList({
    load: signedEvidenceApi.listContracts,
    filters: { search, step: filter, partyType: party },
    initial: { key: "step", dir: "asc" },
  });
  const { data } = list;

  if (list.error) {
    return (
      <Alert variant="destructive">
        <AlertTitle>Không tải được danh sách</AlertTitle>
        <AlertDescription>{list.error}</AlertDescription>
      </Alert>
    );
  }

  const rows = data?.items ?? [];
  const choose = (value: Filter) => setFilter(value);

  return (
    <Card className="gap-0 border-border bg-card p-0 shadow-sm">
      <CardContent className="space-y-4 p-4">
        <div className="flex flex-wrap items-center gap-2">
          <div className="w-full max-w-md">
            <Input
              type="search"
              aria-label="Tìm hợp đồng"
              placeholder="Tìm mã, tên hợp đồng hoặc khách hàng…"
              value={search}
              onChange={(event) => setSearch(event.target.value)}
            />
          </div>
          <select
            aria-label="Lọc loại khách hàng"
            className="h-9 rounded-md border bg-transparent px-3 text-sm"
            value={party}
            onChange={(event) => setParty(event.target.value as Party)}
          >
            <option value="">Cá nhân và doanh nghiệp</option>
            <option value="BUSINESS">Doanh nghiệp</option>
            <option value="PERSON">Cá nhân</option>
          </select>
        </div>
        <div role="group" aria-label="Lọc theo bước ký giấy" className="flex flex-wrap gap-2">
          {FILTERS.map((f) => {
            const selected = filter === f.value;
            return (
              <Button
                key={f.value}
                type="button"
                variant="outline"
                size="sm"
                aria-pressed={selected}
                onClick={() => choose(f.value)}
                className={cn(
                  "rounded-full",
                  selected && "border-primary bg-primary/10 font-semibold text-primary hover:bg-primary/15",
                )}
              >
                {f.label}
                {data && <span className="ml-1 tabular-nums text-muted-foreground">({data.counts[f.value] ?? 0})</span>}
              </Button>
            );
          })}
        </div>

        {!data ? (
          <div className="space-y-3">
            {[0, 1, 2].map((index) => (
              <Skeleton key={index} className="h-12 w-full" />
            ))}
          </div>
        ) : list.total === 0 ? (
          <p className="py-12 text-center text-sm text-muted-foreground">
            {search
              ? "Không tìm thấy hợp đồng phù hợp. Thử đổi từ khóa."
              : filter === "todo"
                ? "Không có hợp đồng nào cần nộp hay kiểm tra bản ký giấy."
                : filter === "copies"
                  ? "Không có hợp đồng nào còn thiếu bản giấy khách gửi lại."
                  : filter === "overdue"
                    ? "Không có hợp đồng nào quá hạn nhận lại bản giấy."
                    : "Không có hợp đồng nào ở bước này."}
          </p>
        ) : (
          <>
            <div className="hidden md:block">
              <Table>
                <TableHeader>
                  <TableRow>
                    <SortHeader
                      label="Mã hợp đồng"
                      column="code"
                      sort={list.sort}
                      onSort={list.sortBy}
                      className="bg-secondary px-3 py-3.5 text-left align-middle text-[13px] font-semibold text-muted-foreground whitespace-nowrap"
                    />
                    <SortHeader
                      label="Tên hợp đồng"
                      column="name"
                      sort={list.sort}
                      onSort={list.sortBy}
                      className="bg-secondary px-3 py-3.5 text-left align-middle text-[13px] font-semibold text-muted-foreground whitespace-nowrap"
                    />
                    <SortHeader
                      label="Khách hàng"
                      column="customer"
                      sort={list.sort}
                      onSort={list.sortBy}
                      className="bg-secondary px-3 py-3.5 text-left align-middle text-[13px] font-semibold text-muted-foreground whitespace-nowrap"
                    />
                    <SortHeader
                      label="Giá trị"
                      column="amount"
                      sort={list.sort}
                      onSort={list.sortBy}
                      className="bg-secondary px-3 py-3.5 text-left align-middle text-[13px] font-semibold text-muted-foreground whitespace-nowrap text-right"
                      firstDir="desc"
                    />
                    <SortHeader
                      label="Bước ký giấy"
                      column="step"
                      sort={list.sort}
                      onSort={list.sortBy}
                      className="bg-secondary px-3 py-3.5 text-left align-middle text-[13px] font-semibold text-muted-foreground whitespace-nowrap text-center"
                    />
                    <TableHead>Bản giấy</TableHead>
                    <TableHead className="pr-4 text-right">Thao tác</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {rows.map((item) => (
                    <TableRow
                      key={item.documentId}
                      className="cursor-pointer"
                      onClick={() => router.push(contractHref(item.documentId))}
                    >
                      <TableCell className="font-semibold">{item.documentCode ?? "Chưa cấp mã"}</TableCell>
                      <TableCell className="min-w-52 max-w-64 whitespace-normal">
                        {item.documentName}
                        {stampedCopy(item) && (
                          <span className="block text-xs text-muted-foreground">
                            {item.paperEvidenceStatus === "Accepted"
                              ? "Ký OTP · đã có bản đóng dấu đỏ"
                              : "Ký OTP · cần bản đóng dấu đỏ"}
                          </span>
                        )}
                      </TableCell>
                      <TableCell className="min-w-32 max-w-64 whitespace-normal">
                        {item.customerName}
                        <span className="block text-xs text-muted-foreground">{PARTY_LABEL[item.partyType]}</span>
                      </TableCell>
                      <TableCell className="text-right font-semibold text-primary tabular-nums">
                        {formatMoney(item.totalAmount)}
                      </TableCell>
                      <TableCell className="text-center">
                        <StepBadge item={item} />
                      </TableCell>
                      <TableCell>
                        <PaperCopiesStatus copies={item.paperCopies} />
                      </TableCell>
                      <TableCell className="text-right">
                        {["review", "accepted"].includes(item.step) && (
                          <Button
                            className="mr-2"
                            variant="outline"
                            size="sm"
                            disabled={loadingFile !== null}
                            onClick={(event) => {
                              event.stopPropagation();
                              void download(item);
                            }}
                          >
                            <Download className="size-4" /> {loadingFile === item.documentId ? "Đang tải…" : "Tải về"}
                          </Button>
                        )}
                        <Button asChild variant="outline" size="sm" onClick={(event) => event.stopPropagation()}>
                          <Link href={contractHref(item.documentId)}>
                            <Eye className="size-4" />{" "}
                            {item.step === "review" ? "Kiểm tra" : item.step === "accepted" ? "Xem" : "Nộp bản ký"}
                          </Link>
                        </Button>
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            </div>
            <ul className="space-y-3 md:hidden">
              {rows.map((item) => (
                <li key={item.documentId}>
                  <Link
                    href={contractHref(item.documentId)}
                    className="block rounded-xl border border-border bg-card p-4 shadow-sm active:bg-secondary/40"
                  >
                    <div className="mb-3 flex items-start justify-between gap-3">
                      <div className="min-w-0">
                        <p className="font-semibold text-foreground">{item.documentCode ?? "Chưa cấp mã"}</p>
                        <p className="mt-1 line-clamp-2 text-sm text-muted-foreground">{item.documentName}</p>
                      </div>
                      <StepBadge item={item} />
                    </div>
                    <div className="grid grid-cols-2 gap-2 rounded-lg border bg-muted/40 p-2.5 text-sm">
                      <div>
                        <p className="text-xs text-muted-foreground">Khách hàng</p>
                        <p className="truncate font-medium">{item.customerName}</p>
                        <p className="text-xs text-muted-foreground">{PARTY_LABEL[item.partyType]}</p>
                      </div>
                      <div>
                        <p className="text-xs text-muted-foreground">Giá trị</p>
                        <p className="truncate font-semibold text-primary">{formatMoney(item.totalAmount)}</p>
                      </div>
                      <div className="col-span-2">
                        <p className="text-xs text-muted-foreground">Bản giấy đã nhận lại</p>
                        <PaperCopiesStatus copies={item.paperCopies} />
                      </div>
                    </div>
                  </Link>
                </li>
              ))}
            </ul>
            <ListPager
              page={list.page}
              pageSize={list.pageSize}
              total={list.total}
              onPage={list.setPage}
              label="hợp đồng"
            />
          </>
        )}
      </CardContent>
    </Card>
  );
}
