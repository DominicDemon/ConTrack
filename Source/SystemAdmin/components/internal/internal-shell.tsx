"use client";
import { createContext, useContext, useEffect, useState, type ReactNode } from "react";
import { ThemeToggle } from "@/components/theme-toggle";
import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { CheckCircle2, ChevronDown, Clock, Menu, FileText, ListFilter, LogOut, ShieldCheck, UserPlus, UserRound } from "lucide-react";
import { CUSTOMER_TICKETS_PATH, isTicketDirector, screensFor, type NavItem } from "./internal-nav";
import { isPaperSigning, signingLinks } from "./contract-tabs";
import { APP_NAME } from "@/lib/application-branding";
import { internalApi, InternalApiError, type InternalUser } from "@/services/internal-api";
import { InternalTheme, internalStyles as ui } from "./internal-theme";
import ChangePassword from "./change-password";
import { AdminNotificationBell } from "./notification-bell";
import s from "./workspace.module.css";
const UserContext = createContext<InternalUser | null>(null);
export const useInternalUser = () => useContext(UserContext)!;

export type SupportTicketTabKey = "assign" | "resolve" | "history";

export default function InternalShell({ children }: { children: ReactNode }) {
  const [menuOpen, setMenuOpen] = useState(false);
  const [user, setUser] = useState<InternalUser | null>(null);
  const [error, setError] = useState("");
  const [attempt, retry] = useState(0);
  const [supportMenuOpen, setSupportMenuOpen] = useState(true);
  const [activeTicketTab, setActiveTicketTab] = useState<SupportTicketTabKey>("assign");
  const router = useRouter();
  const path = usePathname();

  const hideSidebar = !menuOpen;
  // On a wide screen the open menu sits beside the page, which narrows to make room; on a narrow one it lies over the page.
  const [wide, setWide] = useState(false);
  useEffect(() => {
    const query = window.matchMedia("(min-width: 851px)");
    const update = () => setWide(query.matches);
    update();
    query.addEventListener("change", update);
    return () => query.removeEventListener("change", update);
  }, []);
  const pushed = menuOpen && wide;
  useEffect(() => { if (!wide) setMenuOpen(false); }, [path]); // eslint-disable-line react-hooks/exhaustive-deps -- only a page change closes it
  // Over the page, a click outside the menu (the menu button toggles itself) or Escape closes it.
  useEffect(() => {
    if (!menuOpen || wide) return;
    const outside = (e: PointerEvent) => {
      if (e.target instanceof Element && !e.target.closest('#workspace-sidebar, [aria-controls="workspace-sidebar"]')) setMenuOpen(false);
    };
    const escape = (e: KeyboardEvent) => { if (e.key === "Escape") setMenuOpen(false); };
    document.addEventListener("pointerdown", outside);
    document.addEventListener("keydown", escape);
    return () => { document.removeEventListener("pointerdown", outside); document.removeEventListener("keydown", escape); };
  }, [menuOpen, wide]);
  const [contractMenuOpen, setContractMenuOpen] = useState(false);
  useEffect(() => { setContractMenuOpen(path.startsWith("/workspace/contracts") || isPaperSigning(path)); }, [path]);
  const isSupportPath = path.startsWith("/workspace/support-tickets") || path.startsWith(CUSTOMER_TICKETS_PATH);
  const ticketDetailMatch = path.match(/^\/workspace\/(?:support|customer)-tickets\/(\d+)/);
  const ticketDirector = isTicketDirector(user?.permissions ?? []);
  const currentTicketId = ticketDetailMatch ? ticketDetailMatch[1] : null;

  useEffect(() => {
    if (isSupportPath) {
      setSupportMenuOpen(true);
    }
  }, [isSupportPath]);

  useEffect(() => {
    const handler = (ev: Event) => {
      const detail = (ev as CustomEvent<{ tab?: SupportTicketTabKey }>).detail;
      if (detail?.tab) {
        setActiveTicketTab(detail.tab);
      }
    };
    window.addEventListener("support-ticket-tab-changed", handler);
    return () => window.removeEventListener("support-ticket-tab-changed", handler);
  }, []);

  const nav = (item: NavItem) =>
    (item.href === "/workspace" ? path === item.href : path.startsWith(item.href) || item.href === "/workspace/contracts" && isPaperSigning(path) || item.href === CUSTOMER_TICKETS_PATH && isSupportPath)
      ? s.navActive
      : s.navLink;

  useEffect(() => {
    void internalApi<InternalUser>("/auth/me")
      .then((u) => {
        setUser(u);
        setActiveTicketTab(u.isManager ? "assign" : "resolve");
      })
      .catch((e) => {
        if (e instanceof InternalApiError && e.status === 401)
          router.replace(`/internal-login?next=${encodeURIComponent(path)}`);
        else setError(e.message);
      });
  }, [router, path, attempt]);

  // One session cookie serves every tab: signing in as someone else in another tab changes who this tab acts as.
  // Coming back to the tab re-checks the account, so nobody sends or approves under a name the header no longer shows.
  const userId = user?.id;
  useEffect(() => {
    if (!userId) return;
    let checking = false;
    const check = () => {
      if (document.visibilityState !== "visible" || checking) return;
      checking = true;
      void internalApi<InternalUser>("/auth/me").then((u) => {
        if (u.id === userId) return;
        window.alert(`Trình duyệt này vừa đăng nhập tài khoản khác (${u.name}). Trang sẽ tải lại theo tài khoản ${u.name}.`);
        window.location.reload();
      }).catch((e) => {
        if (e instanceof InternalApiError && e.status === 401) router.replace(`/internal-login?next=${encodeURIComponent(window.location.pathname)}`);
      }).finally(() => { checking = false; });
    };
    window.addEventListener("focus", check);
    document.addEventListener("visibilitychange", check);
    return () => { window.removeEventListener("focus", check); document.removeEventListener("visibilitychange", check); };
  }, [userId, router]);

  async function logout() {
    try {
      await internalApi("/auth/logout", "POST");
      router.replace("/");
    } catch (e) {
      setError((e as Error).message);
    }
  }

  function handleSelectTicketSection(tab: SupportTicketTabKey) {
    setActiveTicketTab(tab);
    if (typeof window !== "undefined") {
      window.sessionStorage.setItem("contrack_support_ticket_tab", tab);
      window.dispatchEvent(new CustomEvent("support-ticket-select-tab", { detail: { tab } }));
    }
    if (ticketDirector && (tab === "history" || !currentTicketId)) {
      // Ban Giám Đốc: its own list, and the information page in place of the history tab.
      router.push(currentTicketId ? `${CUSTOMER_TICKETS_PATH}/${currentTicketId}` : `${CUSTOMER_TICKETS_PATH}?tab=${tab}`);
    } else if (currentTicketId) {
      router.push(`/workspace/support-tickets/${currentTicketId}?tab=${tab}`, { scroll: false });
    } else {
      router.push(`/workspace/support-tickets?tab=${tab}`);
    }
  }

  const supportSubItems: Array<{
    key: SupportTicketTabKey;
    label: string;
    icon: typeof UserPlus;
    managerOnly?: boolean;
  }> = [
    { key: "assign", label: "Phân công xử lý", icon: UserPlus, managerOnly: true },
    {
      key: "resolve",
      label: user?.isManager || ticketDirector ? "Xử lý & Báo khách hàng" : "Báo cáo kết quả xử lý",
      icon: CheckCircle2,
    },
    { key: "history", label: "Lịch sử & Thông tin", icon: Clock },
  ];

  return (
    <InternalTheme>
      {!user ? (
        <div className={s.empty}>
          {error || "Đang mở không gian làm việc…"}
          {error && (
            <button
              className={ui.secondaryButton}
              onClick={() => {
                setError("");
                retry(attempt + 1);
              }}
            >
              Thử lại
            </button>
          )}
        </div>
      ) : user.mustChangePassword ? (
        <ChangePassword user={user} onChanged={setUser} onLogout={logout} />
      ) : (
        <UserContext.Provider value={user}>
          <div className={`${s.shell} ${s.salesShell} ${pushed ? s.pushedShell : ""}`}>
            <aside id="workspace-sidebar" inert={hideSidebar} className={`${s.sidebar} ${s.salesSidebar} ${hideSidebar ? s.hiddenSidebar : ""}`}>
              <nav>
                {screensFor(user.permissions).map((item) => {
                  const Icon = item.icon;
                  if (item.href === "/workspace/contracts") {
                    const links = signingLinks.filter(link => link.permissions.some(p => user.permissions.includes(p)));
                    if (links.length) return <div key={item.href}>
                      <div className={nav(item)}>
                        <Link href={item.href} className={s.contractMenuLabel}><Icon size={19}/>{item.label}</Link>
                        <button type="button" className={s.iconButton} aria-label="Mở hoặc đóng menu Quản lý hợp đồng" aria-expanded={contractMenuOpen} onClick={() => setContractMenuOpen(open => !open)}>
                          <ChevronDown size={16} style={{ transform: contractMenuOpen ? "rotate(180deg)" : undefined }}/>
                        </button>
                      </div>
                      {contractMenuOpen && <div className={s.contractSubmenu}>{links.map(link => {
                        const current = link.href === "/workspace/signed-contracts" ? isPaperSigning(path) : path === link.href || path.startsWith(link.href + "/");
                        return <Link key={link.href} href={link.href} aria-current={current ? "page" : undefined} className={current ? s.navActive : s.navLink}>{link.label}</Link>;
                      })}</div>}
                    </div>;
                  }
                  if (item.href === "/workspace/support-tickets" || item.href === CUSTOMER_TICKETS_PATH) {

                    const visibleSections = supportSubItems.filter(
                      (sub) => !sub.managerOnly || user.isManager || ticketDirector,
                    );
                    return (
                      <div key={item.label} style={{ display: "grid", gap: 4 }}>
                        <div
                          className={nav(item)}
                          style={{
                            display: "flex",
                            alignItems: "center",
                            justifyContent: "space-between",
                            paddingRight: 8,
                            cursor: "pointer",
                          }}
                        >
                          <Link
                            href={item.href}
                            style={{
                              display: "flex",
                              alignItems: "center",
                              gap: 12,
                              color: "inherit",
                              textDecoration: "none",
                              flex: 1,
                              minWidth: 0,
                            }}
                            onClick={() => setSupportMenuOpen(true)}
                          >
                            <Icon size={19} />
                            <span style={{ overflow: "hidden", textOverflow: "ellipsis" }}>
                              {item.label}
                            </span>
                          </Link>
                          <button
                            type="button"
                            onClick={(e) => {
                              e.preventDefault();
                              e.stopPropagation();
                              setSupportMenuOpen((prev) => !prev);
                            }}
                            title="Mở/Đóng mục lục Hỗ trợ khách hàng"
                            style={{
                              border: 0,
                              background: "transparent",
                              color: "inherit",
                              cursor: "pointer",
                              display: "grid",
                              placeItems: "center",
                              padding: 4,
                              borderRadius: 6,
                            }}
                          >
                            <ChevronDown
                              size={16}
                              style={{
                                transform: supportMenuOpen ? "rotate(180deg)" : "rotate(0deg)",
                                transition: "transform 0.18s ease",
                              }}
                            />
                          </button>
                        </div>

                        {supportMenuOpen && (
                          <div
                            style={{
                              marginLeft: 14,
                              paddingLeft: 10,
                              borderLeft: "2px solid #d5e6e4",
                              display: "grid",
                              gap: 3,
                              marginTop: 2,
                              marginBottom: 4,
                            }}
                          >
                            <Link
                              href={item.href}
                              style={{
                                display: "flex",
                                alignItems: "center",
                                gap: 8,
                                padding: "8px 10px",
                                borderRadius: 7,
                                fontSize: 12.5,
                                fontWeight: path === item.href ? 700 : 500,
                                color:
                                  path === item.href
                                    ? "var(--primary)"
                                    : "var(--muted-foreground)",
                                background:
                                  path === item.href
                                    ? "var(--secondary)"
                                    : "transparent",
                                textDecoration: "none",
                              }}
                            >
                              <ListFilter size={14} />
                              <span>Danh sách phiếu hỗ trợ</span>
                            </Link>

                            {visibleSections.map((sub) => {
                              const SubIcon = sub.icon;
                              const isSubActive =
                                Boolean(currentTicketId) && (path.startsWith(CUSTOMER_TICKETS_PATH) ? "history" : activeTicketTab) === sub.key;
                              return (
                                <button
                                  key={sub.key}
                                  type="button"
                                  onClick={() => handleSelectTicketSection(sub.key)}
                                  style={{
                                    display: "flex",
                                    alignItems: "center",
                                    gap: 8,
                                    width: "100%",
                                    textAlign: "left",
                                    padding: "8px 10px",
                                    borderRadius: 7,
                                    border: isSubActive
                                      ? "1px solid #99f6e4"
                                      : "1px solid transparent",
                                    fontSize: 12.5,
                                    fontWeight: isSubActive ? 700 : 500,
                                    color: isSubActive
                                      ? "#0f766e"
                                      : "var(--muted-foreground)",
                                    background: isSubActive ? "#f0fdfa" : "transparent",
                                    cursor: "pointer",
                                    transition: "all 0.15s ease",
                                  }}
                                >
                                  <SubIcon size={14} style={{ flexShrink: 0 }} />
                                  <span style={{ overflow: "hidden", textOverflow: "ellipsis" }}>
                                    {sub.label}
                                  </span>
                                </button>
                              );
                            })}
                          </div>
                        )}
                      </div>
                    );
                  }
                  return (
                    <Link key={item.label} href={item.href} className={nav(item)}>
                      <Icon size={19} />
                      {item.label}
                    </Link>
                  );
                })}
              </nav>
              <div className={s.account}>
                <ShieldCheck size={22} color="var(--primary)" />
                <strong style={{ fontSize: 13 }}>{user.name}</strong>
                <span className={s.muted}>
                  {user.isManager ? "Trưởng phòng" : "Nhân viên"}
                  {user.department ? ` · ${user.department}` : ""}
                </span>
              </div>
            </aside>
            <div className={s.main}>
              <header className={s.header}>
                <div className={s.menuBrand}>
                  <button type="button" className={s.iconButton} aria-label={menuOpen ? "Đóng menu" : "Mở menu"} aria-expanded={menuOpen} aria-controls="workspace-sidebar" onClick={() => setMenuOpen(open => !open)}><Menu size={20} aria-hidden="true"/></button>
                  <Link href="/workspace" className={s.brand} aria-label={`${APP_NAME} – Tổng quan`} onClick={() => setMenuOpen(false)}>
                    <span className={s.brandMark}><FileText size={20} aria-hidden="true" /></span>
                    {APP_NAME}
                  </Link>
                </div>
                <div style={{ display: "flex", gap: 14, alignItems: "center" }}>
                  <ThemeToggle />
                  <AdminNotificationBell tickets={user.permissions.some((p) => p.startsWith("ticket."))} />
                  <Link href="/workspace/profile" className={s.muted} title="Hồ sơ của tôi" style={{ display: "flex", alignItems: "center", gap: 6 }}>
                    <UserRound size={16} />
                    {user.name}
                  </Link>
                  <button
                    data-leave-workspace
                    className={s.iconButton}
                    onClick={logout}
                    title="Đăng xuất"
                    aria-label="Đăng xuất"
                  >
                    <LogOut size={18} />
                  </button>
                </div>
              </header>
              {error && (
                <div role="alert" className={ui.error}>
                  {error}
                </div>
              )}
              {children}
            </div>
          </div>
        </UserContext.Provider>
      )}
    </InternalTheme>
  );
}
