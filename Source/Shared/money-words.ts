// Amounts in Vietnamese words, shared by the contract editor and the contract renderer.

const DIGITS = ["không", "một", "hai", "ba", "bốn", "năm", "sáu", "bảy", "tám", "chín"];
/** Reads 0–999; `full` keeps "không trăm" and "linh" inside a bigger number (1.005 → một nghìn không trăm linh năm). */
function hundreds(n: number, full: boolean): string {
  const h = Math.floor(n / 100),
    t = Math.floor(n / 10) % 10,
    u = n % 10,
    words: string[] = [];
  if (h || full) words.push(DIGITS[h], "trăm");
  if (t > 1) words.push(DIGITS[t], "mươi");
  else if (t === 1) words.push("mười");
  else if (u && (h || full)) words.push("linh");
  if (u) words.push(t > 1 && u === 1 ? "mốt" : t >= 1 && u === 5 ? "lăm" : t > 1 && u === 4 ? "tư" : DIGITS[u]);
  return words.join(" ");
}
/** An amount in Vietnamese words, as written in contracts: 14.000.000 → "Mười bốn triệu đồng". */
export function vietnameseMoneyWords(amount: number): string {
  let n = Math.floor(Math.abs(amount));
  if (n === 0) return "Không đồng";
  const units = ["", "nghìn", "triệu", "tỷ", "nghìn tỷ", "triệu tỷ"];
  const groups: number[] = [];
  while (n > 0) {
    groups.push(n % 1000);
    n = Math.floor(n / 1000);
  }
  const parts: string[] = [];
  for (let i = groups.length - 1; i >= 0; i--) {
    if (!groups[i]) continue;
    parts.push(hundreds(groups[i], parts.length > 0), units[i] ?? "");
  }
  const text = parts.filter(Boolean).join(" ").replace(/\s+/g, " ").trim();
  return text.charAt(0).toUpperCase() + text.slice(1) + " đồng";
}
