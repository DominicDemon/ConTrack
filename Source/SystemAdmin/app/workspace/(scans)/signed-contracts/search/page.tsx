import type { Metadata } from "next";
import { ScanSearch } from "@/components/signed-scans/scan-search";
import { Card, CardContent } from "@/components/ui/card";
import { APP_NAME } from "@/lib/application-branding";

export const metadata: Metadata = {
  title: `Tìm hợp đồng | ${APP_NAME}`,
};

export default function SignedScanSearchPage() {
  return (
    <>
      <div>
        <h1 className="text-2xl font-bold tracking-tight text-foreground">Tìm hợp đồng</h1>
      </div>
      <Card className="gap-0 border-border bg-card p-0 shadow-sm">
        <CardContent className="p-4">
          <ScanSearch />
        </CardContent>
      </Card>
    </>
  );
}
