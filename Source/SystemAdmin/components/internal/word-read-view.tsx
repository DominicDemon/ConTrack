"use client";
import { useEffect, useState, type ReactNode } from "react";
import { Maximize2, Minimize2 } from "lucide-react";
import { Button } from "@/components/ui/button";
import { internalApi, type DraftRecord } from "@/services/internal-api";
import OnlyOfficeEditor from "./onlyoffice-editor";
import styles from "./template-workspace.module.css";

/** A saved contract's Word to read, filled as it prints, in the same pane it is written in. children: shown when OnlyOffice cannot open it. */
export default function WordReadView({
  record,
  download,
  children,
}: {
  record: DraftRecord;
  download: ReactNode;
  children: ReactNode;
}) {
  const [file, setFile] = useState<{ id: number; base64: string } | null>(null);
  const [failed, setFailed] = useState("");
  const [full, setFull] = useState(false);
  const id = String(record.id);
  const stored = JSON.stringify(record.content);
  useEffect(() => {
    let active = true;
    // The server prints the stored contract; the content sent is not used for a saved one.
    void internalApi<{ base64: string }>("/contract-drafts/word-preview", "POST", {
      draftId: id,
      content: { ...JSON.parse(stored), templateSnapshot: null },
      pdf: false,
    })
      .then((result) => {
        if (active) {
          setFailed("");
          setFile({ id: Date.now(), base64: result.base64 });
        }
      })
      .catch((e) => {
        if (active) setFailed((e as Error).message);
      });
    return () => {
      active = false;
    };
  }, [id, stored]);
  if (failed)
    return (
      <>
        <p role="status">Không mở được khung Word: {failed} Nội dung hợp đồng hiện dạng rút gọn bên dưới.</p>
        <div className="my-3 flex flex-wrap items-center gap-2">{download}</div>
        {children}
      </>
    );
  if (!file) return <p role="status">Đang đọc nội dung Word…</p>;
  return (
    <section
      className={styles.pane}
      aria-label="Nội dung Word của hợp đồng"
      style={
        full
          ? { position: "fixed", inset: 0, zIndex: 50, height: "100dvh", background: "var(--background)" }
          : { height: "80vh" }
      }
    >
      <div className={styles.toolbar}>
        <Button type="button" variant="outline" aria-pressed={full} onClick={() => setFull((value) => !value)}>
          {full ? (
            <>
              <Minimize2 size={16} />
              Thu nhỏ
            </>
          ) : (
            <>
              <Maximize2 size={16} />
              Toàn màn hình
            </>
          )}
        </Button>
        {download}
        <span className={styles.selection}>Chỉ xem, không sửa được nội dung.</span>
      </div>
      <div className={styles.scroll} style={{ overflow: "hidden", padding: 0, position: "relative" }}>
        <div style={{ position: "absolute", inset: 0 }}>
          <OnlyOfficeEditor
            key={file.id}
            readOnly
            fileName="hop-dong.docx"
            base64={file.base64}
            onChange={() => {}}
            onError={setFailed}
          />
        </div>
      </div>
    </section>
  );
}
