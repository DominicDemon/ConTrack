"use client";

import { useState } from "react";
import { Loader2, RefreshCw, ScanLine, CheckCircle2, Trash2, ArrowUp, ArrowDown, RotateCw } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { scannerPagesToPdf } from "./images-to-pdf";

type Device = { id: string; name: string };
type Page = { url: string; number: number; rotated: boolean };
type Reply = { feederReady?: boolean | null; devices?: Device[]; pages?: string[]; warning?: string; error?: string };

async function callScanner(action: string, settings = {}): Promise<Reply> {
  const response = await fetch("/api/local-scanner", {
    method: "POST", headers: { "Content-Type": "application/json", "X-ConTrack-Scanner": "1" },
    body: JSON.stringify({ action, ...settings }),
  });
  const result = await response.json();
  if (!response.ok) throw new Error(result.error || "Không truy cập được máy quét.");
  return result;
}

const field = "mt-1.5 h-10 w-full rounded-md border bg-background px-3 text-sm";
export function DeviceScanner({ disabled, onFile }: { disabled?: boolean; onFile: (file: File) => void }) {
  const [open, setOpen] = useState(false);
  const [devices, setDevices] = useState<Device[]>([]);
  const [id, setId] = useState("");
  const [source, setSource] = useState("adf");
  const [paperPlaced, setPaperPlaced] = useState(false);
  const [dpi, setDpi] = useState("300");
  const [color, setColor] = useState("color");
  const [busy, setBusy] = useState("");
  const [issue, setIssue] = useState("");
  const [notice, setNotice] = useState("");
  const [pages, setPages] = useState<Page[]>([]);
  const [index, setIndex] = useState(0);
  const current = pages[index];

  async function perform(action: "list" | "check" | "scan" | "pdf") {
    if (action === "scan" && !paperPlaced) return;
    if (action !== "pdf") setPaperPlaced(false);
    setIssue("");
    setNotice("");
    setBusy({ list: "Đang tìm máy quét…", check: "Đang kết nối…", scan: "Đang quét tài liệu…", pdf: "Đang ghép PDF…" }[action]);
    try {
      if (action === "pdf") {
        const file = await scannerPagesToPdf(pages, "ConTrack-" + Date.now() + ".pdf");
        if (file.size > 20 * 1024 * 1024) throw new Error("PDF vượt 20 MB. Bỏ bớt trang hoặc giảm DPI.");
        onFile(file);
        setPages([]);
        setOpen(false);
        return;
      }
      const result = await callScanner(action, { id, source, dpi, color });
      if (action === "list") {
        const list = result.devices ?? [];
        setDevices(list);
        setId((list.find(d => d.id === id) ?? list.find(d => d.name.includes("4103") && d.name.includes("(NET)")) ?? list.find(d => d.name.includes("4103")) ?? list[0])?.id ?? "");
        if (!list.length) setIssue("Chưa tìm thấy máy quét WIA. Kiểm tra nguồn, mạng và driver.");
      } else if (action === "check") {
        setNotice("Kết nối thành công. Chưa quét giấy.");
        if (result.feederReady === false) setIssue("Khay ADF chưa báo có giấy. Nạp giấy vào khay trên rồi thử lại.");
      } else {
        if (!result.pages?.length) throw new Error("Máy không trả về trang nào.");
        setIndex(0);
        setPages(result.pages.map((data, i) => ({ number: i + 1, rotated: false, url: "data:image/jpeg;base64," + data })));
        setIssue(result.warning ?? "");
      }
    } catch (e) {
      setIssue(e instanceof Error ? e.message : "Không thể quét tài liệu.");
      if (action === "list") { setDevices([]); setId(""); }
    } finally { setBusy(""); }
  }

  function rotate(target: "current" | "backs" | "all") {
    setPages(previous => previous.map((page, i) => {
      // The original scan number identifies the back even after moving or deleting pages.
      if (target === "current" && i !== index) return page;
      if (target === "backs" && page.number % 2 !== 0) return page;
      return { ...page, rotated: !page.rotated };
    }));
  }

  function move(to: number) {
    const copy = [...pages];
    [copy[index], copy[to]] = [copy[to], copy[index]];
    setPages(copy);
    setIndex(to);
  }

  function changeOpen(next: boolean) {
    if (busy) return;
    if (!next && pages.length && !window.confirm("Bỏ các trang vừa quét?")) return;
    setOpen(next);
    setPages([]);
    setIndex(0);
    if (next) void perform("list");
  }

  return <Dialog open={open} onOpenChange={changeOpen}>
    <Button type="button" disabled={disabled} onClick={() => changeOpen(true)}>
      <ScanLine className="size-4"/>Quét từ máy Scan
    </Button>
    <DialogContent aria-describedby={undefined} className="max-h-[92vh] overflow-y-auto sm:max-w-3xl">
      <DialogHeader>
        <DialogTitle className="flex items-center gap-2"><ScanLine className="size-5 text-primary"/>Quét từ máy Scan</DialogTitle>
      </DialogHeader>
      {current ? <>
        <div className="flex flex-wrap items-center justify-between gap-2">
          <strong>Bản quét · {pages.length} trang</strong>
          <span className="text-sm text-muted-foreground">Trang {index + 1} / {pages.length}</span>
        </div>
        <div className="flex h-[44vh] gap-3 rounded-xl border bg-muted/60 p-3">
          <div className="flex w-20 flex-col gap-2 overflow-y-auto">
            {pages.map((p, i) => <button key={p.number} type="button" aria-label={"Xem trang " + (i+1)}
              disabled={!!busy} aria-pressed={index === i} onClick={() => setIndex(i)}
              className="rounded-md border-2 border-transparent p-1 text-xs aria-pressed:border-primary">
              <img loading="lazy" src={p.url} style={{ transform: p.rotated ? "rotate(180deg)" : undefined }} alt="" className="w-full rounded-sm"/>{i+1}
            </button>)}
          </div>
          <img src={current.url} style={{ transform: current.rotated ? "rotate(180deg)" : undefined }} alt={"Nội dung trang " + (index+1)} className="min-w-0 flex-1 object-contain"/>
        </div>
        <div className="flex flex-wrap gap-2">
          {source !== "glass" && <>
            <Button type="button" variant="outline" disabled={!!busy} onClick={() => rotate("current")}>
              <RotateCw/>Xoay trang 180°
            </Button>
            {source === "duplex" && pages.some(p => p.number % 2 === 0) &&
              <Button type="button" variant="outline" disabled={!!busy} onClick={() => rotate("backs")}>
                Xoay các mặt sau 180°
              </Button>}
            {pages.length > 1 &&
              <Button type="button" variant="outline" disabled={!!busy} onClick={() => rotate("all")}>
                Xoay cả tập 180°
              </Button>}
          </>}
          <Button type="button" variant="outline" disabled={!!busy || !index} onClick={() => move(index-1)}><ArrowUp/>Lên</Button>
          <Button type="button" variant="outline" disabled={!!busy || index === pages.length-1} onClick={() => move(index+1)}><ArrowDown/>Xuống</Button>
          <Button type="button" variant="outline" disabled={!!busy} onClick={() => {
            setPages(pages.filter((_, i) => i !== index)); setIndex(Math.max(0,index-1)); setIssue("");
          }}><Trash2/>Bỏ trang</Button>
        </div>
      </> : <fieldset disabled={!!busy} className="grid min-w-0 gap-4 text-sm" onChange={() => {setNotice("");setIssue("");}}>
        <div className="flex items-end gap-2">
          <label className="min-w-0 flex-1 font-medium">Máy quét
            <select className={field} value={id} onChange={e=>{setId(e.target.value);setPaperPlaced(false);}}>
              {!devices.length && <option value="">Chưa có thiết bị</option>}
              {devices.map(d=><option key={d.id} value={d.id}>{d.name}</option>)}
            </select>
          </label>
          <Button variant="outline" type="button" aria-label="Tìm lại thiết bị" onClick={()=>void perform("list")}><RefreshCw/></Button>
        </div>
        <div className="grid gap-3 sm:grid-cols-3">
          <label>Nguồn giấy<select className={field} value={source} onChange={e=>{setSource(e.target.value);setPaperPlaced(false);}}>
            <option value="duplex">Khay ADF · Hai mặt</option><option value="adf">Khay ADF · Một mặt</option><option value="glass">Mặt kính</option>
          </select></label>
          <label>Độ phân giải<select className={field} value={dpi} onChange={e=>setDpi(e.target.value)}>
            {["200","300","600"].map(n=><option key={n} value={n}>{n} DPI</option>)}
          </select></label>
          <label>Chế độ màu<select className={field} value={color} onChange={e=>setColor(e.target.value)}>
            <option value="color">Có màu</option><option value="gray">Thang xám</option><option value="mono">Đen trắng</option>
          </select></label>
        </div>
        {source === "glass" && <p className="text-muted-foreground">Đặt một trang lên mặt kính.</p>}
        <label className="flex cursor-pointer items-center gap-2">
          <input type="checkbox" className="size-4 accent-primary" checked={paperPlaced}
            onChange={e => setPaperPlaced(e.target.checked)} />
          {source === "glass" ? "Tôi đã đặt tài liệu lên mặt kính" : "Tôi đã nạp giấy vào khay ADF"}
        </label>
      </fieldset>}
      {busy && <p role="status" className="flex items-center gap-2 text-sm"><Loader2 className="size-4 animate-spin"/>{busy}</p>}
      {notice && <p role="status" className="flex gap-2 text-sm text-green-700 dark:text-green-300"><CheckCircle2 className="size-5"/>{notice}</p>}
      {issue && <p role="alert" className="text-sm text-destructive">{issue}</p>}
      <div className="flex flex-wrap justify-end gap-2 border-t pt-4">
        <Button variant="ghost" type="button" disabled={!!busy} onClick={()=>changeOpen(false)}>Hủy</Button>
        {current ? <Button type="button" disabled={!!busy} onClick={()=>void perform("pdf")}>Ghép PDF và thêm</Button> : <>
          <Button variant="outline" type="button" disabled={!!busy || !id} onClick={()=>void perform("check")}>Kiểm tra kết nối</Button>
          <Button type="button" disabled={!!busy || !id || !paperPlaced} onClick={()=>void perform("scan")}><ScanLine/>Bắt đầu quét</Button>
        </>}
      </div>
    </DialogContent>
  </Dialog>;
}
