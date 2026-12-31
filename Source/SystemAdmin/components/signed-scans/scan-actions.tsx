"use client";

import Link from "next/link";
import { useEffect, useId, useRef, useState } from "react";
import { Download, ExternalLink, FileWarning, Loader2, Mail, Send } from "lucide-react";
import { blobErrorMessage, FileKeyCancelled, useFileKey } from "@/components/internal/file-key";
import { Button } from "@/components/ui/button";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/components/ui/dialog";
import { Label } from "@/components/ui/label";
import { Textarea } from "@/components/ui/textarea";
import { toast } from "@/components/ui/sonner";
import { getScanErrorMessage } from "@/services/scans/http";
import { scannedContractsApi } from "@/services/scans/scanned-contracts";
import { signedEvidenceApi, type ScanEmailJob, type ScanSearchMatch } from "@/services/scans/signed-scans";
import { EmailInput, isEmail, MAX_EMAILS } from "./email-input";
import { formatKeywordValue, KEYWORD_TYPE_LABELS } from "./format";
import { Highlight } from "./highlight";
import { MAX_NOTE_LENGTH } from "../../../Shared/note-limits";

/** A search result the actions work on: a paper-signing evidence or a scanned old contract. */
export interface ScanTarget {
  kind: "evidence" | "scan";
  id: string;
  title: string;
  details: { label: string; value: string }[];
  matches: ScanSearchMatch[];
  /** Email addresses printed on the scan: offered as recipients, never added on their own. */
  emails: string[];
  /** The page with everything about it. */
  href: string;
}

/** Each opened result starts its dialog afresh. */
const keyOf = (target: ScanTarget) => `${target.kind}-${target.id}`;

async function fetchFile(target: ScanTarget, key: string | undefined) {
  if (target.kind === "evidence") return (await signedEvidenceApi.downloadFile(target.id, key)).blob;
  return scannedContractsApi.jobFile(target.id, key);
}

const sendEmail = (target: ScanTarget, recipients: string[], note: string, key: string | undefined) => {
  const input = { recipients, note: note.trim() || undefined };
  return target.kind === "evidence"
    ? signedEvidenceApi.emailFile(target.id, input, key)
    : scannedContractsApi.emailJob(target.id, input, key);
};

/**
 * Follows a sending to its end and tells the user, wherever they are by then: the dialog closes as soon as the
 * server has taken the emails, since a large attachment takes most of a minute to go out.
 */
async function reportWhenSent(first: ScanEmailJob, title: string) {
  let job = first;
  try {
    // Up to five minutes: ten 18 MB emails are the slowest allowed sending.
    for (let attempt = 0; !job.done && attempt < 150; attempt += 1) {
      await new Promise((resolve) => setTimeout(resolve, 2000));
      job = await signedEvidenceApi.emailProgress(job.jobId);
    }
  } catch {
    toast.error(`Không theo dõi được việc gửi "${title}". Mở Nhật ký để xem kết quả.`);
    return;
  }
  const sent = job.recipients.filter((recipient) => recipient.status === "Sent");
  const failed = job.recipients.filter((recipient) => recipient.status === "Failed");
  if (!job.done) toast.warning(`"${title}" vẫn đang gửi (${sent.length}/${job.recipients.length} email).`);
  else if (failed.length === 0) toast.success(`Đã gửi "${title}" tới ${sent.length} email.`);
  else {
    toast.error(`"${title}": gửi được ${sent.length}, lỗi ${failed.length} email.`, {
      description: failed.map((recipient) => `${recipient.email}: ${recipient.reason ?? "không gửi được"}`).join("\n"),
      duration: 20000,
    });
  }
}

function Summary({ target, query }: { target: ScanTarget; query: string }) {
  return (
    <div className="space-y-3 text-sm">
      <dl className="grid grid-cols-[7rem_minmax(0,1fr)] gap-x-3 gap-y-1.5">
        {target.details.map((detail) => (
          <div key={detail.label} className="contents">
            <dt className="text-muted-foreground">{detail.label}</dt>
            <dd className="break-words">
              <Highlight text={detail.value} query={query} />
            </dd>
          </div>
        ))}
      </dl>
      {target.matches.length > 0 && (
        <div>
          <p className="mb-1.5 text-muted-foreground">Từ khóa khớp</p>
          <ul className="flex flex-wrap gap-1.5">
            {target.matches.map((match, index) => (
              <li
                key={`${match.type}-${match.value}-${index}`}
                className="rounded border bg-muted/50 px-1.5 py-0.5 tabular-nums"
              >
                <Highlight text={formatKeywordValue(match.type, match.value)} query={query} />
                <span className="ml-1 text-xs text-muted-foreground">
                  {KEYWORD_TYPE_LABELS[match.type].toLowerCase()}
                  {match.page ? `, tr. ${match.page}` : ""}
                </span>
              </li>
            ))}
          </ul>
        </div>
      )}
    </div>
  );
}

// -------------------------------------------------------------------------------------------------------------------
// Review
// -------------------------------------------------------------------------------------------------------------------

