"use client";
import { createContext, useContext, useEffect, useState, useSyncExternalStore, type ReactNode } from "react";
import { ThemeToggle } from "@/components/theme-toggle";
import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { ChevronDown, Menu, LogOut, UserRound } from "lucide-react";
import { CUSTOMER_TICKETS_PATH, isTicketDirector, screensFor, type NavItem } from "./internal-nav";
import { isPaperSigning, signingLinks } from "./contract-tabs";
import { APP_NAME } from "@/lib/application-branding";
import { internalApi, InternalApiError, type InternalUser } from "@/services/internal-api";
import { InternalTheme, internalStyles as ui } from "@/components/internal/internal-theme";
import ChangePassword from "./change-password";
import { AdminNotificationBell } from "./notification-bell";
import s from "./workspace.module.css";
const UserContext = createContext<InternalUser | null>(null);
export const useInternalUser = () => useContext(UserContext)!;

export type SupportTicketTabKey = "assign" | "resolve" | "history";

/** Below this width the menu opens over the page instead of being pinned beside it (same width as workspace.module.css). */
const NARROW = "(max-width: 1360px)";
const watchNarrow = (changed: () => void) => {
  const query = window.matchMedia(NARROW);
  query.addEventListener("change", changed);
  return () => query.removeEventListener("change", changed);
};
/** The person's choice to hide the pinned menu, kept on this computer. */
const MENU_HIDDEN_KEY = "contrack_menu_hidden";

