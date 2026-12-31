"use client";
import { useEffect, useState } from "react";
import { useRouter } from "next/navigation";
import { internalApi, type TemplateSummary } from "@/services/internal-api";
import { useInternalUser } from "./internal-shell";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import TemplateUpload from "./template-upload";
import s from "./workspace.module.css";

/** One page to make or edit a document template. replaceId: new Word file for that template; parentId: a child template of it. */
export default function TemplateEditor({
  id,
  parentId,
  replaceId,
}: {
  id?: string;
  parentId?: string;
  replaceId?: string;
}) {
  const { canManageTemplates } = useInternalUser();
  const router = useRouter();
  const linkedId = replaceId ?? parentId;
  const [linked, setLinked] = useState<TemplateSummary | null>(null);
  const [error, setError] = useState("");
  useEffect(() => {
    if (!linkedId || !canManageTemplates) return;
    let active = true;
    void internalApi<TemplateSummary[]>("/contract-template-library")
      .then((rows) => {
        if (!active) return;
        const row = rows.find((r) => String(r.id) === linkedId && r.active);
        if (row) setLinked(row);
        else setError("Không tìm thấy mẫu văn bản đang dùng.");
      })
      .catch((e) => {
        if (active) setError((e as Error).message);
      });
    return () => {
      active = false;
    };
  }, [linkedId, canManageTemplates]);

  if (!canManageTemplates)
    return (
      <div className={s.page}>
        <p role="alert" className={ui.error}>
          Bạn không có quyền quản lý mẫu văn bản.
        </p>
      </div>
    );
  if (error)
    return (
      <div className={s.page}>
        <p role="alert" className={ui.error}>
          {error}
        </p>
      </div>
    );
  if (linkedId && !linked) return <div className={s.empty}>Đang chuẩn bị không gian soạn thảo…</div>;
  return (
    <TemplateUpload
      page
      editTemplate={id ? { id, name: "" } : undefined}
      replace={
        replaceId && linked ? { id: linked.id, name: linked.name, documentType: linked.documentType } : undefined
      }
      parent={!replaceId && linked ? { id: linked.id, name: linked.name } : undefined}
      onImported={(t) => {
        if (!id) router.replace(`/workspace/templates/${t.id}`);
      }}
    />
  );
}
