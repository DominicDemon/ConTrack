"use client";
import type { ReactNode } from "react";
import { MoreHorizontal } from "lucide-react";
import { DropdownMenu, DropdownMenuContent, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { internalStyles as ui } from "@/components/internal/internal-theme";

/** The "⋯" of a table row: every action but the main one, so a row keeps one button. Children are DropdownMenuItem. */
export function RowMenu({
  name,
  disabled,
  title,
  children,
}: {
  name: string;
  disabled?: boolean;
  title?: string;
  children: ReactNode;
}) {
  return (
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <button
          type="button"
          className={ui.secondaryButton}
          disabled={disabled}
          title={title}
          aria-label={`Thao tác khác cho ${name}`}
        >
          <MoreHorizontal size={16} />
        </button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end">{children}</DropdownMenuContent>
    </DropdownMenu>
  );
}
