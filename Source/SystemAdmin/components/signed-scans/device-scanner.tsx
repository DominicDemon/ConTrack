"use client";

import { useEffect, useRef, useState } from "react";
import {
  ArrowDown,
  ArrowUp,
  CheckCircle2,
  FileCheck2,
  Loader2,
  RefreshCw,
  RotateCcw,
  RotateCw,
  ScanLine,
  Sparkles,
  Square,
  Trash2,
  ZoomIn,
  ZoomOut,
} from "lucide-react";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { Switch } from "@/components/ui/switch";
import { scannerPagesToPdf } from "@/lib/images-to-pdf";

type Mode = { source: string; dpis: string[]; colors: string[] };
type Device = { id: string; name: string; modes?: Mode[] };
type Picture = { blob: Blob; url: string };
/** turns: quarter turns clockwise. back: the second side of a sheet fed two-sided. */
type Page = {
  key: number;
  original: Picture;
  cleaned: Picture | null;
  clean: boolean;
  turns: number;
  blank: boolean;
  back: boolean;
};
type Reply = { feederReady?: boolean | null; devices?: Device[]; error?: string };
type ScanLineMessage = {
  page?: { original: string; cleaned: string | null; blank: boolean };
  done?: boolean;
  pages?: unknown;
  warning?: string | null;
  error?: string;
};

type RequestSettings = { id?: string; source?: string; dpi?: string; color?: string };
const localRequest = (action: string, settings: RequestSettings) =>
  fetch("/api/local-scanner", {
    method: "POST",
    headers: { "Content-Type": "application/json", "X-ConTrack-Scanner": "1" },
    body: JSON.stringify({ action, ...settings }),
  });
async function request(action: string, settings: RequestSettings) {
  const local = ["localhost", "127.0.0.1"].includes(window.location.hostname);
  if (local && settings.id && !settings.id.includes(":")) return localRequest(action, settings);
  const csrf = await fetch("/api/internal/auth/csrf", { cache: "no-store" });
  if (!csrf.ok) throw new Error("Phiên làm việc đã hết hạn. Hãy đăng nhập lại.");
  const { token } = await csrf.json();
  const response = await fetch("/api/internal/network-scanner", {
    method: "POST",
    headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": token },
    body: JSON.stringify({ action, ...settings }),
  });
  // Legacy installations can still list devices on localhost. Never replay a scan.
  if (action === "list" && local && response.status === 404) return localRequest(action, settings);
  if (!response.ok) {
    const failure = await response.json().catch(() => null);
    throw new Error(failure?.message || "Không kết nối được dịch vụ quét mạng.");
  }
  return response;
}

async function callScanner(action: string, settings: RequestSettings = {}): Promise<Reply> {
  const response = await request(action, settings);
  const result = await response.json();
  if (!response.ok || result.error) throw new Error(result.error || "Không truy cập được máy quét.");
  return result;
}

/** Reads the scan line by line; every page is handed over as soon as the scanner has it. */
async function readScan(settings: RequestSettings, onMessage: (message: ScanLineMessage) => void) {
  const response = await request("scan", settings);
  if (!response.ok || !response.body)
    throw new Error((await response.json().catch(() => null))?.error || "Không truy cập được máy quét.");
  const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
  let parts: string[] = [];
  const flush = () => {
    const line = parts.join("").trim();
    parts = [];
    if (line) onMessage(JSON.parse(line));
  };
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    const [first, ...rest] = value.split("\n");
    parts.push(first);
    for (const next of rest) {
      flush();
      parts.push(next);
    }
  }
  flush();
}

function picture(base64: string): Picture {
  const blob = new Blob([Uint8Array.from(atob(base64), (c) => c.charCodeAt(0))], { type: "image/jpeg" });
  return { blob, url: URL.createObjectURL(blob) };
}
const release = (page: Page) => {
  URL.revokeObjectURL(page.original.url);
  if (page.cleaned) URL.revokeObjectURL(page.cleaned.url);
};
const shown = (page: Page) => (page.clean && page.cleaned ? page.cleaned : page.original);

