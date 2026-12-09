"use client";
import { forwardRef, useEffect, useId, useImperativeHandle, useRef, useState } from "react";
import { internalApi } from "@/services/internal-api";

type DocEditor = { destroyEditor(): void; downloadAs(format: string): void };
declare global { interface Window { DocsAPI?: { DocEditor: new (id: string, config: object) => DocEditor } } }
export type OnlyOfficeHandle = { /** The document as currently edited, base64 .docx. */ getDocx(): Promise<string> };

const scripts = new Map<string, Promise<void>>();
function loadScript(server: string) {
  const src = `${server}/web-apps/apps/api/documents/api.js`;
  if (!scripts.has(src)) scripts.set(src, new Promise<void>((resolve, reject) => {
    const tag = document.createElement("script");
    tag.src = src;
    tag.onload = () => resolve();
    tag.onerror = () => { scripts.delete(src); reject(new Error("Không kết nối được OnlyOffice tại " + server + ". Hãy chạy docker-compose.onlyoffice.yml.")); };
    document.head.appendChild(tag);
  }));
  return scripts.get(src)!;
}

/** Word-like editing of a .docx in OnlyOffice. Remount (change key) to open another file. */
const OnlyOfficeEditor = forwardRef<OnlyOfficeHandle, { fileName: string; base64: string; onChange: () => void; onError: (message: string) => void }>(
  function OnlyOfficeEditor({ fileName, base64, onChange, onError }, ref) {
    const id = "onlyoffice-" + useId().replace(/:/g, "");
    const editor = useRef<DocEditor | null>(null);
    const pending = useRef<((url: string) => void) | null>(null);
    // OnlyOffice sends typing to its server in batches and downloadAs builds the file from what the server has:
    // unsent: the latest typing has not reached it yet; sent: called once it has.
    const unsent = useRef(false);
    const sent = useRef<(() => void) | null>(null);
    const [ready, setReady] = useState(false);
    const callbacks = useRef({ onChange, onError });
    callbacks.current = { onChange, onError };

    useEffect(() => {
      let active = true;
      void (async () => {
        try {
          const session = await internalApi<{ documentServerUrl: string; config: object; token: string }>("/onlyoffice/session", "POST", { fileName, base64 });
          await loadScript(session.documentServerUrl);
          if (!active || !window.DocsAPI) return;
          editor.current = new window.DocsAPI.DocEditor(id, { ...session.config, token: session.token, width: "100%", height: "100%", events: {
            onAppReady: () => setReady(true),
            onDocumentStateChange: (e: { data: boolean }) => {
              unsent.current = e.data;
              if (e.data) callbacks.current.onChange(); else { sent.current?.(); sent.current = null; }
            },
            onDownloadAs: (e: { data: { url: string } | string }) => { pending.current?.(typeof e.data === "string" ? e.data : e.data.url); pending.current = null; },
            onError: (e: { data: { errorDescription?: string } }) => callbacks.current.onError(e.data?.errorDescription || "OnlyOffice báo lỗi."),
          } });
        } catch (e) { if (active) callbacks.current.onError((e as Error).message); }
      })();
      return () => { active = false; editor.current?.destroyEditor(); editor.current = null; };
    }, [id, fileName, base64]);

    useImperativeHandle(ref, () => ({
      async getDocx() {
        if (!editor.current || !ready) throw new Error("Trình soạn Word chưa sẵn sàng.");
        if (unsent.current) await new Promise<void>((resolve, reject) => {
          const timer = setTimeout(() => { sent.current = null; reject(new Error("OnlyOffice chưa lưu xong nội dung vừa gõ. Thử lại sau vài giây.")); }, 15000);
          sent.current = () => { clearTimeout(timer); resolve(); };
        });
        const url = await new Promise<string>((resolve, reject) => {
          const timer = setTimeout(() => { pending.current = null; reject(new Error("OnlyOffice không trả file. Thử lại.")); }, 60000);
          pending.current = value => { clearTimeout(timer); resolve(value); };
          editor.current!.downloadAs("docx");
        });
        return (await internalApi<{ base64: string }>("/onlyoffice/download", "POST", { url })).base64;
      },
    }), [ready]);

    return <div style={{ height: "100%", minHeight: 480 }}>
      {!ready && <p role="status" style={{ padding: 16 }}>Đang mở trình soạn Word…</p>}
      <div id={id}/>
    </div>;
  });
export default OnlyOfficeEditor;
