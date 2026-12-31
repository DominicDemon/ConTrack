"use client";
import { useEffect, useState } from "react";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog";
import { internalStyles as ui } from "@/components/internal/internal-theme";

type Entry = { documentId: string; versionId: string; versionNo: string; code: string; name: string; customer: string };

/** The PDF both sides signed, with its download. */
export function SignedPdf({ entry, close }: { entry: Entry; close: () => void }) {
  const [url, setUrl] = useState("");
  const [error, setError] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    let fileUrl = "";
    async function open() {
      try {
        const response = await fetch(
          `/api/internal/signed-contracts/${entry.documentId}/versions/${entry.versionId}/pdf`,
          {
            cache: "no-store",
            signal: controller.signal,
          },
        );
        if (!response.ok) {
          const body = await response.json().catch(() => null);
          throw new Error(body?.message || "Không mở được tệp PDF của phiên bản này.");
        }
        if (!response.headers.get("content-type")?.startsWith("application/pdf"))
          throw new Error("Máy chủ chưa trả về tệp PDF.");
        const blob = await response.blob();
        if (controller.signal.aborted) return;
        fileUrl = URL.createObjectURL(blob);
        setUrl(fileUrl);
      } catch (e) {
        if (!controller.signal.aborted) setError((e as Error).message);
      }
    }
    void open();
    return () => {
      controller.abort();
      if (fileUrl) URL.revokeObjectURL(fileUrl);
    };
  }, [entry]);
  return (
    <Dialog
      open
      onOpenChange={(open) => {
        if (!open) close();
      }}
    >
      <DialogContent className="w-[95vw] sm:max-w-6xl">
        <DialogHeader>
          <DialogTitle>{entry.name}</DialogTitle>
          <DialogDescription>
            {entry.code} · Phiên bản {entry.versionNo} · {entry.customer}
          </DialogDescription>
        </DialogHeader>
        {error ? (
          <p className={ui.error} role="alert">
            {error}
          </p>
        ) : url ? (
          <>
            <iframe title="Bản PDF đã ký của hai bên" src={url} className="h-[65vh] w-full rounded border" />
            <a
              className={ui.primaryButton}
              download={`${entry.code || entry.documentId}-v${entry.versionNo}-da-ky.pdf`}
              href={url}
            >
              Tải PDF
            </a>
          </>
        ) : (
          <p role="status">Đang mở bản đã ký…</p>
        )}
      </DialogContent>
    </Dialog>
  );
}
