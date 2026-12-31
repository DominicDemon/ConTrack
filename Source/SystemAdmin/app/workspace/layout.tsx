import InternalShell from "@/components/internal/internal-shell";
export default function WorkspaceLayout({ children }: { children: React.ReactNode }) {
  return <InternalShell>{children}</InternalShell>;
}
