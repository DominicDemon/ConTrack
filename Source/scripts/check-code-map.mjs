// Keeps BAN-DO-CODE.md true to the code.
//   node scripts/check-code-map.mjs           names in the map that no longer exist; screens, APIs and tables the map lacks (exit code 1)
//   node scripts/check-code-map.mjs --write   also rewrites the generated API list at the end of the map
import { execFileSync } from "node:child_process";
import { readFileSync, writeFileSync } from "node:fs";
import { basename, dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const source = join(dirname(fileURLToPath(import.meta.url)), "..");
const mapPath = join(source, "BAN-DO-CODE.md");
const start = "<!-- API: tự sinh, đừng sửa tay -->";
const end = "<!-- hết phần tự sinh -->";
const read = (file) => {
  try {
    return readFileSync(join(source, file), "utf8");
  } catch {
    return ""; // listed by git but deleted on disk
  }
};

// Tracked files plus new ones not added yet, so the check also works before `git add`.
const files = execFileSync("git", ["-c", "core.quotepath=off", "ls-files", "-co", "--exclude-standard"], {
  cwd: source,
  encoding: "utf8",
  maxBuffer: 1 << 26,
})
  .split("\n")
  .filter(Boolean);

// ---------- APIs ----------
const apiFolder = "Backend/ContractManagement.API/Internal/";
// Groups made in one file and handed to another one as a parameter: parameter name -> full prefix.
const handedOver = { editors: ["/onlyoffice"], customerApi: ["/api/customer"] };
const plumbing =
  /^(var|new|await|string|int|long|bool|HttpContext|HttpRequest|CancellationToken|MasterDbContext|IAntiforgery|IMemoryCache|ILogger.*|IHostEnvironment|IConfiguration|IHttpClientFactory|RouteGroupBuilder|WebApplication)$/;

function endpoints() {
  const list = [];
  for (const file of files.filter((f) => f.startsWith(apiFolder) && f.endsWith(".cs"))) {
    const code = read(file)
      .replace(/^\s*\/\/.*$/gm, "")
      .replace(/\s+/g, " ");
    const root = file.endsWith("CustomerPortalEndpoints.cs") ? "/api/customer" : "/api/internal";
    // Groups: var x = api.MapGroup("/p") / Screen(api, "/p", …) / PermissionGroup(api, "/p", …); a ternary gives two prefixes.
    const groups = [];
    for (const m of code.matchAll(
      /var (\w+) = (?:\w+ ?\.MapGroup\( ?(?:\w+ \? "([^"]*)" : )?|(?:Screen|PermissionGroup)\( ?\w+, )"([^"]*)"/g,
    ))
      groups.push({ at: m.index, name: m[1], prefixes: [m[2], m[3]].filter((p) => p !== undefined) });
    const found = [...code.matchAll(/(\w+|\)) ?\.Map(Get|Post|Put|Patch|Delete|SearchablePdf)\( ?"([^"]*)"/g)];
    let receiver = "";
    found.forEach((m, i) => {
      if (m[1] !== ")") receiver = m[1];
      const group = groups.filter((g) => g.name === receiver && g.at < m.index).at(-1);
      const body = code.slice(m.index, found[i + 1]?.index ?? m.index + 1500);
      const types = Object.fromEntries(
        [...body.matchAll(/([\w.]+) (\w+)(?=[,)])/g)].map((x) => [x[2], x[1].split(".").at(-1)]),
      );
      const calls = [...body.matchAll(/\b(\w+) ?\.([A-Z]\w+)\(/g)]
        .filter((x) => types[x[1]] && !plumbing.test(types[x[1]]))
        .map((x) => `${types[x[1]]}.${x[2]}`);
      for (const prefix of group?.prefixes ?? handedOver[receiver] ?? [""]) {
        let path = prefix + m[3];
        if (receiver !== "app" && !path.startsWith("/api/")) path = root + path;
        list.push({
          method: m[2] === "SearchablePdf" ? "POST" : m[2].toUpperCase(),
          path: path.replace(/\{(\w+)[^}]*\}/g, "{$1}"),
          file: basename(file),
          calls: m[2] === "SearchablePdf" ? ["IScanSearchablePdfMaker.MakeAsync"] : [...new Set(calls)],
        });
      }
    });
  }
  return list;
}

function apiSection(list) {
  const lines = [];
  for (const file of [...new Set(list.map((e) => e.file))].sort()) {
    const own = list.filter((e) => e.file === file);
    lines.push("", `### ${file} (${own.length} API)`, "", "| Cách gọi | Địa chỉ | Hàm xử lý |", "|---|---|---|");
    for (const e of own)
      lines.push(
        `| ${e.method} | \`${e.path}\` | ${
          e.calls
            .slice(0, 3)
            .map((c) => `\`${c}\``)
            .join(", ") || "ngay trong file"
        } |`,
      );
  }
  return lines.join("\n") + "\n";
}

// ---------- the map ----------
let map = readFileSync(mapPath, "utf8").replace(/\r\n/g, "\n");
const problems = [];
const apis = endpoints();
const from = map.indexOf(start) + start.length;
const to = map.indexOf(end);
if (to < 0 || from < start.length) throw new Error("BAN-DO-CODE.md lost the marks around its API list.");
const generated = "\n" + apiSection(apis) + "\n";
if (map.slice(from, to) !== generated) {
  if (process.argv.includes("--write")) {
    map = map.slice(0, from) + generated + map.slice(to);
    writeFileSync(mapPath, map);
    console.log("Đã viết lại danh sách API.");
  } else problems.push("Danh sách API đã cũ. Chạy: node scripts/check-code-map.mjs --write");
}

const written = map.slice(0, map.indexOf(start)).replace(/```[\s\S]*?```/g, "");
const names = [...new Set([...written.matchAll(/`([^`\n]+)`/g)].map((m) => m[1]))];
const sources = files
  .filter((f) => /\.(cs|ts|tsx|mjs|dart|json|ps1)$/.test(f) && !/package-lock|check-code-map/.test(f))
  .map(read);
const code = sources.join("\n");
const words = new Set(code.match(/\w+/g));
const shape = (path) =>
  path
    .split("?")[0]
    .replace(/\{[^}]*\}/g, "{}")
    .replace(/^\/api\/(internal|customer)/, "")
    .replace(/\/$/, "");
const apiPaths = new Set(apis.map((e) => shape(e.path)));
const pages = files
  .map((f) => f.match(/^(?:SystemAdmin|Frontend)\/app(\/.*)\/page\.tsx$/)?.[1])
  .filter(Boolean)
  .map((p) => p.replace(/\/\([^)]*\)/g, "").replace(/\[\w+\]/g, "{}"));
