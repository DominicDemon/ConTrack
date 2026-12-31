"use client";
import { forwardRef, useCallback, useEffect, useId, useImperativeHandle, useRef, useState } from "react";
import { internalApi } from "@/services/internal-api";

type DocEditor = { destroyEditor(): void; downloadAs(format: string): void };
declare global {
  interface Window {
    DocsAPI?: { DocEditor: new (id: string, config: object) => DocEditor };
  }
}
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
  const response = await fetch(`/api/customer${path}`, {
    method,
    credentials: "same-origin",
    cache: "no-store",
    headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": customerCsrf },
    body: JSON.stringify(body),
  });
  if (!response.ok) {
    if (response.status === 400) customerCsrf = undefined;
    const result = await response.json().catch(() => null);
    throw new Error(result?.message ?? "Không mở được tài liệu chia sẻ.");
  }
  return response.json() as Promise<T>;
}

function loadScript(server: string) {
  const src = `${server}/web-apps/apps/api/documents/api.js`;
  if (!scripts.has(src))
    scripts.set(
      src,
      new Promise<void>((resolve, reject) => {
        const tag = document.createElement("script");
        tag.src = src;
        tag.onload = () => resolve();
        tag.onerror = () => {
          scripts.delete(src);
          reject(new Error(`Không kết nối được ONLYOFFICE tại ${server}.`));
        };
        document.head.appendChild(tag);
      }),
    );
  return scripts.get(src)!;
}

const OnlyOfficeEditor = forwardRef<
  OnlyOfficeHandle,
  {
    fileName: string;
    base64: string;
    onChange: () => void;
    onError: (message: string) => void;
    onReady?: () => void;
    spreadsheet?: boolean;
    readOnly?: boolean;
    customerMode?: boolean;
    /** Not focusable until clicked: for an editor beside fields someone types in. */
    lockUntilClick?: boolean;
  }
>(function OnlyOfficeEditor(
  {
    fileName,
    base64,
    onChange,
    onError,
    onReady,
    spreadsheet = false,
    readOnly = false,
    customerMode = false,
    lockUntilClick = false,
  },
  ref,
) {
  const id = "onlyoffice-" + useId().replace(/:/g, "");
  const editor = useRef<DocEditor | null>(null);
  const pending = useRef<((url: string) => void) | null>(null);
  const unsent = useRef(false);
  const sent = useRef<(() => void) | null>(null);
  const [ready, setReady] = useState(false);
  const callbacks = useRef({ onChange, onError, onReady });
  callbacks.current = { onChange, onError, onReady };
  /** Ends the focus guard below a moment after the editor is up (it takes the focus then). */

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
        editor.current = new window.DocsAPI.DocEditor(id, {
          ...session.config,
          token: session.token,
          width: "100%",
          height: "100%",
          events: {
            onAppReady: () => {
              setReady(true);
              callbacks.current.onReady?.();
            },
            onDocumentStateChange: (event: { data: boolean }) => {
              unsent.current = event.data;
              if (event.data) callbacks.current.onChange();
              else {
                sent.current?.();
                sent.current = null;
              }
            },
            onDownloadAs: (event: { data: { url: string } | string }) => {
              pending.current?.(typeof event.data === "string" ? event.data : event.data.url);
              pending.current = null;
            },
            onError: (event: { data: { errorDescription?: string } }) =>
              callbacks.current.onError(event.data?.errorDescription || "ONLYOFFICE báo lỗi."),
          },
        });
      } catch (error) {
        if (active)
          callbacks.current.onError(error instanceof Error ? error.message : "Không mở được trình chỉnh sửa.");
      }
    })();
    return () => {
      active = false;
      editor.current?.destroyEditor();
      editor.current = null;
    };
  }, [id, fileName, base64, spreadsheet, readOnly, customerMode]);

  // ONLYOFFICE takes the focus when a document opens and again later on its own, and the browser then scrolls
  // to it: someone typing Bên A was sent down to the Word. Locked (inert), its frame cannot take the focus at
  // all; a click on it unlocks it, and leaving it for anything else on the page locks it again.
  const box = useRef<HTMLDivElement>(null);
  const [unlocked, setUnlocked] = useState(false);
  const locked = lockUntilClick && !unlocked;
  useEffect(() => {
    if (!lockUntilClick || !unlocked) return;
    const inside = (target: EventTarget | null) => target instanceof Node && !!box.current?.contains(target);
    const leave = (e: Event) => {
      if (!inside(e.target)) setUnlocked(false);
    };
    document.addEventListener("focusin", leave, true);
    document.addEventListener("pointerdown", leave, true);
    return () => {
      document.removeEventListener("focusin", leave, true);
      document.removeEventListener("pointerdown", leave, true);
    };
  }, [lockUntilClick, unlocked]);
  function unlock() {
    setUnlocked(true);
    // After the frame is no longer inert.
    setTimeout(() => box.current?.querySelector("iframe")?.focus(), 0);
  }

  const getEditedFile = useCallback(
    async (format: "docx" | "xlsx") => {
      const activeEditor = editor.current;
      if (!activeEditor || !ready) throw new Error("ONLYOFFICE chưa sẵn sàng.");
      if (unsent.current)
        await new Promise<void>((resolve, reject) => {
          const timer = setTimeout(() => {
            sent.current = null;
            reject(new Error("ONLYOFFICE chưa đồng bộ xong nội dung vừa sửa."));
          }, 15000);
          sent.current = () => {
            clearTimeout(timer);
            resolve();
          };
        });
      const url = await new Promise<string>((resolve, reject) => {
        const timer = setTimeout(() => {
          pending.current = null;
          reject(new Error("ONLYOFFICE chưa trả file đã sửa."));
        }, 60000);
        pending.current = (value) => {
          clearTimeout(timer);
          resolve(value);
        };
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
    },
    [ready],
  );

  useImperativeHandle(ref, () => ({ getDocx: () => getEditedFile("docx"), getXlsx: () => getEditedFile("xlsx") }), [
    getEditedFile,
  ]);
  return (
    <div ref={box} style={{ height: "100%", minHeight: 480, position: "relative" }}>
      {!ready && (
        <p role="status" style={{ padding: 16, background: "#fff", color: "#344054" }}>
          Đang mở tài liệu…
        </p>
      )}
      <div inert={locked} style={{ width: "100%", height: "100%" }}>
        <div id={id} style={{ width: "100%", height: "100%" }} />
      </div>
      {locked && ready && (
        <button
          type="button"
          onClick={unlock}
          aria-label="Bấm để soạn trong Word"
          style={{
            position: "absolute",
            inset: 0,
            display: "flex",
            alignItems: "flex-start",
            justifyContent: "center",
            paddingTop: 96,
            background: "rgba(255,255,255,0.35)",
            border: 0,
            cursor: "text",
          }}
        >
          <span
            style={{
              background: "var(--background, #fff)",
              border: "1px solid var(--border, #d4d4d8)",
              borderRadius: 8,
              padding: "8px 14px",
              boxShadow: "0 2px 8px rgba(0,0,0,0.12)",
              fontWeight: 500,
            }}
          >
            Bấm để soạn trong Word
          </span>
        </button>
      )}
    </div>
  );
});

export default OnlyOfficeEditor;