/** The last settings used on this computer. */
const REMEMBERED = "contrack.scanner";
type Settings = { source: string; dpi: string; color: string; clean: boolean };
const DEFAULTS: Settings = { source: "adf", dpi: "300", color: "color", clean: true };
function remembered(): Settings {
  try {
    const saved = JSON.parse(localStorage.getItem(REMEMBERED) ?? "{}");
    return {
      source: ["adf", "duplex", "glass"].includes(saved.source) ? saved.source : DEFAULTS.source,
      dpi: ["200", "300", "600"].includes(saved.dpi) ? saved.dpi : DEFAULTS.dpi,
      color: ["color", "gray", "mono"].includes(saved.color) ? saved.color : DEFAULTS.color,
      clean: saved.clean !== false,
    };
  } catch {
    return DEFAULTS;
  }
}

let nextKey = 1;
const field = "mt-1.5 h-10 w-full rounded-md border bg-card px-3 text-sm";

/** A page turned in quarter turns, always fitted inside its box. */
function PageView({ page, alt }: { page: Page; alt: string }) {
  const sideways = page.turns % 2 === 1;
  return (
    <div className="absolute inset-0 overflow-hidden" style={{ containerType: "size" }}>
      <img
        src={shown(page).url}
        alt={alt}
        draggable={false}
        className="absolute left-1/2 top-1/2 max-w-none object-contain"
        style={{
          width: sideways ? "100cqh" : "100cqw",
          height: sideways ? "100cqw" : "100cqh",
          transform: `translate(-50%, -50%) rotate(${page.turns * 90}deg)`,
        }}
      />
    </div>
  );
}

