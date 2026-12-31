"use client";
import { useCallback, useEffect, useState } from "react";
import type { SortDir, SortState } from "./list-tools";

/** One page of a list, as every paged list of the server answers. */
export type ServerPage<T> = {
  items: T[];
  /** Rows that match, on every page. */
  total: number;
  page: number;
  pageSize: number;
  /** The numbers of the screen's cards and filters. */
  counts: Record<string, number>;
};

/**
 * The list screens whose search, filters, sort and pages run on the server: the same behaviour as useListView, without a
 * limit on how many rows the list can hold. A new search, filter or sort goes back to page 1.
 * `load` must be stable (declared outside the component, or useCallback).
 */
export function useServerList<P extends ServerPage<unknown>>({
  load,
  filters,
  initial,
  enabled = true,
}: {
  load: (query: string) => Promise<P>;
  /** Search text and filters by the name the server knows them; empty ones are left out. */
  filters: Record<string, string>;
  /** Columns by the name the server sorts them by. */
  initial: SortState<string>;
  enabled?: boolean;
}) {
  const [sort, setSort] = useState<SortState<string>>(initial);
  const [data, setData] = useState<P | null>(null);
  const [error, setError] = useState("");
  const [version, setVersion] = useState(0);
  const resetOn = JSON.stringify([filters, sort]);
  const [chosen, setChosen] = useState({ page: 1, on: resetOn });
  const page = chosen.on === resetOn ? chosen.page : 1;
  const query = new URLSearchParams([
    ...Object.entries(filters).filter(([, value]) => value.trim()),
    ["page", String(page)],
    ["sort", sort.key],
    ["desc", String(sort.dir === "desc")],
  ]).toString();
  const wanted = `${version}|${query}`;
  const [settled, setSettled] = useState("");

  useEffect(() => {
    if (!enabled) return;
    let active = true;
    // Typing asks once, after a pause.
    const timer = setTimeout(() => {
      load(query)
        .then((result) => {
          if (!active) return;
          setData(result);
          setError("");
        })
        .catch((e: unknown) => {
          if (active) setError(e instanceof Error ? e.message : "Không tải được danh sách.");
        })
        .finally(() => {
          if (active) setSettled(wanted);
        });
    }, 200);
    return () => {
      active = false;
      clearTimeout(timer);
    };
  }, [enabled, load, query, wanted]);

  const setPage = (next: number) => setChosen({ page: next, on: resetOn });
  /** Same column: flip the direction; another column: start with its natural order. */
  const sortBy = (key: string, firstDir: SortDir = "asc") =>
    setSort((old) => (old.key === key ? { key, dir: old.dir === "asc" ? "desc" : "asc" } : { key, dir: firstDir }));
  /** Asks again for the page on screen, after a change. */
  const refresh = useCallback(() => setVersion((n) => n + 1), []);

  return {
    /** The latest answer; it stays on screen while the next one loads. Null before the first. */
    data,
    total: data?.total ?? 0,
    page: data?.page ?? page,
    pageSize: data?.pageSize ?? 10,
    busy: enabled && settled !== wanted,
    error,
    sort,
    sortBy,
    setPage,
    refresh,
  };
}
