import { useEffect, type RefObject } from "react";

const MESSAGE = "Bạn có thay đổi chưa lưu. Rời trang và bỏ các thay đổi này?";

/** Asks before a page with unsaved changes is left: links, browser Back/Forward, closing the tab. */
export function useLeaveGuard(dirty: RefObject<boolean>) {
  useEffect(() => {
    const unload = (e: BeforeUnloadEvent) => {
      if (dirty.current) {
        e.preventDefault();
        e.returnValue = "";
      }
    };
    const click = (e: MouseEvent) => {
      const target = (e.target as HTMLElement).closest("a[href],button[data-leave-workspace]");
      if (target && dirty.current && !window.confirm(MESSAGE)) {
        e.preventDefault();
        e.stopPropagation();
      }
    };
    // Navigation API handles browser Back/Forward before a same-document traversal.
    // Full page departures remain covered by beforeunload.
    const navigation = (window as Window & { navigation?: EventTarget }).navigation;
    const traverse = (event: Event) => {
      if (
        (event as Event & { navigationType?: string }).navigationType === "traverse" &&
        event.cancelable &&
        dirty.current &&
        !window.confirm(MESSAGE)
      )
        event.preventDefault();
    };
    navigation?.addEventListener("navigate", traverse);
    window.addEventListener("beforeunload", unload);
    document.addEventListener("click", click, true);
    return () => {
      window.removeEventListener("beforeunload", unload);
      document.removeEventListener("click", click, true);
      navigation?.removeEventListener("navigate", traverse);
    };
  }, [dirty]);
}
