import { InternalTheme } from "@/components/internal/internal-theme";
export default function PortalLayout({ children }: { children: React.ReactNode }) {
  return <InternalTheme>{children}</InternalTheme>;
}
