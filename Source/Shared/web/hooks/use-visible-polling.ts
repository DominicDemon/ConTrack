"use client";

import { useEffect } from "react";

/**
 * Runs `refresh` every `ms` while the tab is on screen, and at once when the user comes back to it.
 * A tab left in the background asks the server for nothing. `refresh` must be stable (useCallback).
 */
export function useVisiblePolling(refresh: () => void, ms: number, enabled = true) {
  useEffect(() => {
    if (!enabled) return;
    const timer = setInterval(() => {
      if (document.visibilityState === "visible") refresh();
    }, ms);
    const onVisible = () => {
      if (document.visibilityState === "visible") refresh();
    };
    document.addEventListener("visibilitychange", onVisible);
    return () => {
      clearInterval(timer);
      document.removeEventListener("visibilitychange", onVisible);
    };
  }, [refresh, ms, enabled]);
}
