import { readFileSync } from "node:fs";
import path from "node:path";

const branding = JSON.parse(readFileSync(new URL("../Shared/application-branding.json", import.meta.url), "utf8"));
if (
  typeof branding.name !== "string" ||
  !branding.name.trim() ||
  branding.name !== branding.name.trim() ||
  /[\r\n]/.test(branding.name)
) {
  throw new Error("Shared application name must be nonblank, trimmed and single-line.");
}

/** @type {import('next').NextConfig} */
const nextConfig = {
  env: { NEXT_PUBLIC_APP_NAME: branding.name },
  output: "standalone",
  poweredByHeader: false,
  // Shared TypeScript sources live beside this app in the monorepo.
  turbopack: { root: path.resolve(process.cwd(), "..") },
  experimental: {
    // No upgrade reminder during `next dev`/`next build`: its prompt stops the dev server. Upgrade Next.js deliberately instead.
    agentUpgrade: false,
    // Scans go through the /api/internal proxy: up to 20 MB each, and OCR-related calls can take a while.
    proxyClientMaxBodySize: 210 * 1024 * 1024,
    proxyTimeout: 15 * 60 * 1000,
  },
  async rewrites() {
    const api = process.env.INTERNAL_API_ORIGIN || "http://127.0.0.1:5005";
    return [{ source: "/api/internal/:path*", destination: `${api}/api/internal/:path*` }];
  },
  async redirects() {
    return [
      // "Đã ký" was merged into "Theo dõi sau ký"; the query string is kept.
      { source: "/workspace/contracts/signed", destination: "/workspace/contracts/after-signing", permanent: false },
      { source: "/dashboard", destination: "/workspace", permanent: false },
      { source: "/tenants", destination: "/workspace", permanent: false },
      { source: "/audit-logs", destination: "/workspace", permanent: false },
      { source: "/system-health", destination: "/workspace", permanent: false },
      { source: "/profile", destination: "/workspace", permanent: false },
      { source: "/support-tickets", destination: "/workspace/support-tickets", permanent: false },
      { source: "/support-tickets/:id", destination: "/workspace/support-tickets/:id", permanent: false },
    ];
  },
  async headers() {
    return [
      // Other sites may not frame these screens, guess file types, or see our addresses (review links carry a token).
      {
        source: "/:path*",
        headers: [
          { key: "Content-Security-Policy", value: "frame-ancestors 'self'; base-uri 'self'; object-src 'self' blob:" },
          { key: "X-Frame-Options", value: "SAMEORIGIN" },
          { key: "X-Content-Type-Options", value: "nosniff" },
          { key: "Referrer-Policy", value: "same-origin" },
        ],
      },
    ];
  },
  images: {
    unoptimized: true,
  },
};

export default nextConfig;
