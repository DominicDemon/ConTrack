"use client";

import { ReactNode } from "react";
import Link from "next/link";
import { Card, CardContent } from "@/components/ui/card";
import { Skeleton } from "@/components/ui/skeleton";
import { cn } from "@/lib/utils";

export interface SummaryCardItem {
  title: string;
  value: string | number;
  icon: ReactNode;
  iconWrapperClassName?: string;
  valueClassName?: string;
  /** Opens the list the number counts. */
  href?: string;
}

interface SummaryCardsProps {
  items: SummaryCardItem[];
  isLoading?: boolean;
  count?: number;
}

export function SummaryCardsSkeleton({ count = 3 }: { count?: number }) {
  return (
    <div className="grid grid-cols-2 gap-3 w-full md:flex md:gap-4">
      {Array.from({ length: count }).map((_, index) => (
        <Card key={index} className="bg-card border-border shadow-sm flex-1 min-w-0 py-0">
          <CardContent className="p-3 flex items-center gap-3 md:p-4 md:gap-4">
            <Skeleton className="w-12 h-12 rounded-lg shrink-0" />
            <div className="min-w-0 flex-1 space-y-2">
              <Skeleton className="h-4 w-24" />
              <Skeleton className="h-7 w-16" />
            </div>
          </CardContent>
        </Card>
      ))}
    </div>
  );
}

export function SummaryCards({ items, isLoading, count = 3 }: SummaryCardsProps) {
  if (isLoading) {
    return <SummaryCardsSkeleton count={items?.length || count} />;
  }

  if (!items?.length) return null;

  return (
    <div className="grid grid-cols-2 gap-3 w-full md:flex md:gap-4">
      {items.map((item, index) => {
        const card = (
          <Card
            key={index}
            className={cn(
              "bg-card border-border shadow-sm flex-1 min-w-0 py-0",
              item.href && "h-full transition-colors group-hover:border-primary",
            )}
          >
            <CardContent className="p-3 flex items-center gap-3 md:p-4 md:gap-4">
              <div
                className={cn(
                  "p-2 rounded-lg flex-shrink-0 [&_svg]:size-5 md:p-3 md:[&_svg]:size-6",
                  item.iconWrapperClassName,
                )}
              >
                {item.icon}
              </div>
              <div className="min-w-0 flex-1 break-words">
                <p className="text-[13px] leading-snug text-muted-foreground font-medium md:text-sm md:line-clamp-2">
                  {item.title}
                </p>
                <h3 className={cn("text-2xl font-bold text-foreground truncate", item.valueClassName)}>{item.value}</h3>
              </div>
            </CardContent>
          </Card>
        );
        return item.href ? (
          <Link key={index} href={item.href} className="group min-w-0 flex-1 rounded-xl">
            {card}
          </Link>
        ) : (
          card
        );
      })}
    </div>
  );
}
