"use client";
import { ThemeToggle } from "@/components/theme-toggle";
import { useEffect, useState } from "react";
import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { FileScan, Files, KeyRound, LifeBuoy, LogOut, UserRound } from "lucide-react";
import { APP_NAME } from "@/lib/application-branding";
import s from "@/components/internal/workspace.module.css";
import { customerApi, type CustomerSession } from "@/services/customer-api";
import { CustomerNotificationBell } from "./customer-notification-bell";

/** Pages that do not load the customer themselves pass loadName.
 * With onLogout the customer came from an emailed link: that session has no contract list or password page. */
export default function PortalHeader({
  name: given,
  loadName = false,
  onLogout,
  mustChangePassword = false,
}: {
  name?: string;
  loadName?: boolean;
  onLogout?: () => void;
  mustChangePassword?: boolean;
}) {
  const router = useRouter();
  const path = usePathname();
  const fullAccess = !onLogout && !mustChangePassword;
  const [loaded, setLoaded] = useState<string>();
  const name = given ?? loaded;
  useEffect(() => {
    if (!loadName || !fullAccess) return;
    let active = true;
    // The page reports a lost session itself; without a name the header just keeps the account icon.
    customerApi<CustomerSession>("/auth/me")
      .then((me) => {
        if (active) setLoaded(me.name);
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, [loadName, fullAccess]);
  const nav = (href: string) => (path.startsWith(href) ? s.navActive : s.navLink);
  async function logout() {
    try {
      await customerApi("/auth/logout", "POST");
    } finally {
      if (onLogout) onLogout();
      else router.replace("/portal/login");
    }
  }
  return (
    <header className={`${s.header} ${s.portalHeader}`}>
      {!fullAccess ? (
        <span className={s.brand} style={{ fontSize: 15 }}>
          <span className={s.brandMark} aria-hidden="true" />
          {APP_NAME}
        </span>
      ) : (
        <>
          <Link href="/portal/contracts" className={s.brand} style={{ fontSize: 15 }}>
            <span className={s.brandMark} aria-hidden="true" />
            {APP_NAME}
          </Link>
          <nav className={s.portalNav} aria-label="Cổng khách hàng">
            <Link
              href="/portal/contracts"
              className={nav("/portal/contracts")}
              aria-current={path.startsWith("/portal/contracts") ? "page" : undefined}
            >
              <Files size={17} />
              Hợp đồng của tôi
            </Link>
            <Link
              href="/portal/support"
              className={nav("/portal/support")}
              aria-current={path.startsWith("/portal/support") ? "page" : undefined}
            >
              <LifeBuoy size={17} />
              Hỗ trợ
            </Link>
            <Link
              href="/portal/scans"
              className={path.startsWith("/portal/scans") || path.startsWith("/portal/vault") ? s.navActive : s.navLink}
              aria-current={path.startsWith("/portal/scans") || path.startsWith("/portal/vault") ? "page" : undefined}
            >
              <FileScan size={17} />
              Tài liệu của tôi
            </Link>
          </nav>
        </>
      )}
      <div style={{ display: "flex", gap: 10, alignItems: "center" }}>
        <ThemeToggle />
        {fullAccess && <CustomerNotificationBell />}
        {!fullAccess ? (
          name && <span className={s.muted}>{name}</span>
        ) : (
          <Link
            href="/portal/profile"
            className={s.muted}
            title="Thông tin tài khoản"
            aria-label="Thông tin tài khoản"
            style={{
              display: "flex",
              alignItems: "center",
              justifyContent: "center",
              gap: 6,
              minWidth: 36,
              minHeight: 36,
            }}
          >
            <UserRound size={18} />
            <span className={s.portalName}>{name}</span>
          </Link>
        )}
        {fullAccess && (
          <Link href="/portal/change-password" className={s.iconButton} title="Đổi mật khẩu" aria-label="Đổi mật khẩu">
            <KeyRound size={18} />
          </Link>
        )}
        <button className={s.iconButton} onClick={logout} title="Đăng xuất" aria-label="Đăng xuất">
          <LogOut size={18} />
        </button>
      </div>
    </header>
  );
}
