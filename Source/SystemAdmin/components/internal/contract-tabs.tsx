export const signingLinks = [
  { href: "/workspace/contracts/company-signing", label: "Chờ công ty ký", permissions: ["contract.approve"] },
  { href: "/workspace/contracts/signed", label: "Đã ký", permissions: ["draft.write", "contract.check", "contract.approve"] },
  { href: "/workspace/contracts/after-signing", label: "Theo dõi sau ký", permissions: ["draft.write", "contract.check", "contract.approve", "legal.manage"] },
  { href: "/workspace/contracts/signing", label: "Theo dõi ký", permissions: ["draft.manage.all", "contract.approve", "contract.read", "legal.manage"] },
  { href: "/workspace/contracts/expiring", label: "Gia hạn hợp đồng", permissions: ["draft.write", "contract.check", "contract.approve", "contract.read", "legal.manage", "draft.manage.all"] },
];