const tables = [...new Set([...code.matchAll(/ToTable\(\s*"([A-Z_]+)"/g)].map((m) => m[1]))];

for (const name of names) {
  if (/^\/[\w{/-]/.test(name)) {
    if (/^\/api\/(internal|customer)$/.test(name)) continue; // the two prefixes themselves
    if (!apiPaths.has(shape(name)) && !pages.includes(shape(name))) problems.push(`Không còn địa chỉ: ${name}`);
  } else if (/\.(cs|tsx?|dart|css|sql|ps1|json|mjs|md|csproj|ya?ml)$/.test(name) || name.endsWith("/")) {
    const path = name.replace(/^\.\//, "");
    const exists = path.endsWith("/")
      ? files.some((f) => ("/" + f).includes("/" + path))
      : files.some((f) => ("/" + f).endsWith("/" + path));
    if (!exists) problems.push(`Không còn file/thư mục: ${name}`);
  } else if (/^[A-Za-z_]\w*(\.\w+)*$/.test(name)) {
    const parts = name.split(".");
    // Class.Method: the method must be in a file that declares the class, not just anywhere.
    const home =
      parts.length === 2 ? sources.filter((s) => new RegExp(`\\b(class|interface|record) ${parts[0]}\\b`).test(s)) : [];
    if (
      parts.some((part) => !words.has(part)) ||
      (home.length && !home.some((s) => new RegExp(`\\b${parts[1]}\\b`).test(s)))
    )
      problems.push(`Không còn tên trong code: ${name}`);
  }
}

// `file` (`function`): the function is in that file. A table row: its APIs call the backend function in the last column.
const calledBy = new Map();
for (const e of apis) calledBy.set(shape(e.path), [...(calledBy.get(shape(e.path)) ?? []), ...e.calls]);
for (const line of written.split("\n")) {
  for (const m of line.matchAll(/`([^`\s]+\.(?:tsx?|cs|dart))` \(((?:`\w+`(?:, )?)+)\)/g)) {
    const texts = files.filter((f) => ("/" + f).endsWith("/" + m[1])).map(read);
    for (const name of texts.length ? m[2].match(/\w+/g) : [])
      if (!texts.some((t) => new RegExp(`\\b${name}\\b`).test(t))) problems.push(`${m[1]} không còn: ${name}`);
  }
  if (!line.startsWith("|")) continue;
  const paths = [...line.matchAll(/`(\/[^`]+)`/g)].map((m) => shape(m[1])).filter((p) => calledBy.has(p));
  const calls = paths.flatMap((p) => calledBy.get(p)).map((c) => c.split(".")[1]);
  for (const m of paths.length
    ? line
        .split("|")
        .at(-2)
        .matchAll(/`(?:\w+\.)?(\w+)`/g)
    : [])
    if (!calls.includes(m[1])) problems.push(`${paths.join(", ")} không gọi ${m[1]}`);
}

// What the code has and the map does not mention.
const mentioned = new Set(names.map(shape));
for (const page of new Set(pages)) if (!mentioned.has(page)) problems.push(`Màn hình chưa có trong bản đồ: ${page}`);
for (const table of tables)
  if (!new RegExp(`\\b${table}\\b`).test(written)) problems.push(`Bảng chưa có trong bản đồ: ${table}`);

if (problems.length) {
  console.log(problems.join("\n"));
  console.log(`\n${problems.length} chỗ cần sửa trong BAN-DO-CODE.md.`);
  process.exit(1);
}
console.log(
  `Bản đồ khớp code: ${names.length} tên, ${apis.length} API, ${new Set(pages).size} màn hình, ${tables.length} bảng.`,
);
