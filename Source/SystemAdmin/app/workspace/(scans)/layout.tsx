import type { ReactNode } from "react";
import { FileKeyProvider } from "@/components/internal/file-key";
import { ScanAccessProvider } from "@/components/internal/scan-access";
import s from "@/components/internal/workspace.module.css";

/** The paper-scan screens, inside the workspace shell. */
export default function ScansLayout({ children }: { children: ReactNode }) {
  return (
    <ScanAccessProvider>
      <FileKeyProvider>
        <div className={`${s.page} space-y-6`}>{children}</div>
      </FileKeyProvider>
    </ScanAccessProvider>
  );
}
