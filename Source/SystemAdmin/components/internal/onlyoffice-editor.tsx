"use client";
import { forwardRef, useCallback, useEffect, useId, useImperativeHandle, useRef, useState } from "react";
import { internalApi } from "@/services/internal-api";

type DocEditor = { destroyEditor(): void; downloadAs(format: string): void };
declare global { interface Window { DocsAPI?: { DocEditor: new (id: string, config: object) => DocEditor } } }
export type OnlyOfficeHandle = { getDocx(): Promise<string>; getXlsx(): Promise<string> };
type Session = { documentServerUrl: string; config: object; token: string };
const scripts = new Map<string, Promise<void>>();
let customerCsrf: string | undefined;
async function customerApi<T>(path: string, method: string, body: unknown): Promise<T> {
  if (!customerCsrf) {
    const csrf = await fetch("/api/customer/auth/csrf", { credentials: "same-origin", cache: "no-store" });
    if (!csrf.ok) throw new Error("Không tạo được phiên ONLYOFFICE phía khách hàng.");
    customerCsrf = (await csrf.json()).token as string;
  }
  const response = await fetch(`/api/customer${path}`, { method, credentials: "same-origin", cache: "no-store",
    headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": customerCsrf }, body: JSON.stringify(body) });
  if (!response.ok) {
    if (response.status === 400) customerCsrf = undefined;
    const result = await response.json().catch(() => null);
    throw new Error(result?.message ?? "Không mở được tài liệu chia sẻ.");
  }
  return response.json() as Promise<T>;
}

function loadScript(server: string) {
  const src = `${server}/web-apps/apps/api/documents/api.js`;
  if (!scripts.has(src)) scripts.set(src, new Promise<void>((resolve, reject) => {
    const tag = document.createElement("script"); tag.src = src;
    tag.onload = () => resolve();
    tag.onerror = () => { scripts.delete(src); reject(new Error(`Không kết nối được ONLYOFFICE tại ${server}.`)); };
    document.head.appendChild(tag);
  }));
  return scripts.get(src)!;
}

const OnlyOfficeEditor = forwardRef<OnlyOfficeHandle, {
  fileName: string; base64: string; onChange: () => void; onError: (message: string) => void;
  onReady?: () => void; spreadsheet?: boolean; readOnly?: boolean; customerMode?: boolean;
}>(function OnlyOfficeEditor({ fileName, base64, onChange, onError, onReady, spreadsheet = false, readOnly = false, customerMode = false }, ref) {
  const id = "onlyoffice-" + useId().replace(/:/g, "");
  const editor = useRef<DocEditor | null>(null);
  const pending = useRef<((url: string) => void) | null>(null);
  const unsent = useRef(false);
  const sent = useRef<(() => void) | null>(null);
  const [ready, setReady] = useState(false);
  const callbacks = useRef({ onChange, onError, onReady });
  callbacks.current = { onChange, onError, onReady };
  /** Ends the focus guard below a moment after the editor is up (it takes the focus then). */
  const settled = useRef<(() => void) | null>(null);

  useEffect(() => {
    let active = true;
    void (async () => {
      try {
        const input = { fileName, base64, spreadsheet, readOnly };
        const session = customerMode
          ? await customerApi<Session>("/onlyoffice/session", "POST", input)
          : await internalApi<Session>("/onlyoffice/session", "POST", input);
        await loadScript(session.documentServerUrl);
        if (!active) return;
        if (!window.DocsAPI) throw new Error("Không khởi tạo được ONLYOFFICE Document Editor.");
        editor.current = new window.DocsAPI.DocEditor(id, { ...session.config, token: session.token, width: "100%", height: "100%", events: {
          onAppReady: () => { setReady(true); settled.current?.(); callbacks.current.onReady?.(); },
          onDocumentReady: () => settled.current?.(),
          onDocumentStateChange: (event: { data: boolean }) => {
            unsent.current = event.data;
            if (event.data) callbacks.current.onChange(); else { sent.current?.(); sent.current = null; }
          },
          onDownloadAs: (event: { data: { url: string } | string }) => {
            pending.current?.(typeof event.data === "string" ? event.data : event.data.url); pending.current = null;
          },
          onError: (event: { data: { errorDescription?: string } }) => callbacks.current.onError(event.data?.errorDescription || "ONLYOFFICE báo lỗi."),
        } });
      } catch (error) {
        if (active) callbacks.current.onError(error instanceof Error ? error.message : "Không mở được trình chỉnh sửa.");
      }
    })();
    return () => { active = false; editor.current?.destroyEditor(); editor.current = null; };
  }, [id, fileName, base64, spreadsheet, readOnly, customerMode]);

  // ONLYOFFICE takes the focus when a document opens, and the browser scrolls to it: a draft refilled while
  // someone types Bên A (or reads elsewhere) jumped to the Word. Until a while after it opens, a scroll made
  // while the focus sits in its frame is undone and the focus goes back where it was; the person's own
  // scrolling elsewhere is followed. Someone already working in the editor is left alone.
  useEffect(() => {
    const box = document.getElementById(id)?.parentElement;
    if (!box) return;
    const focused = () => document.activeElement instanceof HTMLElement && document.activeElement !== document.body ? document.activeElement : null;
    const first = focused();
    if (first && box.contains(first)) return;
    // Where the person is now, not where they were when the document started to open: they may have moved to the next field
    // meanwhile, and sending them back to the one before looked like the page jumping up a field.
    let before = first;
    const onFocusIn = (e: FocusEvent) => { if (e.target instanceof HTMLElement && !box.contains(e.target)) before = e.target; };
    const scrollers = (): (HTMLElement | Window)[] => {
      const list: (HTMLElement | Window)[] = [window];
      for (let el = box.parentElement; el; el = el.parentElement) if (el.scrollHeight > el.clientHeight) list.push(el);
      return list;
    };
    const where = (el: HTMLElement | Window) => el instanceof Window ? [el.scrollX, el.scrollY] : [el.scrollLeft, el.scrollTop];
    let saved = scrollers().map(el => [el, ...where(el)] as const);
    const stolen = () => !!document.activeElement && box.contains(document.activeElement);
    const onScroll = () => {
      if (!stolen()) { saved = scrollers().map(el => [el, ...where(el)] as const); return; }
      for (const [el, x, y] of saved) el.scrollTo(x, y);
      before?.focus({ preventScroll: true });
    };
    const onBlur = () => setTimeout(() => { if (stolen()) onScroll(); }, 0);
    window.addEventListener("scroll", onScroll, true);
    window.addEventListener("blur", onBlur);
    document.addEventListener("focusin", onFocusIn, true);
    const stop = () => { window.removeEventListener("scroll", onScroll, true); window.removeEventListener("blur", onBlur); document.removeEventListener("focusin", onFocusIn, true); };
    // Until 2 s after the editor and its document are ready (each pushes it back), at most 30 s.
    let timer = setTimeout(stop, 30000);
    settled.current = () => { clearTimeout(timer); timer = setTimeout(stop, 2000); };
    return () => { clearTimeout(timer); stop(); settled.current = null; };
  }, [id, fileName, base64]);

  const getEditedFile = useCallback(async (format: "docx" | "xlsx") => {
    const activeEditor = editor.current;
    if (!activeEditor || !ready) throw new Error("ONLYOFFICE chưa sẵn sàng.");
    if (unsent.current) await new Promise<void>((resolve, reject) => {
      const timer = setTimeout(() => { sent.current = null; reject(new Error("ONLYOFFICE chưa đồng bộ xong nội dung vừa sửa.")); }, 15000);
      sent.current = () => { clearTimeout(timer); resolve(); };
    });
    const url = await new Promise<string>((resolve, reject) => {
      const timer = setTimeout(() => { pending.current = null; reject(new Error("ONLYOFFICE chưa trả file đã sửa.")); }, 60000);
      pending.current = value => { clearTimeout(timer); resolve(value); };
      if (editor.current !== activeEditor) {
        clearTimeout(timer);
        pending.current = null;
        reject(new Error("Trình chỉnh sửa đã đóng trước khi tải file."));
        return;
      }
      try {
        activeEditor.downloadAs(format);
      } catch (error) {
        clearTimeout(timer);
        pending.current = null;
        reject(error instanceof Error ? error : new Error("ONLYOFFICE không thể xuất file đã sửa."));
      }
    });
    return (await internalApi<{ base64: string }>("/onlyoffice/download", "POST", { url })).base64;
  }, [ready]);

  useImperativeHandle(ref, () => ({ getDocx: () => getEditedFile("docx"), getXlsx: () => getEditedFile("xlsx") }), [getEditedFile]);
  return <div style={{ height: "100%", minHeight: 480 }}>
    {!ready && <p role="status" style={{ padding: 16 }}>Đang mở tài liệu…</p>}
    <div id={id} style={{ width: "100%", height: "100%" }}/>
  </div>;
});

export default OnlyOfficeEditor;
