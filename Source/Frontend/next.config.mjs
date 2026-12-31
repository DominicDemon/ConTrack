import { readFileSync } from "node:fs";
import path from "node:path";

const branding = JSON.parse(readFileSync(new URL("../Shared/application-branding.json", import.meta.url), "utf8"));
if (typeof branding.name !== "string" || !branding.name.trim() || branding.name !== branding.name.trim() || /[\r\n]/.test(branding.name)) {
  throw new Error("Shared application name must be nonblank, trimmed and single-line.");
}

/** @type {import('next').NextConfig} */
const nextConfig = {
  env: { NEXT_PUBLIC_APP_NAME: branding.name },
  output: "standalone",
  poweredByHeader: false,
  // `next dev` opened from another device on the LAN (e.g. a customer's phone on the office Wi-Fi): list its host in
  // ALLOWED_DEV_ORIGINS (comma-separated, set in .env.development.local), or Next blocks the dev scripts and the page stays dead.
  allowedDevOrigins: (process.env.ALLOWED_DEV_ORIGINS ?? "").split(",").map(h => h.trim()).filter(Boolean),
  // Shared TypeScript sources live beside this app in the monorepo.
  turbopack: { root: path.resolve(process.cwd(), "..") },
  experimental: { proxyClientMaxBodySize: "48mb" },
  distDir: process.env.NEXT_DIST_DIR || ".next",
  async rewrites() {
    const api = process.env.INTERNAL_API_ORIGIN || "http://127.0.0.1:5005";
    const customerApi = process.env.CUSTOMER_API_ORIGIN || api;
    return [{ source: "/api/internal/:path*", destination: `${api}/api/internal/:path*` },
      { source: "/api/customer/:path*", destination: `${customerApi}/api/customer/:path*` },
      { source: "/api/public/:path*", destination: `${api}/api/public/:path*` }];
  },
  // Port 3000 is the customer portal only; internal screens live in SystemAdmin (3001). Static files (with a dot) pass through.
  async redirects() {
    return [{ source: "/", destination: "/portal/contracts", permanent: false },
      { source: "/:path((?!portal(?:/|$)|public/|api/|_next/)[^.]*)", destination: "/portal/contracts", permanent: false }];
  },
  async headers() {
    return [
      // Other sites may not frame these screens, guess file types, or see our addresses (review links carry a token).
      { source: "/:path*", headers: [
        { key: "Content-Security-Policy", value: "frame-ancestors 'self'; base-uri 'self'; object-src 'self' blob:" },
        { key: "X-Frame-Options", value: "SAMEORIGIN" },
        { key: "X-Content-Type-Options", value: "nosniff" },
        { key: "Referrer-Policy", value: "same-origin" },
      ] },
      ...["/verify-recovery-email", "/forgot-password", "/reset-password"].map(source => ({ source, headers: [
      { key: "Referrer-Policy", value: "no-referrer" },
      { key: "Cache-Control", value: "no-store" },
    ] }))];
  },
  images: {
    unoptimized: true,
  },
}

export default nextConfig
