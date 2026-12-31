import { execFile, spawn, type ChildProcess } from "node:child_process";
import path from "node:path";
import { promisify } from "node:util";

export const runtime = "nodejs";
const run = promisify(execFile);
const reply = (value: unknown, status = 200) =>
  Response.json(value, { status, headers: { "Cache-Control": "no-store" } });

const exe = path.join(process.cwd(), "tools", "ScanBridge", "bin", "Release", "net10.0-windows", "ScanBridge.exe");
const notBuilt = "Chưa biên dịch ScanBridge trên máy Windows.";
/** The scan now running (one scanner, one scan); on globalThis so a dev reload of this file can still stop it. */
const running = globalThis as typeof globalThis & { contrackScan?: ChildProcess };

/** Each page is passed on as soon as the bridge has it: one JSON line per page, then a line with done or error. */
function scan(args: string[], signal: AbortSignal) {
  const child = spawn(exe, args, { windowsHide: true, stdio: ["pipe", "pipe", "ignore"] });
  running.contrackScan = child;
  child.stdin.on("error", () => {}); // It ended before it could be told to stop.
  const stop = () => {
    child.stdin.end("stop\n");
    setTimeout(() => child.kill(), 20_000).unref();
  };
  const limit = setTimeout(stop, 900_000);
  signal.addEventListener("abort", stop);
  const line = (value: unknown) => new TextEncoder().encode("\n" + JSON.stringify(value) + "\n");
  const body = new ReadableStream<Uint8Array>({
    start(controller) {
      let open = true;
      const finish = (last?: Uint8Array) => {
        clearTimeout(limit);
        signal.removeEventListener("abort", stop);
        if (running.contrackScan === child) running.contrackScan = undefined;
        if (!open) return;
        open = false;
        try {
          if (last) controller.enqueue(last);
          controller.close();
        } catch {
          /* The page was closed. */
        }
      };
      child.stdout.on("data", (chunk: Buffer) => {
        if (open)
          try {
            controller.enqueue(new Uint8Array(chunk));
          } catch {
            open = false;
          }
      });
      child.on("error", (e) =>
        finish(
          line({ error: (e as NodeJS.ErrnoException).code === "ENOENT" ? notBuilt : "Không chạy được ScanBridge." }),
        ),
      );
      child.on("close", (code) =>
        finish(code ? line({ error: "Kết nối máy quét bị ngắt. Kiểm tra máy HP rồi quét tiếp." }) : undefined),
      );
    },
    cancel: stop,
  });
  return new Response(body, {
    headers: { "Content-Type": "application/x-ndjson", "Cache-Control": "no-store, no-transform" },
  });
}

export async function POST(request: Request) {
  // The physical scanner belongs to the Windows workstation running this web server.
  const host = request.headers.get("host") ?? "";
  const origin = request.headers.get("origin");
  if (
    !/^(localhost|127\.0\.0\.1):3001$/.test(host) ||
    origin !== "http://" + host ||
    request.headers.get("content-type") !== "application/json" ||
    request.headers.get("x-contrack-scanner") !== "1"
  ) {
    return reply({ error: "Chỉ dùng máy quét tại web nhân viên trên localhost:3001." }, 403);
  }
  if (process.platform !== "win32" || process.env.CONTRACK_LOCAL_SCAN !== "1")
    return reply({ error: "Máy chủ web chưa bật kết nối WIA trên Windows." }, 503);
  const cookie = request.headers.get("cookie");
  if (!cookie) return reply({ error: "Hãy đăng nhập tài khoản nhân viên." }, 401);
  const api = process.env.INTERNAL_API_ORIGIN || "http://127.0.0.1:5005";
  const access = await fetch(api + "/api/internal/scan-access", {
    headers: { cookie },
    redirect: "error",
    cache: "no-store",
    signal: AbortSignal.timeout(8000),
  }).catch(() => null);
  if (!access || !access.ok)
    return reply(
      { error: "Không xác nhận được phiên đăng nhập. Kiểm tra API và đăng nhập lại." },
      access?.status === 401 ? 401 : 503,
    );
  const user = await access.json();
  if (
    !Array.isArray(user.permissions) ||
    !user.permissions.some((p: string) => p === "contract.scanned.upload" || p === "contract.signed_evidence.upload")
  )
    return reply({ error: "Tài khoản chưa được cấp quyền tải bản scan." }, 403);

  const body = await request.json().catch(() => null);
  if (body?.action === "stop") {
    running.contrackScan?.stdin?.write("stop\n");
    return reply({});
  }
  const args: string[] = [];
  if (body?.action === "list") args.push("list");
  else if (
    (body?.action === "check" || body?.action === "scan") &&
    typeof body.id === "string" &&
    /^[0-9A-F]{64}$/.test(body.id) &&
    ["glass", "adf", "duplex"].includes(body.source) &&
    ["200", "300", "600"].includes(body.dpi) &&
    ["color", "gray", "mono"].includes(body.color)
  ) {
    args.push(
      body.action,
      body.id,
      body.source,
      body.dpi,
      body.color,
      body.source === "duplex" ? "100" : body.source === "adf" ? "50" : "1",
    );
  } else return reply({ error: "Cấu hình quét không hợp lệ." }, 400);

  if (args[0] === "scan") return scan(args, request.signal);
  try {
    const { stdout } = await run(exe, args, {
      windowsHide: true,
      timeout: 20000,
      signal: request.signal,
    });
    const result = JSON.parse(stdout);
    return reply(result, result.error ? 422 : 200);
  } catch (e) {
    const missing = (e as NodeJS.ErrnoException).code === "ENOENT";
    return reply({ error: missing ? notBuilt : "Máy quét không trả lời. Kiểm tra nguồn và mạng rồi thử lại." }, 503);
  }
}
