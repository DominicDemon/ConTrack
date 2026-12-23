import { execFile } from "node:child_process";
import path from "node:path";
import { promisify } from "node:util";

export const runtime = "nodejs";
const run = promisify(execFile);
const reply = (value: unknown, status = 200) =>
  Response.json(value, { status, headers: { "Cache-Control": "no-store" } });

export async function POST(request: Request) {
  // The physical scanner belongs to the Windows workstation running this web server.
  const host = request.headers.get("host") ?? "";
  const origin = request.headers.get("origin");
  if (!/^(localhost|127\.0\.0\.1):3001$/.test(host) || origin !== "http://" + host ||
      request.headers.get("content-type") !== "application/json" ||
      request.headers.get("x-contrack-scanner") !== "1") {
    return reply({ error: "Chỉ dùng máy quét tại web nhân viên trên localhost:3001." }, 403);
  }
  if (process.platform !== "win32" || process.env.CONTRACK_LOCAL_SCAN !== "1")
    return reply({ error: "Máy chủ web chưa bật kết nối WIA trên Windows." }, 503);
  const cookie = request.headers.get("cookie");
  if (!cookie) return reply({ error: "Hãy đăng nhập tài khoản nhân viên." }, 401);
  const api = process.env.INTERNAL_API_ORIGIN || "http://127.0.0.1:5005";
  const access = await fetch(api + "/api/internal/scan-access", {
    headers: { cookie }, redirect: "error", cache: "no-store", signal: AbortSignal.timeout(8000),
  }).catch(() => null);
  if (!access || !access.ok)
    return reply({ error: "Không xác nhận được phiên đăng nhập. Kiểm tra API và đăng nhập lại." }, access?.status === 401 ? 401 : 503);
  const user = await access.json();
  if (!Array.isArray(user.permissions) || !user.permissions.some((p: string) =>
    p === "contract.scanned.upload" || p === "contract.signed_evidence.upload"))
    return reply({ error: "Tài khoản chưa được cấp quyền tải bản scan." }, 403);

  const body = await request.json().catch(() => null);
  const args: string[] = [];
  if (body?.action === "list") args.push("list");
  else if ((body?.action === "check" || body?.action === "scan") &&
    typeof body.id === "string" && /^[0-9A-F]{64}$/.test(body.id) &&
    ["glass", "adf", "duplex"].includes(body.source) && ["200", "300", "600"].includes(body.dpi) &&
    ["color", "gray", "mono"].includes(body.color)) {
    args.push(body.action, body.id, body.source, body.dpi, body.color, body.source === "duplex" ? "100" : body.source === "adf" ? "50" : "1");
  } else return reply({ error: "Cấu hình quét không hợp lệ." }, 400);

  const exe = path.join(process.cwd(), "tools", "ScanBridge", "bin", "Release", "net10.0-windows", "ScanBridge.exe");
  try {
    const { stdout } = await run(exe, args, {
      windowsHide: true, timeout: args[0] === "scan" ? 900000 : 20000, maxBuffer: 52 * 1024 * 1024,
      signal: request.signal,
    });
    const result = JSON.parse(stdout);
    return reply(result, result.error ? 422 : 200);
  } catch (e) {
    const missing = (e as NodeJS.ErrnoException).code === "ENOENT";
    return reply({ error: missing ? "Chưa biên dịch ScanBridge trên máy Windows." :
      "Không nhận được ảnh. Hãy kiểm tra máy HP hoặc giảm số trang rồi thử lại." }, 503);
  }
}