/** Shows the file in the search page itself, next to what the search found in it. */
export function ScanReviewDialog({
  target,
  query,
  onClose,
  onEmail,
}: {
  target: ScanTarget | null;
  query: string;
  onClose: () => void;
  onEmail: (target: ScanTarget) => void;
}) {
  return (
    <Dialog open={target !== null} onOpenChange={(open) => !open && onClose()}>
      <DialogContent className="flex h-[90vh] w-[calc(100vw-2rem)] max-w-6xl flex-col gap-3 sm:max-w-6xl">
        {target && (
          <ReviewContent key={keyOf(target)} target={target} query={query} onClose={onClose} onEmail={onEmail} />
        )}
      </DialogContent>
    </Dialog>
  );
}

function ReviewContent({
  target,
  query,
  onClose,
  onEmail,
}: {
  target: ScanTarget;
  query: string;
  onClose: () => void;
  onEmail: (target: ScanTarget) => void;
}) {
  const { withFileKey } = useFileKey();
  const [file, setFile] = useState<{ url: string; type: string } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [retry, setRetry] = useState(0);
  // The latest close handler, without fetching the file again when the parent renders.
  const close = useRef(onClose);
  useEffect(() => {
    close.current = onClose;
  }, [onClose]);

  useEffect(() => {
    let cancelled = false;
    let url: string | null = null;
    // Skip a discarded effect before it can prompt for a key or request a second grant.
    queueMicrotask(() => {
      if (cancelled) return;
      withFileKey((key) => fetchFile(target, key)).then(
        (blob) => {
          if (cancelled) return;
          url = URL.createObjectURL(blob);
          setFile({ url, type: blob.type });
        },
        async (loadError: unknown) => {
          if (cancelled) return;
          if (loadError instanceof FileKeyCancelled) close.current();
          else {
            const message = await blobErrorMessage(loadError, "Không mở được tệp.");
            if (!cancelled) setError(message);
          }
        },
      );
    });
    return () => {
      cancelled = true;
      if (url) URL.revokeObjectURL(url);
    };
  }, [target, withFileKey, retry]);

  const isImage = file?.type.startsWith("image/");
  const isPdf = file?.type === "application/pdf";

  return (
    <>
      <DialogHeader>
        <DialogTitle className="pr-8 [overflow-wrap:anywhere]">
          <Highlight text={target.title} query={query} />
        </DialogTitle>
        <DialogDescription className="sr-only">Xem trước bản scan</DialogDescription>
      </DialogHeader>
      <div className="grid min-h-0 flex-1 gap-4 lg:grid-cols-[18rem_minmax(0,1fr)]">
        <div className="min-h-0 overflow-y-auto">
          <Summary target={target} query={query} />
        </div>
        <div className="flex min-h-[50vh] items-center justify-center overflow-hidden rounded-lg border bg-muted/30">
          {error ? (
            <div className="flex max-w-sm flex-col items-center gap-3 p-6 text-center text-sm">
              <FileWarning className="size-8 text-destructive" aria-hidden="true" />
              <p role="alert">{error}</p>
              <Button
                variant="outline"
                size="sm"
                onClick={() => {
                  setError(null);
                  setRetry((n) => n + 1);
                }}
              >
                Thử lại
              </Button>
            </div>
          ) : !file ? (
            <Loader2 className="size-6 animate-spin text-muted-foreground" aria-label="Đang mở tệp" />
          ) : isPdf ? (
            <iframe src={file.url} title={`Bản scan ${target.title}`} className="size-full" />
          ) : isImage ? (
            // eslint-disable-next-line @next/next/no-img-element -- a local object URL, not an optimisable image
            <img src={file.url} alt={`Bản scan ${target.title}`} className="max-h-full max-w-full object-contain" />
          ) : (
            <p className="p-6 text-center text-sm text-muted-foreground">
              Không xem trước được loại tệp này. Hãy tải về.
            </p>
          )}
        </div>
      </div>
      <DialogFooter className="flex-wrap gap-2 sm:justify-between">
        <Button asChild variant="ghost">
          <Link href={target.href}>
            <ExternalLink aria-hidden="true" />
            Mở trang chi tiết
          </Link>
        </Button>
        <div className="flex flex-wrap gap-2">
          {file && (
            <Button asChild variant="outline">
              <a href={file.url} download>
                <Download aria-hidden="true" />
                Tải về
              </a>
            </Button>
          )}
          <Button disabled={!file} onClick={() => onEmail(target)}>
            <Mail aria-hidden="true" />
            Gửi email
          </Button>
        </div>
      </DialogFooter>
    </>
  );
}

// -------------------------------------------------------------------------------------------------------------------
// Email
// -------------------------------------------------------------------------------------------------------------------

