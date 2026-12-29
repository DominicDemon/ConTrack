"use client";
import { useEffect, useMemo, useState } from "react";
import { useRouter } from "next/navigation";
import { FilePlus2, Loader2 } from "lucide-react";
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Button } from "@/components/ui/button";
import { internalApi, type DependentSource, type DependentTemplateOption } from "@/services/internal-api";
import { internalStyles as ui } from "./internal-theme";
import s from "./workspace.module.css";

/**
 * "Tạo văn bản phụ thuộc" next to a signed contract's Mở: pick an appendix, handover or acceptance record, payment
 * request… template; the new draft opens with the contract's parties, number, signing date and value filled in.
 */
export function DependentDocumentButton({ contractId, contractName }: { contractId: string; contractName: string }) {
  const [open, setOpen] = useState(false);
  return <>
    <button type="button" className={ui.secondaryButton} onClick={() => setOpen(true)} aria-label={`Tạo văn bản phụ thuộc của ${contractName}`}>
      <FilePlus2 size={15}/>Tạo văn bản phụ thuộc</button>
    {open && <DependentDocumentDialog contractId={contractId} contractName={contractName} close={() => setOpen(false)}/>}
  </>;
}

function DependentDocumentDialog({ contractId, contractName, close }: { contractId: string; contractName: string; close: () => void }) {
  const router = useRouter();
  const [source, setSource] = useState<DependentSource | null>(null);
  const [error, setError] = useState("");
  const [search, setSearch] = useState("");
  const [chosen, setChosen] = useState<string>("");
  useEffect(() => {
    let active = true;
    internalApi<DependentSource>(`/contract-drafts/${encodeURIComponent(contractId)}/dependent-templates`)
      .then(v => { if (active) { setSource(v); setChosen(v.templates[0]?.id ?? ""); } })
      .catch(e => { if (active) setError(e.message); });
    return () => { active = false; };
  }, [contractId]);
  // The contract's own child templates first ("Gợi ý"), then one group per document type.
  const groups = useMemo(() => {
    const needle = search.trim().toLocaleLowerCase("vi");
    const shown = (source?.templates ?? []).filter(t => !needle || t.name.toLocaleLowerCase("vi").includes(needle));
    const byGroup = new Map<string, DependentTemplateOption[]>();
    for (const t of shown) {
      const group = t.suggested ? "Gợi ý cho hợp đồng này" : t.typeName;
      byGroup.set(group, [...(byGroup.get(group) ?? []), t]);
    }
    return [...byGroup.entries()];
  }, [source, search]);
  const values = source?.parentValues ?? {};
  const create = () => router.push(`/workspace/contracts/drafts/new?parent=${encodeURIComponent(contractId)}&template=${encodeURIComponent(chosen)}`);

  return <Dialog open onOpenChange={next => { if (!next) close(); }}>
    <DialogContent className="sm:max-w-xl">
      <DialogHeader>
        <DialogTitle>Tạo văn bản phụ thuộc</DialogTitle>
        <DialogDescription>{contractName}{values.PARENT_CONTRACT_NUMBER ? ` · ${values.PARENT_CONTRACT_NUMBER}` : ""}{values.PARENT_SIGN_DATE ? ` · ký ${values.PARENT_SIGN_DATE}` : ""}.
          Văn bản mới lấy Bên A, Bên B, số, ngày ký và giá trị của hợp đồng này; kiểm tra lại trước khi lưu.</DialogDescription>
      </DialogHeader>
      {error ? <p role="alert" className={ui.error}>{error}</p>
        : !source ? <p className={s.muted}><Loader2 className="inline size-4 animate-spin"/> Đang tải mẫu…</p>
        : source.templates.length === 0 ? <p className={s.muted}>Chưa có mẫu văn bản phụ thuộc. Tạo mẫu phụ lục, biên bản hoặc đề nghị thanh toán ở Quản lý văn bản.</p>
        : <>
          <input type="search" className={ui.field} placeholder="Tìm mẫu…" value={search} onChange={e => setSearch(e.target.value)} aria-label="Tìm mẫu"/>
          <div className="max-h-80 overflow-y-auto" role="radiogroup" aria-label="Mẫu văn bản">
            {groups.length === 0 && <p className={s.muted}>Không có mẫu phù hợp.</p>}
            {groups.map(([group, templates]) => <fieldset key={group} className="mb-3">
              <legend className={s.muted} style={{ fontSize: 13, marginBottom: 4 }}>{group}</legend>
              {templates.map(t => <label key={t.id} className="flex cursor-pointer items-center gap-2 rounded-md px-2 py-1.5 hover:bg-accent">
                <input type="radio" name="dependent-template" value={t.id} checked={chosen === t.id} onChange={() => setChosen(t.id)}/>
                <span>{t.name}{t.suggested && <span className={s.muted}> · {t.typeName}</span>}</span>
              </label>)}
            </fieldset>)}
          </div>
        </>}
      <DialogFooter>
        <Button type="button" variant="outline" onClick={close}>Hủy</Button>
        <Button type="button" disabled={!chosen || !source} onClick={create}><FilePlus2 className="size-4"/>Tạo</Button>
      </DialogFooter>
    </DialogContent>
  </Dialog>;
}
