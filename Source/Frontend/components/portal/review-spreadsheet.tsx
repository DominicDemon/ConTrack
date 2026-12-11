"use client";
import { useEffect, useId, useState } from "react";
import { customerApi } from "@/services/customer-api";

type Session = { documentServerUrl: string; config: object; token: string };
type DocEditor = { destroyEditor(): void };
declare global { interface Window { DocsAPI?: { DocEditor: new (id: string, config: object) => DocEditor } } }
const loaded = new Map<string, Promise<void>>();
function load(server: string) {
  const src = `${server}/web-apps/apps/api/documents/api.js`;
  if (!loaded.has(src)) loaded.set(src, new Promise((resolve, reject) => {
    const script = document.createElement("script"); script.src = src;
    script.onload = () => resolve(); script.onerror = () => { loaded.delete(src); reject(new Error("Không kết nối được ONLYOFFICE.")); };
    document.head.appendChild(script);
  }));
  return loaded.get(src)!;
}

export default function ReviewSpreadsheet({ fileName, base64, onError }: { fileName: string; base64: string; onError: (message: string) => void }) {
  const id = "quotation-sheet-" + useId().replace(/:/g, ""); const [ready, setReady] = useState(false);
  useEffect(() => {
    let active = true; let editor: DocEditor | undefined;
    void (async () => {
      try {
        const session = await customerApi<Session>("/onlyoffice/session", "POST", { fileName, base64, spreadsheet: true, readOnly: true });
        await load(session.documentServerUrl);
        if (!active || !window.DocsAPI) return;
        editor = new window.DocsAPI.DocEditor(id, { ...session.config, token: session.token, width: "100%", height: "100%",
          events: { onAppReady: () => setReady(true), onError: (event: { data?: { errorDescription?: string } }) => onError(event.data?.errorDescription ?? "Không xem được bảng tính.") } });
      } catch (error) { if (active) onError((error as Error).message); }
    })();
    return () => { active = false; editor?.destroyEditor(); };
  }, [id, fileName, base64, onError]);
  return <div style={{ height: "min(78vh, 920px)", minHeight: 480 }} aria-label="Bản Excel chỉ xem">
    {!ready && <p role="status">Đang mở bản Excel…</p>}<div id={id}/>
  </div>;
}