/** Sends the scan as a PDF attachment to several addresses, with an optional note. */
export function ScanEmailDialog({ target, onClose }: { target: ScanTarget | null; onClose: () => void }) {
  const [sending, setSending] = useState(false);
  return (
    <Dialog open={target !== null} onOpenChange={(open) => !open && !sending && onClose()}>
      <DialogContent className="sm:max-w-lg">
        {target && <EmailForm key={keyOf(target)} target={target} onClose={onClose} onSending={setSending} />}
      </DialogContent>
    </Dialog>
  );
}

function EmailForm({
  target,
  onClose,
  onSending,
}: {
  target: ScanTarget;
  onClose: () => void;
  onSending: (sending: boolean) => void;
}) {
  const { withFileKey } = useFileKey();
  const [emails, setEmails] = useState<string[]>([]);
  const [note, setNote] = useState("");
  const [sending, setSending] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const emailsId = useId();
  const noteId = useId();

  const wrong = emails.filter((email) => !isEmail(email));
  const tooMany = emails.length > MAX_EMAILS;
  const suggestions = target.emails.filter(
    (email) => !emails.some((added) => added.toLowerCase() === email.toLowerCase()),
  );

  const busy = (value: boolean) => {
    setSending(value);
    onSending(value);
  };

  const send = async () => {
    if (emails.length === 0) return setProblem("Hãy nhập ít nhất một email.");
    if (wrong.length > 0) return setProblem(`Email không hợp lệ: ${wrong.join(", ")}.`);
    if (tooMany) return setProblem(`Mỗi lần gửi tối đa ${MAX_EMAILS} email.`);
    setProblem(null);
    busy(true);
    try {
      const job = await withFileKey((key) => sendEmail(target, emails, note, key));
      toast.info(
        `Đang gửi "${target.title}" tới ${job.recipients.length} email. Bạn có thể làm việc khác; kết quả sẽ được báo ở đây.`,
      );
      void reportWhenSent(job, target.title);
      busy(false);
      onClose();
      return;
    } catch (sendError) {
      if (!(sendError instanceof FileKeyCancelled)) setProblem(getScanErrorMessage(sendError, "Không gửi được email."));
    }
    busy(false);
  };

  return (
    <>
      <DialogHeader>
        <DialogTitle>Gửi bản scan qua email</DialogTitle>
        <DialogDescription className="[overflow-wrap:anywhere]">
          {target.title}: gửi kèm tệp PDF và thông tin hợp đồng. Mỗi người nhận một email riêng.
        </DialogDescription>
      </DialogHeader>
      <div className="space-y-4">
        <div className="space-y-1.5">
          <div className="flex items-baseline justify-between">
            <Label htmlFor={emailsId}>Gửi tới</Label>
            <span className={tooMany ? "text-xs text-destructive" : "text-xs text-muted-foreground"}>
              {emails.length}/{MAX_EMAILS}
            </span>
          </div>
          <EmailInput
            id={emailsId}
            value={emails}
            onChange={(next) => {
              setEmails(next);
              setProblem(null);
            }}
            disabled={sending}
            invalid={wrong.length > 0 || tooMany}
          />
          <p className="text-xs text-muted-foreground">Nhập nhiều email: nhấn Enter, dấu phẩy hoặc dán cả danh sách.</p>
          {suggestions.length > 0 && (
            <div className="flex flex-wrap items-center gap-1.5 pt-1 text-xs">
              <span className="text-muted-foreground">Email in trên hợp đồng (bấm để thêm):</span>
              {suggestions.map((email) => (
                <button
                  key={email}
                  type="button"
                  disabled={sending}
                  className="rounded-full border border-dashed px-2 py-0.5 hover:bg-accent"
                  onClick={() => setEmails([...emails, email])}
                >
                  + {email}
                </button>
              ))}
            </div>
          )}
        </div>
        <div className="space-y-1.5">
          <Label htmlFor={noteId}>Lời nhắn (không bắt buộc)</Label>
          <Textarea
            id={noteId}
            rows={5}
            maxLength={MAX_NOTE_LENGTH}
            className="max-h-60 overflow-y-auto [overflow-wrap:anywhere]"
            value={note}
            disabled={sending}
            onChange={(event) => setNote(event.target.value)}
            placeholder="Lời nhắn cho người nhận"
          />
          <p className="text-right text-xs text-muted-foreground">
            {note.length}/{MAX_NOTE_LENGTH} ký tự
          </p>
        </div>
        {problem && (
          <p role="alert" className="text-sm text-destructive">
            {problem}
          </p>
        )}
        <p className="text-xs text-muted-foreground">
          Tệp gửi đi không còn được mã hóa. Chỉ gửi cho người được phép xem hợp đồng. Mỗi lần gửi đều được ghi nhật ký;
          thư trả lời sẽ về email của bạn.
        </p>
      </div>
      <DialogFooter>
        <Button variant="outline" disabled={sending} onClick={onClose}>
          Hủy
        </Button>
        <Button disabled={sending || emails.length === 0} onClick={() => void send()}>
          {sending ? <Loader2 className="animate-spin" aria-hidden="true" /> : <Send aria-hidden="true" />}
          Gửi
        </Button>
      </DialogFooter>
    </>
  );
}
