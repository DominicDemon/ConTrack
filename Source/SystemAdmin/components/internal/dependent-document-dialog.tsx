"use client";
import { useEffect, useMemo, useState } from "react";
import { useRouter } from "next/navigation";
import { FilePlus2, Loader2 } from "lucide-react";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { Button } from "@/components/ui/button";
import { internalApi, type DependentSource } from "@/services/internal-api";
import { useDocumentCategories } from "./use-document-categories";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import s from "./workspace.module.css";

/**
 * "Tạo văn bản phụ thuộc" next to a signed contract's Mở: pick an appendix, handover or acceptance record, payment
 * request… template; the new draft opens with the contract's parties, number, signing date and value filled in.
 */
export function DependentDocumentButton({ contractId, contractName }: { contractId: string; contractName: string }) {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button
        type="button"
        className={ui.secondaryButton}
        onClick={() => setOpen(true)}
        aria-label={`Tạo văn bản phụ thuộc của ${contractName}`}
      >
        <FilePlus2 size={15} />
        Tạo văn bản phụ thuộc
      </button>
      {open && (
        <DependentDocumentDialog contractId={contractId} contractName={contractName} close={() => setOpen(false)} />
      )}
    </>
  );
}

export function DependentDocumentDialog({
  contractId,
  contractName,
  close,
}: {
  contractId: string;
  contractName: string;
  close: () => void;
}) {
  const router = useRouter();
  const [source, setSource] = useState<DependentSource | null>(null);
  const [error, setError] = useState("");
  const [search, setSearch] = useState("");
  const [type, setType] = useState<number | null>(null);
  const [chosen, setChosen] = useState<string>("");
  const categories = useDocumentCategories();
  useEffect(() => {
    let active = true;
    internalApi<DependentSource>(`/contract-drafts/${encodeURIComponent(contractId)}/dependent-templates`)
      .then((v) => {
        if (active) {
          setSource(v);
          setType(v.templates[0]?.documentType ?? null);
          setChosen(v.templates[0]?.id ?? "");
        }
      })
      .catch((e) => {
        if (active) setError(e.message);
      });
    return () => {
      active = false;
    };
  }, [contractId]);
  // Every dependent document type (not Hợp đồng, not Báo giá), including those with no template yet.
  const types = useMemo(() => {
    const count = new Map<number, number>();
    for (const t of source?.templates ?? []) count.set(t.documentType, (count.get(t.documentType) ?? 0) + 1);
    const list = (categories ?? [])
      .filter((c) => c.id !== 1 && c.id !== 99 && (c.active || count.has(c.id)))
      .map((c) => ({ id: c.id, name: c.name }));
    for (const t of source?.templates ?? [])
      if (!list.some((c) => c.id === t.documentType)) list.push({ id: t.documentType, name: t.typeName });
    return list.map((c) => ({ ...c, count: count.get(c.id) ?? 0 }));
  }, [categories, source]);
  const typeCount = types.find((c) => c.id === type)?.count ?? 0;
  const shown = useMemo(() => {
    const needle = search.trim().toLocaleLowerCase("vi");
    return (source?.templates ?? []).filter(
      (t) => t.documentType === type && (!needle || t.name.toLocaleLowerCase("vi").includes(needle)),
    );
  }, [source, search, type]);
  const pickType = (next: number) => {
    setType(next);
    setSearch("");
    setChosen((source?.templates ?? []).find((t) => t.documentType === next)?.id ?? "");
  };
  const values = source?.parentValues ?? {};
  const create = () =>
    router.push(
      `/workspace/contracts/drafts/new?parent=${encodeURIComponent(contractId)}&template=${encodeURIComponent(chosen)}`,
    );

  return (
    <Dialog
      open
      onOpenChange={(next) => {
        if (!next) close();
      }}
    >
      <DialogContent className="sm:max-w-xl">
        <DialogHeader>
          <DialogTitle>Tạo văn bản phụ thuộc</DialogTitle>
          <DialogDescription>
            {contractName}
            {values.PARENT_CONTRACT_NUMBER ? ` · ${values.PARENT_CONTRACT_NUMBER}` : ""}
            {values.PARENT_SIGN_DATE ? ` · ký ${values.PARENT_SIGN_DATE}` : ""}. Văn bản mới lấy Bên A, Bên B, số, ngày
            ký và giá trị của hợp đồng này; kiểm tra lại trước khi lưu.
          </DialogDescription>
        </DialogHeader>
        {error ? (
          <p role="alert" className={ui.error}>
            {error}
          </p>
        ) : !source ? (
          <p className={s.muted}>
            <Loader2 className="inline size-4 animate-spin" /> Đang tải mẫu…
          </p>
        ) : source.templates.length === 0 ? (
          <p className={s.muted}>
            Chưa có mẫu văn bản phụ thuộc. Tạo mẫu phụ lục, biên bản hoặc đề nghị thanh toán ở Quản lý văn bản.
          </p>
        ) : (
          <>
            <label className="grid gap-1 text-sm font-medium">
              Loại văn bản
              <select className={ui.field} value={type ?? ""} onChange={(e) => pickType(Number(e.target.value))}>
                {type === null && <option value="">Chọn loại văn bản</option>}
                {types.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                    {c.count ? ` (${c.count} mẫu)` : " (chưa có mẫu)"}
                  </option>
                ))}
              </select>
            </label>
            {type !== null && typeCount === 0 ? (
              <p className={s.muted}>Loại này chưa có mẫu. Tạo mẫu ở Quản lý văn bản rồi quay lại.</p>
            ) : (
              <>
                {typeCount > 5 && (
                  <input
                    type="search"
                    className={ui.field}
                    placeholder="Tìm mẫu…"
                    value={search}
                    onChange={(e) => setSearch(e.target.value)}
                    aria-label="Tìm mẫu"
                  />
                )}
                <div className="max-h-72 overflow-y-auto" role="radiogroup" aria-label="Mẫu văn bản">
                  {shown.length === 0 && <p className={s.muted}>Không có mẫu phù hợp.</p>}
                  {shown.map((t) => (
                    <label
                      key={t.id}
                      className="flex cursor-pointer items-center gap-2 rounded-md px-2 py-1.5 hover:bg-accent"
                    >
                      <input
                        type="radio"
                        name="dependent-template"
                        value={t.id}
                        checked={chosen === t.id}
                        onChange={() => setChosen(t.id)}
                      />
                      <span>
                        {t.name}
                        {t.suggested && <span className={s.muted}> · gợi ý cho hợp đồng này</span>}
                      </span>
                    </label>
                  ))}
                </div>
              </>
            )}
          </>
        )}
        <DialogFooter>
          <Button type="button" variant="outline" onClick={close}>
            Hủy
          </Button>
          <Button type="button" disabled={!chosen || !source} onClick={create}>
            <FilePlus2 className="size-4" />
            Tạo
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
