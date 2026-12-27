import Link from "next/link";

export default function CustomerSigningLinkNotice() {
  return <main style={{ maxWidth: 640, margin: "12vh auto", padding: 24 }}>
    <p style={{ color: "var(--primary)", fontSize: 13, fontWeight: 700, letterSpacing: 1 }}>CỔNG KHÁCH HÀNG</p>
    <h1 style={{ margin: "6px 0 10px", fontSize: 27, fontWeight: 650 }}>Vui lòng ký trong Portal</h1>
    <p>Để bảo vệ hợp đồng, khách hàng cần đăng nhập tài khoản Portal, mở hợp đồng đã được công ty ký và xác minh OTP trước khi ký.</p>
    <div style={{ display: "flex", flexWrap: "wrap", gap: 12, marginTop: 24 }}>
      <Link href="/portal/login" style={{ padding: "10px 16px", borderRadius: 8, background: "var(--primary)", color: "var(--primary-foreground)", fontWeight: 600 }}>Đăng nhập Portal</Link>
      <Link href="/portal/contracts" style={{ padding: "10px 16px", borderRadius: 8, border: "1px solid var(--border)", background: "var(--card)", fontWeight: 600 }}>Hợp đồng của tôi</Link>
    </div>
  </main>;
}
