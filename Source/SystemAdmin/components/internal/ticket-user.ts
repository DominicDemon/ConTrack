"use client";
import { isTicketDirector } from "./internal-nav";
import { useInternalUser } from "./internal-shell";

/** The fields main's ticket pages read from the legacy auth store, taken from the internal session (department + position). */
export function useTicketUser() {
  const user = useInternalUser();
  const isDirector = isTicketDirector(user?.permissions ?? []);
  const canAccess =
    isDirector ||
    Boolean(
      user?.permissions.some((permission) => permission === "ticket.handle" || permission === "ticket.manage.all"),
    );

  return {
    username: user?.username ?? "",
    departmentName: user?.department ?? undefined,
    // Department managers hold ticket.manage.all; Ban Giám Đốc (ticket.oversee) has their screens for every department.
    supportRole: isDirector
      ? "DIRECTOR"
      : user?.permissions?.includes("ticket.manage.all")
        ? "DEPARTMENT_HEAD"
        : "STAFF",
    canAccess,
    isDirector,
    permissions: user?.permissions ?? [],
  };
}
