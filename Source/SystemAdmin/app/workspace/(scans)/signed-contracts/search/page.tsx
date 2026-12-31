import type { Metadata } from "next";
import { ScanSearch } from "@/components/signed-scans/scan-search";
import { Card, CardContent } from "@/components/ui/card";
import { APP_NAME } from "@/lib/application-branding";
import s from "@/components/internal/workspace.module.css";

export const metadata: Metadata = {
  title: `Tìm hợp đồng | ${APP_NAME}`,
};

export default function SignedScanSearchPage() {
  return (
    <>
      <div className={s.titleRow}>
        <div>
          <span className={s.eyebrow}>Hợp đồng</span>
          <h1>Tìm hợp đồng</h1>
        </div>
      </div>
      <Card className="gap-0 border-border bg-card p-0 shadow-sm">
        <CardContent className="p-4">
          <ScanSearch />
        </CardContent>
      </Card>
    </>
  );
}
