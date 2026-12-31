"use client";
import { useState } from "react";
import { ZoomIn, ZoomOut } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Dialog, DialogContent, DialogHeader, DialogTitle } from "@/components/ui/dialog";

/** One attached picture, enlarged. Closed while `url` is null. */
export default function ImageViewer({ url, onClose }: { url: string | null; onClose: () => void }) {
  const [zoom, setZoom] = useState(1);
  const [seen, setSeen] = useState(url);
  if (seen !== url) {
    setSeen(url);
    setZoom(1);
  }
  return (
    <Dialog
      open={url !== null}
      onOpenChange={(open) => {
        if (!open) onClose();
      }}
    >
      <DialogContent className="max-h-[92vh] sm:max-w-5xl">
        <DialogHeader>
          <DialogTitle>Ảnh đính kèm</DialogTitle>
        </DialogHeader>
        <div className="flex items-center justify-center gap-2">
          <Button
            type="button"
            variant="outline"
            size="icon"
            aria-label="Thu nhỏ"
            disabled={zoom <= 0.5}
            onClick={() => setZoom((z) => z - 0.25)}
          >
            <ZoomOut className="size-4" />
          </Button>
          <span className="min-w-12 text-center text-sm tabular-nums">{Math.round(zoom * 100)}%</span>
          <Button
            type="button"
            variant="outline"
            size="icon"
            aria-label="Phóng to"
            disabled={zoom >= 3}
            onClick={() => setZoom((z) => z + 0.25)}
          >
            <ZoomIn className="size-4" />
          </Button>
        </div>
        <div className="max-h-[70vh] overflow-auto">
          {url && (
            // eslint-disable-next-line @next/next/no-img-element -- images are data URLs
            <img
              src={url}
              alt="Ảnh đính kèm"
              style={{ width: `${zoom * 100}%`, maxWidth: "none" }}
              className={`mx-auto rounded-lg object-contain ${zoom === 1 ? "max-h-[68vh]" : ""}`}
            />
          )}
        </div>
      </DialogContent>
    </Dialog>
  );
}