export function DeviceScanner({ disabled, onFile }: { disabled?: boolean; onFile: (file: File) => void }) {
  const [open, setOpen] = useState(false);
  const [devices, setDevices] = useState<Device[]>([]);
  const [id, setId] = useState("");
  const [settings, setSettings] = useState<Settings>(DEFAULTS);
  const [busy, setBusy] = useState<"" | "list" | "check" | "scan" | "stop" | "pdf">("");
  const [issue, setIssue] = useState("");
  const [notice, setNotice] = useState("");
  const [pages, setPages] = useState<Page[]>([]);
  const [selected, setSelected] = useState(0);
  const [zoom, setZoom] = useState(1);
  const [dragged, setDragged] = useState<number | null>(null);
  const index = Math.min(selected, pages.length - 1);
  const current = pages[index];
  const blanks = pages.filter((page) => page.blank).length;
  const scanning = busy === "scan" || busy === "stop";
  const everyPage = useRef<Page[]>([]);
  // Every page of this opening, kept or removed, so its pictures are released when the dialog closes or the page is left.
  const releaseAll = () => {
    everyPage.current.forEach(release);
    everyPage.current = [];
  };
  useEffect(() => releaseAll, []);

  // The list follows the page shown, also while pages are still coming in.
  const shownThumb = useRef<HTMLButtonElement>(null);
  const currentKey = current?.key;
  useEffect(() => {
    shownThumb.current?.scrollIntoView({ block: "nearest" });
  }, [currentKey, index]);

  const device = devices.find((d) => d.id === id);
  const mode = device?.modes?.find((m) => m.source === settings.source);
  const change = (next: Partial<Settings>, target = device) => {
    const all = { ...settings, ...next };
    const profile = target?.modes?.find((m) => m.source === all.source) ?? target?.modes?.[0];
    if (profile) {
      all.source = profile.source;
      if (!profile.dpis.includes(all.dpi)) all.dpi = profile.dpis.includes("300") ? "300" : profile.dpis[0];
      if (!profile.colors.includes(all.color)) all.color = profile.colors[0];
    }
    setSettings(all);
    setNotice("");
    setIssue("");
    try {
      localStorage.setItem(REMEMBERED, JSON.stringify(all));
    } catch {
      /* Not remembered. */
    }
  };

  async function run(action: "list" | "check" | "pdf", work: () => Promise<void>) {
    setIssue("");
    setNotice("");
    setBusy(action);
    try {
      await work();
    } catch (e) {
      setIssue(e instanceof Error ? e.message : "Không thể quét tài liệu.");
    } finally {
      setBusy("");
    }
  }

  const list = () =>
    run("list", async () => {
      setDevices([]);
      setId("");
      const found = (await callScanner("list")).devices ?? [];
      setDevices(found);
      const selected =
        found.find((d) => d.id === id) ??
        found.find((d) => d.id.startsWith("escl:")) ??
        found.find((d) => d.name.includes("(NET)")) ??
        found[0];
      if (!selected) {
        setIssue("Chưa tìm thấy máy quét. Kiểm tra kết nối của máy chủ và máy quét.");
        return;
      }
      setId(selected.id);
      change(remembered(), selected);
    });

  const check = () =>
    run("check", async () => {
      const result = await callScanner("check", {
        id,
        source: settings.source,
        dpi: settings.dpi,
        color: settings.color,
      });
      // Only "no paper" is worth telling: some HP models say "ready" with an empty tray.
      if (result.feederReady === false) setIssue("Đã kết nối, nhưng khay ADF chưa báo có giấy.");
      else setNotice("Đã kết nối máy quét.");
    });

  async function scan() {
    const { source, dpi, color, clean } = settings,
      before = pages.length;
    let count = 0,
      ended = false;
    setIssue("");
    setNotice("");
    setZoom(1);
    setBusy("scan");
    try {
      await readScan({ id, source, dpi, color }, (message) => {
        if (message.error) throw new Error(message.error);
        if (message.pages)
          throw new Error("ScanBridge trên máy này là bản cũ. Chạy lại: dotnet build tools/ScanBridge -c Release.");
        if (message.page) {
          const page: Page = {
            key: nextKey++,
            original: picture(message.page.original),
            cleaned: message.page.cleaned ? picture(message.page.cleaned) : null,
            clean,
            turns: 0,
            blank: message.page.blank,
            back: source === "duplex" && count % 2 === 1,
          };
          everyPage.current.push(page);
          setPages((all) => [...all, page]);
          setSelected(before + count++);
        }
        if (message.done) {
          ended = true;
          if (message.warning) setIssue(message.warning);
          else setNotice(`Đã quét xong ${count} trang.${source === "glass" ? "" : " Đối chiếu với số tờ đã nạp."}`);
        }
      });
      if (!ended) throw new Error("Kết nối máy quét bị ngắt. Kiểm tra số trang rồi quét tiếp.");
    } catch (e) {
      const reason = e instanceof Error ? e.message : "Không thể quét tài liệu.";
      setIssue(count ? `${reason} Đã giữ ${count} trang vừa quét.` : reason);
    } finally {
      setBusy("");
    }
  }

  async function stop() {
    setBusy("stop");
    await callScanner("stop", { id }).catch(() => setIssue("Không gửi được lệnh dừng. Kiểm tra máy quét."));
  }

  const finish = () =>
    run("pdf", async () => {
      const file = await scannerPagesToPdf(
        pages.map((page) => ({ image: shown(page).blob, turns: page.turns })),
        "ConTrack-" + Date.now() + ".pdf",
      );
      if (file.size > 20 * 1024 * 1024) throw new Error("PDF vượt 20 MB. Bỏ bớt trang hoặc giảm DPI.");
      onFile(file);
      reset();
      setOpen(false);
    });

  const update = (matches: (page: Page, i: number) => boolean, next: (page: Page) => Partial<Page>) =>
    setPages((all) => all.map((page, i) => (matches(page, i) ? { ...page, ...next(page) } : page)));
  const turn = (by: number, matches: (page: Page, i: number) => boolean = (_, i) => i === index) =>
    update(matches, (page) => ({ turns: (page.turns + by) % 4 }));
  function move(from: number, to: number) {
    if (from === to || to < 0 || to >= pages.length) return;
    const copy = [...pages];
    copy.splice(to, 0, ...copy.splice(from, 1));
    setPages(copy);
    setSelected(to);
  }
  function remove(matches: (page: Page, i: number) => boolean) {
    setPages(pages.filter((page, i) => !matches(page, i)));
    setSelected(Math.max(0, index - pages.filter((page, i) => i < index && matches(page, i)).length));
    setNotice("");
  }
  function reset() {
    releaseAll();
    setPages([]);
    setSelected(0);
    setZoom(1);
    setIssue("");
    setNotice("");
  }

  function changeOpen(next: boolean) {
    if (busy && busy !== "list") return;
    if (!next && pages.length && !window.confirm("Bỏ các trang vừa quét?")) return;
    reset();
    setOpen(next);
    if (next) {
      setSettings(remembered());
      void list();
    }
  }

  const tool = { type: "button", variant: "outline", size: "icon", disabled: !!busy } as const;
  return (
    <Dialog open={open} onOpenChange={changeOpen}>
      <Button type="button" disabled={disabled} onClick={() => changeOpen(true)}>
        <ScanLine className="size-4" />
        Quét từ máy Scan
      </Button>
      <DialogContent className="max-h-[94vh] overflow-y-auto sm:max-w-5xl">
        <DialogHeader>
          <DialogTitle className="flex items-center gap-2">
            <ScanLine className="size-5 text-primary" />
            Quét từ máy Scan
          </DialogTitle>
          <DialogDescription>
            Trang hiện ra ngay khi máy quét xong. Có thể quét nhiều lượt rồi ghép thành một PDF.
          </DialogDescription>
        </DialogHeader>
        <div className="grid min-w-0 gap-5 md:grid-cols-[16rem_minmax(0,1fr)]">
          <div className="flex min-w-0 flex-col gap-4 text-sm">
            <fieldset disabled={!!busy} className="grid min-w-0 gap-4">
              <div className="flex items-end gap-2">
                <label className="min-w-0 flex-1">
                  Máy quét
                  <select
                    className={field}
                    value={id}
                    onChange={(e) => {
                      setId(e.target.value);
                      change(
                        {},
                        devices.find((d) => d.id === e.target.value),
                      );
                    }}
                  >
                    {!devices.length && <option value="">{busy === "list" ? "Đang tìm…" : "Chưa có thiết bị"}</option>}
                    {devices.map((d) => (
                      <option key={d.id} value={d.id}>
                        {d.name}
                      </option>
                    ))}
                  </select>
                </label>
                <Button
                  variant="outline"
                  size="icon"
                  className="size-10"
                  type="button"
                  aria-label="Tìm lại máy quét"
                  title="Tìm lại máy quét"
                  onClick={() => void list()}
                >
                  <RefreshCw />
                </Button>
              </div>
              <label>
                Nguồn giấy
                <select className={field} value={settings.source} onChange={(e) => change({ source: e.target.value })}>
                  {[
                    ["adf", "Khay ADF · Một mặt"],
                    ["duplex", "Khay ADF · Hai mặt"],
                    ["glass", "Mặt kính"],
                  ]
                    .filter(([key]) => !device?.modes || device.modes.some((m) => m.source === key))
                    .map(([key, label]) => (
                      <option key={key} value={key}>
                        {label}
                      </option>
                    ))}
                </select>
              </label>
              <div className="grid grid-cols-2 gap-3">
                <label>
                  Độ phân giải
                  <select className={field} value={settings.dpi} onChange={(e) => change({ dpi: e.target.value })}>
                    {(mode?.dpis ?? ["200", "300", "600"]).map((n) => (
                      <option key={n} value={n}>
                        {n} DPI
                      </option>
                    ))}
                  </select>
                </label>
                <label>
                  Chế độ màu
                  <select className={field} value={settings.color} onChange={(e) => change({ color: e.target.value })}>
                    {[
                      ["color", "Có màu"],
                      ["gray", "Thang xám"],
                      ["mono", "Đen trắng"],
                    ]
                      .filter(([key]) => !mode || mode.colors.includes(key))
                      .map(([key, label]) => (
                        <option key={key} value={key}>
                          {label}
                        </option>
                      ))}
                  </select>
                </label>
              </div>
              <label className="flex cursor-pointer items-start justify-between gap-3">
                <span>
                  Tự làm đẹp trang
                  <span className="block text-xs text-muted-foreground">
                    Làm thẳng, bỏ sọc bụi và viền đen, làm trắng nền.
                  </span>
                </span>
                <Switch
                  checked={settings.clean}
                  onCheckedChange={(clean) => {
                    change({ clean });
                    update(
                      () => true,
                      () => ({ clean }),
                    );
                  }}
                />
              </label>
            </fieldset>
            <div className="grid gap-2">
              {scanning ? (
                <Button type="button" variant="outline" disabled={busy === "stop"} onClick={() => void stop()}>
                  <Square />
                  {busy === "stop" ? "Đang dừng…" : "Dừng quét"}
                </Button>
              ) : (
                <Button
                  type="button"
                  variant={pages.length ? "outline" : "default"}
                  disabled={!!busy || !id}
                  onClick={() => void scan()}
                >
                  <ScanLine />
                  {pages.length ? "Quét thêm" : "Bắt đầu quét"}
                </Button>
              )}
              {!pages.length && !scanning && (
                <Button variant="ghost" type="button" disabled={!!busy || !id} onClick={() => void check()}>
                  Kiểm tra kết nối
                </Button>
              )}
            </div>
            {busy && busy !== "pdf" && (
              <p role="status" className="flex items-center gap-2">
                <Loader2 className="size-4 animate-spin" />
                {busy === "list"
                  ? "Đang tìm máy quét…"
                  : busy === "check"
                    ? "Đang kết nối…"
                    : pages.length
                      ? `Đang quét… Đã có ${pages.length} trang`
                      : "Đang quét trang đầu…"}
              </p>
            )}
            {notice && (
              <p role="status" className="flex gap-2 text-green-700 dark:text-green-300">
                <CheckCircle2 className="size-5 shrink-0" />
                {notice}
              </p>
            )}
            {issue && (
              <p role="alert" className="text-destructive">
                {issue}
              </p>
            )}
          </div>

          <div className="flex min-w-0 flex-col gap-3">
            <div className="flex min-h-9 flex-wrap items-center gap-2">
              {current ? (
                <>
                  <span className="mr-auto text-sm">
                    <strong>Trang {index + 1}</strong> / {pages.length}
                    {current.blank && " · trang trắng"}
                  </span>
                  {current.cleaned && (
                    <Button
                      type="button"
                      variant="outline"
                      disabled={!!busy}
                      title={current.clean ? "Đang xem bản đã làm đẹp" : "Đang xem bản gốc"}
                      onClick={() =>
                        update(
                          (_, i) => i === index,
                          (page) => ({ clean: !page.clean }),
                        )
                      }
                    >
                      <Sparkles />
                      {current.clean ? "Dùng bản gốc" : "Dùng bản làm đẹp"}
                    </Button>
                  )}
                  <Button
                    {...tool}
                    disabled={false}
                    aria-label={zoom > 1 ? "Thu nhỏ" : "Phóng to"}
                    title={zoom > 1 ? "Thu nhỏ" : "Phóng to"}
                    onClick={() => setZoom(zoom > 1 ? 1 : 2.5)}
                  >
                    {zoom > 1 ? <ZoomOut /> : <ZoomIn />}
                  </Button>
                  <Button {...tool} aria-label="Xoay trái" title="Xoay trái" onClick={() => turn(3)}>
                    <RotateCcw />
                  </Button>
                  <Button {...tool} aria-label="Xoay phải" title="Xoay phải" onClick={() => turn(1)}>
                    <RotateCw />
                  </Button>
                  <Button
                    {...tool}
                    aria-label="Đưa trang lên trước"
                    title="Đưa trang lên trước"
                    disabled={!!busy || index === 0}
                    onClick={() => move(index, index - 1)}
                  >
                    <ArrowUp />
                  </Button>
                  <Button
                    {...tool}
                    aria-label="Đưa trang ra sau"
                    title="Đưa trang ra sau"
                    disabled={!!busy || index === pages.length - 1}
                    onClick={() => move(index, index + 1)}
                  >
                    <ArrowDown />
                  </Button>
                  <Button
                    {...tool}
                    aria-label="Bỏ trang"
                    title="Bỏ trang"
                    onClick={() => remove((_, i) => i === index)}
                  >
                    <Trash2 />
                  </Button>
                </>
              ) : (
                <span className="text-sm text-muted-foreground">Chưa có trang nào</span>
              )}
            </div>
            <div className="flex h-[58vh] gap-3 rounded-xl border bg-muted/60 p-3">
              {current ? (
                <>
                  <ol className="flex w-24 shrink-0 flex-col gap-2 overflow-y-auto pr-1" aria-label="Các trang đã quét">
                    {pages.map((page, i) => (
                      <li
                        key={page.key}
                        draggable={!busy}
                        onDragStart={() => setDragged(i)}
                        onDragEnd={() => setDragged(null)}
                        onDragOver={(e) => {
                          if (dragged !== null) e.preventDefault();
                        }}
                        onDrop={() => {
                          if (dragged !== null) move(dragged, i);
                          setDragged(null);
                        }}
                      >
                        <button
                          type="button"
                          ref={index === i ? shownThumb : undefined}
                          aria-label={`Xem trang ${i + 1}${page.blank ? ", trang trắng" : ""}`}
                          aria-current={index === i}
                          onClick={() => setSelected(i)}
                          className={
                            "w-full rounded-md border-2 border-transparent p-1 text-xs aria-[current=true]:border-primary" +
                            (dragged === i ? " opacity-40" : "")
                          }
                        >
                          <span className="relative block aspect-[210/297] w-full overflow-hidden rounded-sm bg-background shadow-sm">
                            <PageView page={page} alt="" />
                          </span>
                          <span className="mt-1 block">
                            {i + 1}
                            {page.blank && <span className="text-muted-foreground"> · trắng</span>}
                          </span>
                        </button>
                      </li>
                    ))}
                  </ol>
                  <div className="min-w-0 flex-1 overflow-auto">
                    <div className="relative" style={{ width: `${zoom * 100}%`, height: `${zoom * 100}%` }}>
                      <PageView page={current} alt={"Nội dung trang " + (index + 1)} />
                    </div>
                  </div>
                </>
              ) : (
                <div className="m-auto grid max-w-xs justify-items-center gap-2 text-center text-sm text-muted-foreground">
                  {scanning ? (
                    <Loader2 className="size-10 animate-spin" />
                  ) : (
                    <ScanLine className="size-10" strokeWidth={1.3} />
                  )}
                  {scanning
                    ? "Máy đang quét trang đầu tiên…"
                    : settings.source === "glass"
                      ? "Đặt một trang úp lên mặt kính rồi bấm Bắt đầu quét."
                      : "Nạp giấy vào khay trên của máy rồi bấm Bắt đầu quét. Mỗi lượt tối đa 50 tờ."}
                </div>
              )}
            </div>
            {pages.length > 1 && (
              <div className="flex flex-wrap gap-2">
                {pages.some((page) => page.back) && (
                  <Button
                    type="button"
                    variant="outline"
                    disabled={!!busy}
                    onClick={() => turn(2, (page) => page.back)}
                  >
                    <RotateCw />
                    Xoay các mặt sau 180°
                  </Button>
                )}
                <Button type="button" variant="outline" disabled={!!busy} onClick={() => turn(2, () => true)}>
                  <RotateCw />
                  Xoay cả tập 180°
                </Button>
                {blanks > 0 && (
                  <Button
                    type="button"
                    variant="outline"
                    disabled={!!busy}
                    onClick={() => remove((page) => page.blank)}
                  >
                    <Trash2 />
                    Bỏ {blanks} trang trắng
                  </Button>
                )}
              </div>
            )}
          </div>
        </div>
        <div className="flex flex-wrap justify-end gap-2 border-t pt-4">
          <Button variant="ghost" type="button" disabled={!!busy && busy !== "list"} onClick={() => changeOpen(false)}>
            Hủy
          </Button>
          <Button type="button" disabled={!!busy || !pages.length} onClick={() => void finish()}>
            {busy === "pdf" ? <Loader2 className="animate-spin" /> : <FileCheck2 />}
            {busy === "pdf"
              ? "Đang ghép PDF…"
              : pages.length
                ? `Ghép ${pages.length} trang thành PDF`
                : "Ghép thành PDF"}
          </Button>
        </div>
      </DialogContent>
    </Dialog>
  );
}