export default function InternalShell({ children }: { children: ReactNode }) {
  const [menuOpen, setMenuOpen] = useState(false);
  const [user, setUser] = useState<InternalUser | null>(null);
  const [error, setError] = useState("");
  const [attempt, retry] = useState(0);
  const [supportMenuOpen, setSupportMenuOpen] = useState(true);
  const [activeTicketTab, setActiveTicketTab] = useState<SupportTicketTabKey>("assign");
  const router = useRouter();
  const path = usePathname();

  const narrow = useSyncExternalStore(
    watchNarrow,
    () => window.matchMedia(NARROW).matches,
    () => false,
  );
  const [menuHidden, setMenuHidden] = useState(false);
  useEffect(() => {
    try {
      setMenuHidden(window.localStorage.getItem(MENU_HIDDEN_KEY) === "1");
    } catch {
      /* the menu stays pinned */
    }
  }, []);
  const menuShown = narrow ? menuOpen : !menuHidden;
  function toggleMenu() {
    if (narrow) {
      setMenuOpen((open) => !open);
      return;
    }
    setMenuHidden(!menuHidden);
    try {
      window.localStorage.setItem(MENU_HIDDEN_KEY, menuHidden ? "0" : "1");
    } catch {
      /* only this visit */
    }
  }
  useEffect(() => {
    setMenuOpen(false);
  }, [path]);
  // On a narrow screen the open menu lies over the page: a click outside it (the menu button toggles itself) or Escape closes it.
  useEffect(() => {
    if (!narrow || !menuOpen) return;
    const outside = (e: PointerEvent) => {
      if (e.target instanceof Element && !e.target.closest('#workspace-sidebar, [aria-controls="workspace-sidebar"]'))
        setMenuOpen(false);
    };
    const escape = (e: KeyboardEvent) => {
      if (e.key === "Escape") setMenuOpen(false);
    };
    document.addEventListener("pointerdown", outside);
    document.addEventListener("keydown", escape);
    return () => {
      document.removeEventListener("pointerdown", outside);
      document.removeEventListener("keydown", escape);
    };
  }, [narrow, menuOpen]);
  const [contractMenuOpen, setContractMenuOpen] = useState(false);
  useEffect(() => {
    setContractMenuOpen(path.startsWith("/workspace/contracts") || isPaperSigning(path));
  }, [path]);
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
    (
      item.href === "/workspace"
        ? path === item.href
        : path.startsWith(item.href) ||
          (item.href === "/workspace/contracts" && isPaperSigning(path)) ||
          (item.href === CUSTOMER_TICKETS_PATH && isSupportPath)
    )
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
      void internalApi<InternalUser>("/auth/me")
        .then((u) => {
          if (u.id === userId) return;
          window.alert(
            `Trình duyệt này vừa đăng nhập tài khoản khác (${u.name}). Trang sẽ tải lại theo tài khoản ${u.name}.`,
          );
          window.location.reload();
        })
        .catch((e) => {
          if (e instanceof InternalApiError && e.status === 401)
            router.replace(`/internal-login?next=${encodeURIComponent(window.location.pathname)}`);
        })
        .finally(() => {
          checking = false;
        });
    };
    window.addEventListener("focus", check);
    document.addEventListener("visibilitychange", check);
    return () => {
      window.removeEventListener("focus", check);
      document.removeEventListener("visibilitychange", check);
    };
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
      router.push(
        currentTicketId ? `${CUSTOMER_TICKETS_PATH}/${currentTicketId}` : `${CUSTOMER_TICKETS_PATH}?tab=${tab}`,
      );
    } else if (currentTicketId) {
      router.push(`/workspace/support-tickets/${currentTicketId}?tab=${tab}`, { scroll: false });
    } else {
      router.push(`/workspace/support-tickets?tab=${tab}`);
    }
  }

  const supportSubItems: Array<{
    key: SupportTicketTabKey;
    label: string;
    managerOnly?: boolean;
  }> = [
    { key: "assign", label: "Phân công xử lý", managerOnly: true },
    {
      key: "resolve",
      label: user?.isManager || ticketDirector ? "Xử lý & Báo khách hàng" : "Báo cáo kết quả xử lý",
    },
    { key: "history", label: "Lịch sử & Thông tin" },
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
          <div className={`${s.shell} ${s.salesShell} ${menuShown ? "" : s.menuHidden}`}>
            <aside
              id="workspace-sidebar"
              inert={!menuShown}
              className={`${s.sidebar} ${s.salesSidebar} ${menuShown ? "" : s.hiddenSidebar}`}
            >
              <Link href="/workspace" className={s.brand} aria-label={`${APP_NAME} – Tổng quan`}>
                <span className={s.brandMark} aria-hidden="true" />
                {APP_NAME}
              </Link>
              <nav>
                {screensFor(user.permissions).map((item) => {
                  const Icon = item.icon;
                  if (item.href === "/workspace/contracts") {
                    const links = signingLinks.filter((link) =>
                      link.permissions.some((p) => user.permissions.includes(p)),
                    );
                    if (links.length)
                      return (
                        <div key={item.href}>
                          <div className={nav(item)}>
                            <Link href={item.href} className={s.contractMenuLabel}>
                              <Icon size={19} />
                              {item.label}
                            </Link>
                            <button
                              type="button"
                              className={s.iconButton}
                              aria-label="Mở hoặc đóng menu Quản lý hợp đồng"
                              aria-expanded={contractMenuOpen}
                              onClick={() => setContractMenuOpen((open) => !open)}
                            >
                              <ChevronDown
                                size={16}
                                style={{ transform: contractMenuOpen ? "rotate(180deg)" : undefined }}
                              />
                            </button>
                          </div>
                          {contractMenuOpen && (
                            <div className={s.contractSubmenu}>
                              {links.map((link) => {
                                const current =
                                  link.href === "/workspace/signed-contracts"
                                    ? isPaperSigning(path)
                                    : path === link.href || path.startsWith(link.href + "/");
                                return (
                                  <Link
                                    key={link.href}
                                    href={link.href}
                                    aria-current={current ? "page" : undefined}
                                    className={current ? s.navActive : s.navLink}
                                  >
                                    {link.label}
                                  </Link>
                                );
                              })}
                            </div>
                          )}
                        </div>
                      );
                  }
                  if (item.href === "/workspace/support-tickets" || item.href === CUSTOMER_TICKETS_PATH) {
                    const visibleSections = supportSubItems.filter(
                      (sub) => !sub.managerOnly || user.isManager || ticketDirector,
                    );
                    return (
                      <div key={item.label}>
                        <div className={nav(item)}>
                          <Link
                            href={item.href}
                            className={s.contractMenuLabel}
                            onClick={() => setSupportMenuOpen(true)}
                          >
                            <Icon size={19} />
                            {item.label}
                          </Link>
                          <button
                            type="button"
                            className={s.iconButton}
                            aria-label={`Mở hoặc đóng menu ${item.label}`}
                            aria-expanded={supportMenuOpen}
                            onClick={() => setSupportMenuOpen((open) => !open)}
                          >
                            <ChevronDown
                              size={16}
                              style={{ transform: supportMenuOpen ? "rotate(180deg)" : undefined }}
                            />
                          </button>
                        </div>

                        {supportMenuOpen && (
                          <div className={s.contractSubmenu}>
                            <Link
                              href={item.href}
                              aria-current={path === item.href ? "page" : undefined}
                              className={path === item.href ? s.navActive : s.navLink}
                            >
                              Danh sách yêu cầu
                            </Link>
                            {visibleSections.map((sub) => {
                              const isSubActive =
                                Boolean(currentTicketId) &&
                                (path.startsWith(CUSTOMER_TICKETS_PATH) ? "history" : activeTicketTab) === sub.key;
                              return (
                                <button
                                  key={sub.key}
                                  type="button"
                                  onClick={() => handleSelectTicketSection(sub.key)}
                                  className={isSubActive ? s.navActive : s.navLink}
                                >
                                  {sub.label}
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
                <strong>{user.name}</strong>
                <span className={s.muted}>
                  {user.isManager ? "Trưởng phòng" : "Nhân viên"}
                  {user.department ? ` · ${user.department}` : ""}
                </span>
              </div>
            </aside>
            <div className={s.main}>
              <header className={s.header}>
                <div className={s.menuBrand}>
                  <button
                    type="button"
                    className={s.iconButton}
                    aria-label={menuShown ? "Ẩn menu" : "Mở menu"}
                    title={menuShown ? "Ẩn menu" : "Mở menu"}
                    aria-expanded={menuShown}
                    aria-controls="workspace-sidebar"
                    onClick={toggleMenu}
                  >
                    <Menu size={20} aria-hidden="true" />
                  </button>
                  {(narrow || menuHidden) && (
                    <Link
                      href="/workspace"
                      className={s.brand}
                      aria-label={`${APP_NAME} – Tổng quan`}
                      onClick={() => setMenuOpen(false)}
                    >
                      <span className={s.brandMark} aria-hidden="true" />
                      {APP_NAME}
                    </Link>
                  )}
                </div>
                <div style={{ display: "flex", gap: 14, alignItems: "center" }}>
                  <ThemeToggle />
                  <AdminNotificationBell tickets={user.permissions.some((p) => p.startsWith("ticket."))} />
                  <Link
                    href="/workspace/profile"
                    className={s.muted}
                    title="Hồ sơ của tôi"
                    aria-label="Hồ sơ của tôi"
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
                    <span className="hidden sm:inline">{user.name}</span>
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
