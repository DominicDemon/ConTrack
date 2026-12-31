/** The paper-signing queue and its contract pages; /search under the same path is "Tìm hợp đồng", its own menu item. */
export const isPaperSigning = (path: string) => /^\/workspace\/signed-contracts(\/(?!search)|$)/.test(path);

export const signingLinks = [
  { href: "/workspace/contracts/company-signing", label: "Chờ công ty ký", permissions: ["contract.approve"] },
  { href: "/workspace/signed-contracts", label: "Bản ký giấy", permissions: ["contract.signed_evidence.view"] },
  {
    href: "/workspace/contracts/after-signing",
    label: "Theo dõi sau ký",
    permissions: ["draft.write", "contract.check", "contract.approve", "legal.manage"],
  },
  {
    href: "/workspace/contracts/signing",
    label: "Theo dõi ký",
    permissions: ["draft.manage.all", "contract.approve", "contract.read", "legal.manage"],
  },
  {
    href: "/workspace/contracts/expiring",
    label: "Gia hạn hợp đồng",
    permissions: [
      "draft.write",
      "contract.check",
      "contract.approve",
      "contract.read",
      "legal.manage",
      "draft.manage.all",
    ],
  },
];
