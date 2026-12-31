"use client";
import WordDocumentLayout, {
  visibleBlocks,
  type DocumentBlock,
  type TableLayout,
  type WordTextFormat,
} from "./word-document-layout";
import WordClauseForm, { wordCards, wordCustomerValues, type Card } from "./word-clause-form";
import WordPdfViewer from "./word-pdf-viewer";
import OnlyOfficeEditor, { type OnlyOfficeHandle } from "./onlyoffice-editor";
import WordTableEditor, { createTable, type AddedTable } from "./word-table-editor";
import WordContentEditor, { type AddedContent } from "./word-content-editor";
import { useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { readItemsTable, type AddedRow } from "./word-items-table";
import { Dialog, DialogContent, DialogHeader, DialogTitle, DialogDescription } from "@/components/ui/dialog";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { FileInput } from "@/components/ui/custom/file-input";
import Link from "next/link";
import { ArrowLeft, FileText, Files, Maximize2, Minimize2, Save } from "lucide-react";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import { useLeaveGuard } from "./use-leave-guard";
import styles from "./template-workspace.module.css";
import s from "./workspace.module.css";
import {
  contentForServer,
  internalApi,
  loadContractFormat,
  loadDocumentCategories,
  type ContractFormat,
  type DocumentCategory,
  type DraftContent,
  type DraftItem,
  type TemplateDefinition,
} from "@/services/internal-api";
import ContractFormatPanel from "./contract-format-panel";
import { NumberInput } from "./number-input";
import { typeOptions, useDocumentCategories } from "./use-document-categories";

type Block = DocumentBlock;
// Keep pending formats attached to their text when the user edits before or inside a selection.
function withText(block: Block, text: string): Block {
  if (!block.formatting?.length) return { ...block, text };
  let left = 0;
  while (left < Math.min(text.length, block.text.length) && text[left] === block.text[left]) left++;
  let end = block.text.length;
  const delta = text.length - end;
  while (end > left && end + delta > left && block.text[end - 1] === text[end + delta - 1]) end--;
  const formatting = block.formatting
    .map((f) => ({
      ...f,
      start: f.start <= left ? f.start : Math.max(left, f.start >= end ? f.start + delta : left),
      end: f.end <= left ? f.end : f.end >= end ? f.end + delta : end + delta,
    }))
    .filter((f) => f.end > f.start);
  return { ...block, text, formatting };
}
function formattedText(block: Block) {
  const formats = block.formatting ?? [];
  const cuts = [...new Set([0, block.text.length, ...formats.flatMap((f) => [f.start, f.end])])].sort((a, b) => a - b);
  return cuts.slice(1).map((end, i) => {
    const start = cuts[i];
    const applicable = formats.filter((f) => f.start <= start && f.end >= end);
    const bold = applicable.filter((f) => f.bold !== undefined).at(-1)?.bold;
    const size = applicable.filter((f) => f.size !== undefined).at(-1)?.size;
    return (
      <span
        key={start}
        style={{ fontWeight: bold === undefined ? undefined : bold ? 700 : 400, fontSize: size && `${size}pt` }}
      >
        {block.text.slice(start, end)}
      </span>
    );
  });
}
const CONTRACT_VALUES: [string, string][] = [
  ["CONTRACT_NUMBER", "Số hợp đồng"],
  ["VAT", "Tiền VAT"],
  ["TOTAL_AMOUNT", "Tổng sau VAT (bằng số)"],
  ["TOTAL_AMOUNT_WORDS", "Tổng sau VAT (bằng chữ)"],
  ["PAYMENT_METHOD", "Phương thức thanh toán"],
  ["PAYMENT_SCHEDULE", "Lịch thanh toán"],
  ["ITEM_LIST", "Danh sách hạng mục (SL, đơn vị, đơn giá, VAT, thành tiền)"],
  ["SUBTOTAL", "Tạm tính trước VAT"],
  ["CONTRACT_NAME", "Tên hợp đồng"],
  ["EFFECTIVE_DATE", "Ngày hiệu lực"],
  ["EXPIRE_DATE", "Ngày hết hạn"],
  ["EFFECTIVE_DATE_TEXT", "Ngày văn bản bằng chữ (ngày … tháng … năm …)"],
  // A document that follows a signed contract (appendix, handover, acceptance, payment request) prints these from that contract.
  ["PARENT_CONTRACT_NUMBER", "Hợp đồng chính · số"],
  ["PARENT_CONTRACT_NAME", "Hợp đồng chính · tên"],
  ["PARENT_SIGN_DATE", "Hợp đồng chính · ngày ký (dd/MM/yyyy)"],
  ["PARENT_SIGN_DATE_TEXT", "Hợp đồng chính · ngày ký bằng chữ"],
  ["PARENT_TOTAL_AMOUNT", "Hợp đồng chính · giá trị"],
  ["PARENT_TOTAL_AMOUNT_WORDS", "Hợp đồng chính · giá trị bằng chữ"],
  ["PARENT_ITEM_LIST", "Hợp đồng chính · danh sách hạng mục"],
  ["MILESTONE_TITLE", "Đề nghị thanh toán · tên đợt"],
  ["MILESTONE_PERCENT", "Đề nghị thanh toán · tỷ lệ đợt"],
];
// Backend DraftCompletionPolicy.PartyFields.
/** What a draft is saved with: the token of its Word, the items read from it, and the labels of changed values it has no line for. */
export type WordForSave = { token: string; items: DraftItem[] | null; vatPercent: number; unfilled: string[] };
/** The draft values written into the Word (not the schedule, which is only filled when printed). */
const wordValues = (c: DraftContent) =>
  JSON.stringify([
    c.name,
    c.effectiveDate ?? "",
    c.expireDate ?? "",
    c.paymentMethod ?? "",
    Object.entries(c.fields)
      .filter(([key, value]) => key.startsWith("CUSTOMER_") && value?.trim())
      .sort(([a], [b]) => (a < b ? -1 : 1)),
    // A dependent document's values from its contract (PARENT_*, MILESTONE_*): picking the instalment refills the Word too.
    Object.entries(c.parentValues ?? {}).sort(([a], [b]) => (a < b ? -1 : 1)),
  ]);
type Extraction = {
  name: string;
  documentBase64: string;
  blocks: Block[];
  sourceToken: string;
  placeholderCount?: number;
  hasItemsTable?: boolean;
};
/** unfilled: only from office-refill. */
type FilledWord = {
  documentBase64: string;
  sourceToken: string;
  items: DraftItem[] | null;
  vatPercent: number;
  unfilled?: string[];
};
export function wordBlob(base64: string, type: string) {
  return new Blob([Uint8Array.from(atob(base64), (c) => c.charCodeAt(0))], { type });
}
/**
 * parent: the new template is a child (appendix, handover record…) of this contract template.
 * replace: new Word content for this existing template; drafts already made keep their own copy.
 * editTemplate: opens this template's own Word content in the editor (no new file), saved in place.
 * page: shown as a page of its own, like the contract editor,; parent, replace and editTemplate are only used there.
 * Without page, inline or draft: a "Tạo mẫu văn bản" button that opens the editor in a dialog (the contract editor, which must not be left).
 */
export default function TemplateUpload({
  onImported,
  disabled,
  draft,
  locate,
  inline,
  parent,
  replace,
  editTemplate,
  page,
}: {
  page?: boolean;
  inline?: {
    /** The Tải DOCX button, shown in the Word toolbar. */ download?: ReactNode;
    readOnly?: boolean;
    templateId: string;
    renewalId?: string;
    content: DraftContent;
    saved?: DraftContent;
    previewHost?: HTMLElement | null;
    changed: () => void;
    receipt: { current: string | null | undefined };
    /** Set here for the page's save: the Word as it must be stored (WordForSave), or null when the stored Word stays as it is. */
    prepareSave?: { current: (() => Promise<WordForSave | null>) | null };
    saving?: boolean;
    /** The items read from the items table of the Word content (null: the content has no items table). */
    onItems?: (value: { items: DraftItem[]; vatPercent: number } | null) => void;
  };
  locate?: { location: string | null; request: number } | null;
  onImported: (template: TemplateDefinition) => void;
  disabled?: boolean;
  draft?: { id: string };
  parent?: { id: string; name: string };
  replace?: { id: string; name: string; documentType: number };
  editTemplate?: Pick<TemplateDefinition, "id" | "name">;
}) {
  const categories = useDocumentCategories();
  const [updatedCategories, setUpdatedCategories] = useState<DocumentCategory[] | null>(null);
  const [otherCategory, setOtherCategory] = useState(false);
  const [categoryName, setCategoryName] = useState("");
  async function chooseCategory() {
    const name = categoryName.trim();
    if (!name || busy) return;
    setBusy(true);
    setError("");
    const find = (list: DocumentCategory[]) =>
      list.find((c) => c.name.trim().toLocaleLowerCase("vi") === name.toLocaleLowerCase("vi"));
    try {
      let list = await loadDocumentCategories(true);
      let category = find(list);
      if (!category) {
        try {
          category = await internalApi<DocumentCategory>("/document-categories", "POST", {
            name,
            active: true,
            effectiveLabel: "Ngày văn bản",
            effectiveRequired: false,
            expireShown: false,
            itemsLabel: "Nội dung",
          });
        } catch (e) {
          list = await loadDocumentCategories(true);
          category = find(list);
          if (!category) throw e;
        }
      }
      if (!category.active) throw new Error("Loại văn bản đã bị ẩn. Hãy bật lại trong danh mục Loại văn bản.");
      if (parent && category.id === 1) throw new Error("Mẫu con cần loại văn bản khác Hợp đồng.");
      setUpdatedCategories([...list.filter((c) => c.id !== category.id), category]);
      setDocumentType(category.id);
      setOtherCategory(false);
      setCategoryName("");
      invalidate();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  const endpoint = draft
    ? `/contract-drafts/${draft.id}/word`
    : inline
      ? inline.renewalId
        ? `/contract-drafts/from-renewal/${inline.renewalId}/word`
        : `/contract-drafts/from-template/${inline.templateId}/word`
      : editTemplate
        ? `/template-library/${editTemplate.id}`
        : "/contract-templates/word";
  const [previewCurrent, setPreviewCurrent] = useState(false);
  /** The draft's PDF, opened from the Word toolbar once it is up to date. */
  const [previewOpen, setPreviewOpen] = useState(false);
  const [open, setOpen] = useState(!!page);
  // Thiết lập tham số hợp đồng, set while the template is made or edited and saved with it.
  const [format, setFormat] = useState<ContractFormat | null>(null);
  const [fonts, setFonts] = useState<string[]>([]);
  const [formatChanged, setFormatChanged] = useState(false);
  const [formatWord, setFormatWord] = useState(true);
  const formatTemplateId = editTemplate?.id ?? replace?.id;
  useEffect(() => {
    if (inline || !open) return;
    let active = true;
    const load = formatTemplateId
      ? loadContractFormat(formatTemplateId)
      : internalApi<{ format: ContractFormat; fonts: string[] }>("/contract-templates/format-defaults").then((r) => ({
          ...r,
          word: true,
        }));
    void load
      .then((r) => {
        if (active) {
          setFormat(r.format);
          setFonts(r.fonts);
          setFormatWord(r.word);
          setFormatChanged(false);
        }
      })
      .catch(() => undefined);
    return () => {
      active = false;
    };
  }, [inline, open, formatTemplateId]);
  const [stamp, setStamp] = useState("");
  const [editFields, setEditFields] = useState<TemplateDefinition["fields"]>([]);
  const [manual, setManual] = useState(true);
  function closeEditor() {
    setFull(false);
    setOtherCategory(false);
    setCategoryName("");
    setOpen(false);
  }
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [source, setSource] = useState<{ fileName: string; base64: string } | null>(null);
  const [extraction, setExtraction] = useState<Extraction | null>(null);
  const [name, setName] = useState("");
  const [documentType, setDocumentType] = useState(parent ? 0 : 1); // 0: a child template is never a contract, its type is picked by the person
  const [cards, setCards] = useState<Card[]>([]);
  const [blocks, setBlocks] = useState<Block[]>([]);
  const [tables, setTables] = useState<AddedTable[]>([]);
  const [additions, setAdditions] = useState<AddedContent[]>([]);
  const [rowAdds, setRowAdds] = useState<AddedRow[]>([]);
  // Rows and columns removed from the Word tables, and their dragged sizes.
  const [layouts, setLayouts] = useState<TableLayout[]>([]);
  const imageInput = useRef<HTMLInputElement>(null);
  // Templates and contract drafts are written in OnlyOffice; a read-only draft keeps the block view. Without a Document Server
  // nothing is edited: the old block editor could not be saved either (its preview needs OnlyOffice too), so a retry is offered.
  // sourceToken / filledFor / filledWith: a draft's file, the token of the file it was opened from and the draft data it was filled with.
  const [office, setOffice] = useState<{
    id: number;
    fileName: string;
    base64: string;
    sourceToken?: string;
    filledFor?: string;
    filledWith?: DraftContent;
  } | null>(null);
  const [officeFailed, setOfficeFailed] = useState("");
  const officeEditor = useRef<OnlyOfficeHandle>(null);
  /** Typed in OnlyOffice since the text was opened from its source: opening it again would lose that, so the edited file itself is refilled. */
  const wordEdited = useRef(false);
  const useOffice = !officeFailed && (inline ? !inline.readOnly : !draft);
  const draftOffice = !!inline && useOffice;
  const officeDown = !!officeFailed && (inline ? !inline.readOnly : !draft);
  // The draft data the Word text was filled with; when it changes, the text (Bên A…) is stale until filled again.
  // The items come from the Word items table itself, so they are not part of it.
  const draftData = inline
    ? JSON.stringify({
        ...inline.content,
        terms: undefined,
        templateSnapshot: undefined,
        items: undefined,
        vatPercent: undefined,
        totals: undefined,
        missingFields: undefined,
        wordItemsTable: undefined,
      })
    : "";
  const officeContent = () => ({
    ...contentForServer(inline!.content),
    customerId: inline!.content.customerId || "0",
    templateSnapshot: null,
  });
  // Full screen: the Word pane takes the whole dialog. Everything else is hidden or collapsed, never moved, so OnlyOffice's iframe never reloads.
  const [full, setFull] = useState(false);
  const fullScreen = full && useOffice && !!office;
  const [tableRows, setTableRows] = useState(2);
  const [tableColumns, setTableColumns] = useState(3);

  const [preview, setPreview] = useState<{ url: string; token: string } | null>(null);
  /** A template is checked (its print is made) when it is saved; saving again without a change reuses that, so a retry never makes a second template. */
  const checked = useRef<{ input: object; token: string; at: number } | null>(null);
  const [dirty, setDirty] = useState(false);
  const dirtyRef = useRef(false);
  const markDirty = (value: boolean) => {
    setDirty(value);
    dirtyRef.current = !!page && value;
  };
  useLeaveGuard(dirtyRef);
  const [reloads, setReloads] = useState(0);
  const [active, setActive] = useState("");
  const inputs = useRef<Record<string, HTMLTextAreaElement | null>>({});
  const previewUrl = preview?.url;
  useEffect(
    () => () => {
      if (previewUrl) URL.revokeObjectURL(previewUrl);
    },
    [previewUrl],
  );
  const revision = useRef(0);
  const lastContent = useRef(inline?.content);
  // Set while the items read from the Word items table are being written into the draft: that change is not an edit.
  const ownItems = useRef(false);
  useEffect(() => {
    if (lastContent.current !== inline?.content) {
      lastContent.current = inline?.content;
      if (ownItems.current) {
        ownItems.current = false;
        return;
      }
      revision.current++;
      setPreviewCurrent(false);
    }
  }, [inline?.content]);
  useEffect(
    () => () => {
      revision.current++;
    },
    [],
  );
  const [partyWarnings, setPartyWarnings] = useState<string[]>([]);
  const syncedCustomer = useRef<{ extraction: Extraction; values: Map<string, string> } | null>(null);
  useEffect(() => {
    if (!inline || inline.readOnly || !inline.content.customerId || !extraction) return;
    const warnings: string[] = [];
    const values = wordCustomerValues(extraction.blocks, inline.content.fields, inline.content.partyType, warnings);
    setPartyWarnings([...new Set(warnings)]);
    // A new draft takes Bên A from the chosen customer. A saved draft keeps its Word text as stored: only Bên A values
    // that differ from what was saved (customer details refilled after opening it) are written into the Word content.
    const previous =
      syncedCustomer.current?.extraction === extraction
        ? syncedCustomer.current.values
        : draft && inline.saved
          ? wordCustomerValues(extraction.blocks, inline.saved.fields, inline.saved.partyType)
          : null;
    const changed = new Map([...values].filter(([id, value]) => previous?.get(id) !== value));
    syncedCustomer.current = { extraction, values };
    if (!changed.size) return;
    setBlocks((current) =>
      current.map((block) => (changed.has(block.id) ? { ...block, text: changed.get(block.id)! } : block)),
    );
    invalidate();
  }, [inline?.content, inline?.readOnly, draft, extraction]);

  useEffect(() => {
    if (!inline || !extraction) return;
    const number = inline.content.contractNumber || "Chờ cấp số khi lưu nháp";
    const changes = new Map<string, string>();
    for (const block of extraction.blocks.filter((block) => block.bodyUnit != null)) {
      if (/^\s*(căn\s+cứ|điều\s+\d|hôm\s+nay)/iu.test(block.text)) break;
      if (/^\s*Số(?:\s+hợp\s+đồng)?\s*[:：]/iu.test(block.text)) {
        changes.set(block.id, block.text.replace(/^(\s*Số(?:\s+hợp\s+đồng)?\s*[:：]\s*).*$/iu, "$1" + number));
        break;
      }
    }
    setBlocks((current) =>
      current.map((block) => (changes.has(block.id) ? { ...block, text: changes.get(block.id)! } : block)),
    );
  }, [extraction, inline?.content.contractNumber]);

  function invalidate(edit = true) {
    if (inline && edit) {
      revision.current++;
      inline.receipt.current = null;
      inline.changed();
    }
    if (edit) markDirty(true);
    checked.current = null;
    setPreviewCurrent(false);
    setError("");
  }
  /** A blank contract from the server, opened like an uploaded file. */
  async function createBlank() {
    setBusy(true);
    setError("");
    try {
      const blank = await internalApi<{ fileName: string; base64: string }>(
        "/contract-templates/word/blank",
        "POST",
        {},
      );
      const bytes = Uint8Array.from(atob(blank.base64), (c) => c.charCodeAt(0));
      setBusy(false);
      await extract(new File([bytes], blank.fileName));
    } catch (e) {
      setError((e as Error).message);
      setBusy(false);
    }
  }
  async function extract(file?: File) {
    if (!file) return;
    invalidate();
    setPreview(null);
    setSource(null);
    setExtraction(null);
    setMessage("");
    setTables([]);
    setAdditions([]);
    setRowAdds([]);
    setLayouts([]);
    if (!/\.(doc|docx)$/i.test(file.name) || file.size === 0 || file.size > 10 * 1024 * 1024) {
      setError("Chọn Word .doc hoặc .docx có nội dung, tối đa 10 MB.");
      return;
    }
    setBusy(true);
    try {
      const base64 = await new Promise<string>((resolve, reject) => {
        const reader = new FileReader();
        reader.onload = () => resolve(String(reader.result).split(",")[1]);
        reader.onerror = () => reject(new Error("Không đọc được file."));
        reader.readAsDataURL(file);
      });
      const original = { fileName: file.name, base64 };
      const result = await internalApi<Extraction>("/contract-templates/word/extract", "POST", original);
      setSource(original);
      setExtraction(result);
      setName(editTemplate ? name : (replace?.name ?? result.name));
      wordEdited.current = false;
      setOffice({
        id: Date.now(),
        fileName: file.name.replace(/\.docx?$/i, "") + ".docx",
        base64: result.documentBase64,
      });
      setBlocks(result.blocks);
      setActive("");
      const guessed = /ĐNTT|DNTT/i.test(file.name)
        ? 5
        : /BienBan|Biên bản/i.test(file.name)
          ? 3
          : /PLHD|PLHĐ|PhuLuc|Phụ lục/i.test(file.name)
            ? 2
            : 1;
      // Editing or replacing keeps the template's type; a child template keeps the type already picked, or waits for one.
      const type = editTemplate
        ? documentType
        : replace
          ? replace.documentType
          : parent && (documentType || guessed === 1)
            ? documentType
            : guessed;
      setDocumentType(type);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  /**
   * A draft's Word for OnlyOffice: the server fills in the draft's data and rebuilds the items table from its items. Bên A
   * lines written without placeholders get the chosen customer, as the block editor does (a saved draft: only what changed).
   */
  /** In OnlyOffice the items are typed in the Word items table: what the server read from it becomes the draft's items. */
  function takeItems(items: DraftItem[] | null, vatPercent: number) {
    if (!inline?.onItems) return;
    // null: the Word has no items table, which the draft is told too (no item is then required).
    if (!items) {
      inline.onItems(null);
      return;
    }
    ownItems.current =
      JSON.stringify(items) !== JSON.stringify(inline.content.items) || vatPercent !== inline.content.vatPercent;
    inline.onItems({ items, vatPercent });
  }
  /** The draft's Word filled from the file it was opened from, without what was typed in OnlyOffice since. */
  async function fillFromSource(ext: Extraction) {
    if (!inline) throw new Error("Không có bản nháp để điền.");
    const values = wordCustomerValues(ext.blocks, inline.content.fields, inline.content.partyType);
    const saved =
      draft && inline.saved ? wordCustomerValues(ext.blocks, inline.saved.fields, inline.saved.partyType) : null;
    const filled = ext.blocks.map(({ images, ...b }) => {
      void images;
      return values.has(b.id) && saved?.get(b.id) !== values.get(b.id) ? { ...b, text: values.get(b.id)! } : b;
    });
    const document = {
      fileName: "hop-dong.docx",
      base64: ext.documentBase64,
      documentBase64: ext.documentBase64,
      sourceToken: ext.sourceToken,
      name: ext.name,
      documentType: 1,
      blocks: filled,
      fields: [],
      tables: [],
      additions: [],
      sampleValues: {},
      manualContent: true,
    };
    return internalApi<FilledWord>(`${endpoint}/office-open`, "POST", { document, content: officeContent() });
  }
  /** The Word as edited in OnlyOffice, with the draft values changed since it was last filled: nothing typed there is lost. */
  async function fillEdited() {
    if (!office?.filledWith || !officeEditor.current)
      throw new Error("Trình soạn Word chưa sẵn sàng. Thử lại sau giây lát.");
    return internalApi<FilledWord>(`${endpoint}/office-refill`, "POST", {
      documentBase64: await officeEditor.current.getDocx(),
      sourceToken: office.sourceToken,
      content: officeContent(),
      previous: office.filledWith,
    });
  }
  function unfilledLabels(keys: string[] = []) {
    const labels = new Map([
      ...CONTRACT_VALUES,
      ...(inline?.content.templateSnapshot?.fields ?? []).map((f): [string, string] => [f.key, f.label]),
    ]);
    return keys.map((key) => labels.get(key) ?? key);
  }
  async function openDraftOffice(ext: Extraction) {
    if (!inline) return;
    wordEdited.current = false;
    setBusy(true);
    setError("");
    try {
      const result = await fillFromSource(ext);
      takeItems(result.items, result.vatPercent);
      setOffice({
        id: Date.now(),
        fileName: "hop-dong.docx",
        base64: result.documentBase64,
        sourceToken: result.sourceToken,
        filledFor: draftData,
        filledWith: officeContent(),
      });
      // A new draft is saved with the file written here, so it is previewed before saving.
      if (!draft && inline.receipt.current === undefined) inline.receipt.current = null;
    } catch (e) {
      setOfficeFailed((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  function retryOffice() {
    setOfficeFailed("");
    if (office) setOffice({ ...office, id: Date.now() });
    else if (inline && extraction) void openDraftOffice(extraction);
  }
  /** The draft's Word as it stands, the changed values filled in, and its print. The editor itself is not reopened. */
  async function printDraft() {
    if (!office || !officeEditor.current || !extraction)
      throw new Error("Trình soạn Word chưa sẵn sàng. Thử lại sau giây lát.");
    const version = revision.current;
    const filled: Pick<FilledWord, "documentBase64" | "sourceToken" | "unfilled"> = !stale
      ? { documentBase64: await officeEditor.current.getDocx(), sourceToken: office.sourceToken! }
      : wordEdited.current
        ? await fillEdited()
        : await fillFromSource(extraction);
    const result = await internalApi<{
      pdfBase64: string;
      previewToken: string;
      items: DraftItem[] | null;
      vatPercent: number;
    }>(`${endpoint}/office-preview`, "POST", {
      documentBase64: filled.documentBase64,
      sourceToken: filled.sourceToken,
      content: officeContent(),
    });
    if (revision.current !== version) throw new Error("Nội dung vừa được sửa trong lúc xử lý. Bấm lại lần nữa.");
    return { ...result, unfilled: unfilledLabels(filled.unfilled) };
  }
  /** For Lưu nháp: null when the stored Word already says what the draft does. */
  async function prepareSave(): Promise<WordForSave | null> {
    if (!inline || inline.readOnly) return null;
    const untouched = !!draft && inline.receipt.current === undefined;
    if (!office || officeDown) {
      if (untouched && inline.saved && wordValues(inline.content) === wordValues(inline.saved)) return null;
      throw new Error("Trình soạn Word chưa sẵn sàng nên chưa lưu được nội dung Word. Thử lại sau giây lát.");
    }
    if (busy) throw new Error("Văn bản Word đang được xử lý. Thử lại sau giây lát.");
    if (untouched && !stale) return null;
    const { previewToken, items, vatPercent, unfilled } = await printDraft();
    return { token: previewToken, items, vatPercent, unfilled };
  }
  useEffect(() => {
    const target = inline?.prepareSave;
    if (!target) return;
    target.current = prepareSave;
    return () => {
      target.current = null;
    };
  });
  /** The draft's print from the Word as it stands, shown in a dialog. */
  async function refreshFromOffice() {
    if (!inline || !office || !officeEditor.current) return;
    setBusy(true);
    setError("");
    try {
      const result = await printDraft();
      setPreview({
        url: URL.createObjectURL(wordBlob(result.pdfBase64, "application/pdf")),
        token: result.previewToken,
      });
      setPreviewCurrent(true);
      // The token covers these items, so they go into the draft before it is kept.
      takeItems(result.items, result.vatPercent);
      if (inline.receipt.current !== undefined) inline.receipt.current = result.previewToken;
      setPreviewOpen(true);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  /** Saves the template with the Word as it stands in OnlyOffice; the file it was opened from when nothing was typed. */
  async function saveTemplate() {
    if (busy) return;
    if (!extraction || !source) {
      setError("Chọn file Word hoặc tạo văn bản trắng trước khi lưu.");
      return;
    }
    if (!name.trim()) {
      setError("Nhập tên mẫu trước khi lưu.");
      return;
    }
    if (!documentType && !otherCategory) {
      setError("Chọn loại mẫu trước khi lưu.");
      return;
    }
    if (otherCategory) {
      setError("Bấm Dùng loại này để chọn loại văn bản trước khi lưu.");
      return;
    }
    if (!office || !officeEditor.current) {
      setError("Trình soạn Word chưa sẵn sàng. Thử lại sau giây lát.");
      return;
    }
    setBusy(true);
    setError("");
    setMessage("");
    try {
      // The server accepts a check for 2 hours.
      let ready = checked.current && Date.now() - checked.current.at < 3600_000 ? checked.current : null;
      if (!ready) {
        const file = wordEdited.current
          ? { fileName: office.fileName, base64: await officeEditor.current.getDocx() }
          : source;
        const read = wordEdited.current
          ? await internalApi<Extraction>("/contract-templates/word/extract", "POST", file)
          : extraction;
        const input = {
          ...file,
          documentBase64: read.documentBase64,
          sourceToken: read.sourceToken,
          name,
          documentType,
          blocks: read.blocks.map(({ images, ...block }) => {
            void images;
            return block;
          }),
          fields: editFields,
          tables: [],
          additions: [],
          sampleValues: {},
          manualContent: manual,
        };
        const { previewToken } = await internalApi<{ previewToken: string }>(`${endpoint}/preview`, "POST", input);
        ready = checked.current = { input, token: previewToken, at: Date.now() };
      }
      const template = editTemplate
        ? await internalApi<TemplateDefinition>(`/template-library/${editTemplate.id}?stamp=${stamp}`, "PUT", {
            input: ready.input,
            previewToken: ready.token,
          })
        : await internalApi<TemplateDefinition>("/contract-templates/word/activate", "POST", {
            input: ready.input,
            previewToken: ready.token,
            parentTemplateId: parent?.id ?? null,
            replaceTemplateId: replace?.id ?? null,
          });
      if (format && formatChanged)
        await internalApi<ContractFormat>(`/contract-templates/${template.id}/format`, "PUT", format);
      markDirty(false);
      setMessage(`Đã lưu mẫu ${name.trim()}.`);
      if (!page) {
        closeEditor();
        invalidate(false);
      }
      // Opened again from what was stored: the next save needs the template's new stamp.
      else if (editTemplate) setReloads((n) => n + 1);
      onImported(template);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  useEffect(() => {
    if (!editTemplate) return;
    let active = true;
    async function load(id: string) {
      setBusy(true);
      try {
        const {
          extraction: result,
          stamp,
          template,
        } = await internalApi<{
          extraction: Extraction & { coreFields: { key: string }[] };
          stamp: string;
          template: TemplateDefinition;
        }>(`/template-library/${id}/editor`);
        const type = template.documentType ?? 1;
        if (!active) return;
        const original = { fileName: "template.docx", base64: result.documentBase64 };
        const fields = template.fields.filter((f) => !result.coreFields.some((core) => core.key === f.key));
        const manualContent = template.manualWordContent ?? false;
        setStamp(stamp);
        setEditFields(fields);
        setManual(manualContent);
        setSource(original);
        setExtraction(result);
        setBlocks(result.blocks);
        setName(template.name);
        setDocumentType(type);
        setOffice({ id: Date.now(), fileName: "mau-van-ban.docx", base64: result.documentBase64 });
        wordEdited.current = false;
        checked.current = null;
        markDirty(false);
      } catch (e) {
        if (active) setError((e as Error).message);
      } finally {
        if (active) setBusy(false);
      }
    }
    void load(editTemplate.id);
    return () => {
      active = false;
    };
  }, [editTemplate?.id, reloads]);
  async function openEditor() {
    setOpen(true);
    setMessage("");
    if (!draft && !inline) return;
    setBusy(true);
    invalidate(false);
    setPreview(null);
    setTables([]);
    setAdditions([]);
    setRowAdds([]);
    setLayouts([]);
    try {
      const result = inline?.readOnly
        ? await internalApi<Extraction>(`${endpoint}/content`)
        : await internalApi<Extraction>(`${endpoint}/extract`, "POST", {});
      setCards(wordCards(result.blocks));
      setSource({ fileName: "hop-dong.docx", base64: result.documentBase64 });
      setExtraction(result);
      setName(editTemplate ? name : result.name);
      setBlocks(result.blocks);
      setDocumentType(1);
      setActive("");
      if (inline && !inline.readOnly && useOffice) await openDraftOffice(result);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  useEffect(() => {
    if (inline) void openEditor();
  }, [endpoint]);
  const located = useRef<number | null>(null);
  useEffect(() => {
    if (!open || !locate?.location || busy || located.current === locate.request) return;
    const input =
      inputs.current[locate.location] ??
      document.querySelector<HTMLElement>(`[data-word-ids~="${CSS.escape(locate.location)}"]`);
    if (input) {
      input.scrollIntoView({ block: "center" });
      input.focus();
      located.current = locate.request;
    }
  }, [open, busy, blocks, locate]);
  const activeBlock = blocks.find((b) => b.id === active);
  function formatSelection(change: Pick<WordTextFormat, "bold" | "size">) {
    if (!activeBlock) return;
    const input = inputs.current[activeBlock.id];
    if (!input) return;
    const start = input.selectionStart;
    const end = input.selectionEnd;
    if (start === end) {
      setError("Bôi đen phần chữ cần định dạng trước.");
      return;
    }
    setBlocks((current) =>
      current.map((b) =>
        b.id === activeBlock.id ? { ...b, formatting: [...(b.formatting ?? []), { start, end, ...change }] } : b,
      ),
    );
    invalidate();
    input.focus();
    input.setSelectionRange(start, end);
  }
  function setLayout(patch: Pick<Block, "align" | "pageBreak" | "dropImages">) {
    if (!activeBlock) return;
    setBlocks((current) => current.map((b) => (b.id === activeBlock.id ? { ...b, ...patch } : b)));
    invalidate();
  }
  function insertContractValue(key: string) {
    if (!activeBlock || !key) return;
    const input = inputs.current[activeBlock.id];
    const start = input?.selectionStart ?? activeBlock.text.length;
    const end = input?.selectionEnd ?? start;
    const text = activeBlock.text.slice(0, start) + "{{" + key + "}}" + activeBlock.text.slice(end);
    setBlocks((current) => current.map((block) => (block.id === activeBlock.id ? withText(block, text) : block)));
    invalidate();
    input?.focus();
  }
  const headings = blocks.filter((b) => b.heading && b.text.trim());
  /** `at`: the block to insert after (the "+" under a clause); without it, the selected block. */
  function addTable(at?: unknown) {
    const base = typeof at === "string" ? blocks.find((b) => b.id === at) : activeBlock;
    if (!base || !base.location.startsWith("Nội dung")) return;
    // Insert after the whole existing table when an original table cell is selected.
    const anchor = base.tableId == null ? base : blocks.filter((b) => b.tableId === base.tableId).at(-1)!;
    setTables((old) => [...old, { ...createTable(anchor.id, tableRows, tableColumns), order: nextOrder() }]);
    invalidate();
  }
  function nextOrder() {
    return Math.max(0, ...tables.map((t) => t.order ?? 0), ...additions.map((a) => a.order)) + 1;
  }
  /** Where an image chosen from the "+" under a clause goes; null: after the selected block. */
  const imageAnchor = useRef<string | null>(null);
  function anchorId() {
    const base = imageAnchor.current ? blocks.find((b) => b.id === imageAnchor.current) : activeBlock;
    return base?.tableId == null ? base?.id : blocks.filter((b) => b.tableId === base.tableId).at(-1)?.id;
  }
  /** A new line right under `block`, in the same form (indent, numbering, font): "1.2 …" gets "1.3 ", "a) …" gets "b) ". */
  function addLineAfter(block: Block) {
    const text = block.text;
    const number = text.match(/^(\s*)((?:\d+\.)*)(\d+)([.)]?)(\s+)/u);
    const letter = text.match(/^(\s*)([a-zA-Z])([.)])(\s+)/u);
    const bullet = text.match(/^(\s*)([-–•+*])(\s+)/u);
    const start = number
      ? number[1] + number[2] + (Number(number[3]) + 1) + number[4] + " "
      : letter
        ? letter[1] + String.fromCharCode(letter[2].charCodeAt(0) + 1) + letter[3] + " "
        : bullet
          ? bullet[1] + bullet[2] + " "
          : "";
    setAdditions((old) => [
      ...old,
      {
        id: crypto.randomUUID(),
        afterBlockId: block.id,
        kind: "paragraph",
        title: "",
        text: start,
        widthCm: 12,
        align: "center",
        order: nextOrder(),
      },
    ]);
    invalidate();
  }
  /** A list of the clause titles, placed after the selected block (Mục lục). */
  function addContents() {
    const afterBlockId = anchorId();
    if (!afterBlockId) return;
    const titles = blocks
      .filter((b) => b.tableId == null && /^\s*(điều|chương|phụ\s+lục|mục)\s+[\dIVXLC]+/iu.test(b.text))
      .map((b) => b.text.trim());
    setAdditions((old) => [
      ...old,
      {
        id: crypto.randomUUID(),
        afterBlockId,
        kind: "clause",
        title: "MỤC LỤC",
        text: titles.join("\n"),
        widthCm: 12,
        align: "center",
        order: nextOrder(),
      },
    ]);
    invalidate();
  }
  function addContent(kind: Exclude<AddedContent["kind"], "image">) {
    const afterBlockId = anchorId();
    if (!afterBlockId) return;
    setAdditions((old) => [
      ...old,
      {
        id: crypto.randomUUID(),
        afterBlockId,
        kind,
        title: kind === "definition" ? "Định nghĩa" : kind === "appendix" ? "Phụ lục" : "",
        text: "",
        widthCm: 12,
        align: "center",
        order: nextOrder(),
      },
    ]);
    invalidate();
  }
  async function addImage(file?: File) {
    const afterBlockId = anchorId();
    if (!file || !afterBlockId) return;
    if (!["image/png", "image/jpeg"].includes(file.type) || file.size > 5 * 1024 * 1024 || !file.size) {
      setError("Chọn ảnh PNG/JPEG, tối đa 5 MB.");
      return;
    }
    if (
      additions.reduce((size, item) => size + (item.imageBase64?.length ?? 0) * 0.75, 0) + file.size >
      10 * 1024 * 1024
    ) {
      setError("Tổng ảnh chèn thêm tối đa 10 MB.");
      return;
    }
    setBusy(true);
    setError("");
    try {
      const base64 = await new Promise<string>((resolve, reject) => {
        const reader = new FileReader();
        reader.onload = () => resolve(String(reader.result).split(",")[1]);
        reader.onerror = () => reject(new Error("Không đọc được ảnh."));
        reader.readAsDataURL(file);
      });
      setAdditions((old) => [
        ...old,
        {
          id: crypto.randomUUID(),
          afterBlockId,
          kind: "image",
          title: "",
          text: "",
          imageBase64: base64,
          imageMime: file.type,
          widthCm: 12,
          align: "center",
          order: nextOrder(),
        },
      ]);
      invalidate();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
      imageAnchor.current = null;
      if (imageInput.current) imageInput.current.value = "";
    }
  }
  const canInsert = !busy && !!activeBlock?.location.startsWith("Nội dung") && additions.length < 50;
  // The items table of the contract works like the old items box: its amount, VAT and total cells follow the items.
  const itemsTable = useMemo(() => {
    if (!inline || !extraction || draftOffice) return null;
    const kept = new Set(cards.flatMap((c) => c.ids));
    // Rows and columns removed are not part of it (deleting the VAT row leaves no VAT row to fill).
    return readItemsTable(
      visibleBlocks(
        blocks.filter((b) => kept.has(b.id)),
        layouts,
      ),
      rowAdds,
      inline.content.vatPercent,
      layouts,
    );
  }, [inline?.content.vatPercent, extraction, cards, blocks, rowAdds, layouts, draftOffice]);
  useEffect(() => {
    if (!inline || inline.readOnly || !itemsTable) return;
    const blocksChange = blocks.some((b) => itemsTable.cellText.has(b.id) && b.text !== itemsTable.cellText.get(b.id));
    const rowsChange = rowAdds.some(
      (r) =>
        itemsTable.addedRowText.has(r.id) &&
        JSON.stringify(r.cells) !== JSON.stringify(itemsTable.addedRowText.get(r.id)),
    );
    if (blocksChange)
      setBlocks((current) =>
        current.map((b) => (itemsTable.cellText.has(b.id) ? { ...b, text: itemsTable.cellText.get(b.id)! } : b)),
      );
    if (rowsChange)
      setRowAdds((current) =>
        current.map((r) =>
          itemsTable.addedRowText.has(r.id) ? { ...r, cells: itemsTable.addedRowText.get(r.id)! } : r,
        ),
      );
    if (blocksChange || rowsChange) invalidate();
  }, [itemsTable]);
  const itemsKey = itemsTable ? JSON.stringify([itemsTable.items, itemsTable.vatPercent]) : extraction ? "none" : "";
  useEffect(() => {
    if (!inline?.onItems || !itemsKey) return;
    inline.onItems(itemsTable ? { items: itemsTable.items, vatPercent: itemsTable.vatPercent } : null);
  }, [itemsKey]);
  const wordTableRows = {
    added: rowAdds,
    // "+" under the total row of the items table adds the row with the total in words, under the amount.
    add: (anchor: string, cells: number) => {
      setRowAdds((old) => [
        ...old,
        {
          id: crypto.randomUUID(),
          afterBlockId: anchor,
          cells: Array.from({ length: cells }, () => ""),
          order: Math.max(0, ...old.map((r) => r.order)) + 1,
          ...(anchor === itemsTable?.wordsAnchor ? { words: true } : {}),
        },
      ]);
      invalidate();
    },
    change: (id: string, cells: string[]) => {
      setRowAdds((old) => old.map((r) => (r.id === id ? { ...r, cells } : r)));
      invalidate();
    },
    remove: (id: string) => {
      setRowAdds((old) => old.filter((r) => r.id !== id));
      invalidate();
    },
  };
  // The items table shows its total in words too: a row goes under its total row once (it can be removed).
  const wordsAdded = useRef(false);
  useEffect(() => {
    const anchor = itemsTable?.wordsAnchor;
    if (!inline || inline.readOnly || !anchor || wordsAdded.current) return;
    wordsAdded.current = true;
    const source = blocks.find((b) => b.id === anchor);
    const cells = new Set(
      blocks.filter((b) => b.tableId === source?.tableId && b.row === source?.row).map((b) => b.cell),
    ).size;
    if (cells) wordTableRows.add(anchor, cells);
  }, [itemsTable?.wordsAnchor]);
  const tableLayouts = {
    get: (tableId: number) => layouts.find((l) => l.tableId === tableId),
    set: (layout: TableLayout) => {
      setLayouts((old) => [...old.filter((l) => l.tableId !== layout.tableId), layout]);
      invalidate();
    },
  };
  function insertedAfter(block: Block) {
    return [
      ...tables
        .filter((t) => t.afterBlockId === block.id)
        .map((t) => ({ order: t.order ?? 0, id: t.id, table: t, content: null })),
      ...additions
        .filter((a) => a.afterBlockId === block.id)
        .map((a) => ({ order: a.order, id: a.id, table: null, content: a })),
    ]
      .sort((a, b) => a.order - b.order)
      .map((item) => (
        <div key={item.id} className={styles.added}>
          {item.table ? (
            <WordTableEditor
              table={item.table}
              disabled={busy}
              onChange={(value) => {
                setTables((old) => old.map((t) => (t.id === value.id ? value : t)));
                invalidate();
              }}
              onDelete={() => {
                setTables((old) => old.filter((t) => t.id !== item.id));
                invalidate();
              }}
            />
          ) : (
            <WordContentEditor
              value={item.content!}
              disabled={busy}
              onChange={(value) => {
                setAdditions((old) => old.map((a) => (a.id === value.id ? value : a)));
                invalidate();
              }}
              onDelete={() => {
                setAdditions((old) => old.filter((a) => a.id !== item.id));
                invalidate();
              }}
            />
          )}
        </div>
      ));
  }
  /** Formatting and insert tools of the template editor, kept with the contract settings above the two panes. */
  const tools = extraction && (
    <div className="grid gap-3">
      <span className={styles.selection}>Bôi đen chữ để chỉnh độ đậm và cỡ chữ. Chọn một đoạn để chèn nội dung.</span>
      <div className={styles.formatBar} role="group" aria-label="Định dạng chữ đã chọn">
        <Button
          type="button"
          variant="outline"
          disabled={busy || !activeBlock}
          onMouseDown={(e) => e.preventDefault()}
          onClick={() => formatSelection({ bold: true })}
        >
          <strong>In đậm</strong>
        </Button>
        <Button
          type="button"
          variant="outline"
          disabled={busy || !activeBlock}
          onMouseDown={(e) => e.preventDefault()}
          onClick={() => formatSelection({ bold: false })}
        >
          Bỏ đậm
        </Button>
        <label className={styles.toolField}>
          Cỡ chữ{" "}
          <select
            className={styles.select}
            disabled={busy || !activeBlock}
            value=""
            onChange={(e) => formatSelection({ size: Number(e.target.value) })}
          >
            <option value="" disabled>
              — pt
            </option>
            {[8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 26, 28, 32, 36, 48, 72].map((n) => (
              <option key={n} value={n}>
                {n} pt
              </option>
            ))}
          </select>
        </label>
        <label className={styles.toolField}>
          Căn lề{" "}
          <select
            className={styles.select}
            disabled={busy || !activeBlock}
            value={activeBlock?.align ?? ""}
            onChange={(e) => setLayout({ align: e.target.value as Block["align"] })}
          >
            <option value="" disabled>
              Theo file
            </option>
            <option value="left">Trái</option>
            <option value="center">Giữa</option>
            <option value="right">Phải</option>
            <option value="justify">Đều hai bên</option>
          </select>
        </label>
        <label className={styles.toolField}>
          <input
            type="checkbox"
            disabled={busy || !activeBlock || activeBlock.tableId != null}
            checked={!!activeBlock?.pageBreak}
            onChange={(e) => setLayout({ pageBreak: e.target.checked })}
          />{" "}
          Bắt đầu trang mới
        </label>
        {!!activeBlock?.images?.length && !activeBlock.dropImages && (
          <Button type="button" variant="outline" disabled={busy} onClick={() => setLayout({ dropImages: true })}>
            Xóa ảnh của đoạn
          </Button>
        )}
      </div>
      {activeBlock?.formatting?.length ? (
        <div className={styles.formatSample}>
          <small>Định dạng đoạn đang chọn</small>
          <p>{formattedText(activeBlock)}</p>
        </div>
      ) : null}
      {documentType === 1 && (
        <label>
          Điền từ hồ sơ{" "}
          <select disabled={busy || !activeBlock} value="" onChange={(e) => insertContractValue(e.target.value)}>
            <option value="">Chọn chữ trong Word rồi chọn giá trị</option>
            {CONTRACT_VALUES.map(([key, label]) => (
              <option key={key} value={key}>
                {label}
              </option>
            ))}
          </select>
        </label>
      )}
      <div className={styles.insertTools}>
        <select
          aria-label="Thêm mục sau vị trí chọn"
          className={styles.select}
          disabled={!canInsert}
          value=""
          onChange={(e) => {
            const kind = e.target.value;
            if (kind === "paragraph" || kind === "clause" || kind === "definition" || kind === "appendix")
              addContent(kind);
            else if (kind === "contents") addContents();
          }}
        >
          <option value="">Thêm mục</option>
          <option value="paragraph">Đoạn văn</option>
          <option value="clause">Điều khoản</option>
          <option value="definition">Định nghĩa</option>
          <option value="appendix">Phụ lục</option>
          <option value="contents">Mục lục</option>
        </select>
        <Button type="button" variant="outline" disabled={!canInsert} onClick={() => imageInput.current?.click()}>
          Chèn ảnh
        </Button>
        <input
          ref={imageInput}
          type="file"
          aria-label="Ảnh chèn thêm"
          accept="image/png,image/jpeg"
          hidden
          disabled={!canInsert}
          onChange={(e) => void addImage(e.target.files?.[0])}
        />
      </div>
      <div className={styles.insertTools} role="group" aria-label="Chèn bảng">
        <label className={styles.toolField}>
          Hàng{" "}
          <NumberInput
            aria-label="Số hàng bảng mới"
            className={styles.tableDimension}
            min={1}
            max={50}
            value={tableRows}
            disabled={busy}
            onValueChange={(v) => setTableRows(Math.max(1, Math.min(50, v ?? 1)))}
          />
        </label>
        <label className={styles.toolField}>
          Cột{" "}
          <NumberInput
            aria-label="Số cột bảng mới"
            className={styles.tableDimension}
            min={1}
            max={12}
            value={tableColumns}
            disabled={busy}
            onValueChange={(v) => setTableColumns(Math.max(1, Math.min(12, v ?? 1)))}
          />
        </label>
        <Button
          type="button"
          variant="outline"
          disabled={busy || tables.length >= 20 || !activeBlock?.location.startsWith("Nội dung")}
          onClick={addTable}
        >
          Chèn bảng
        </Button>
      </div>
    </div>
  );
  const editor = (
    <section className={styles.pane} aria-label="Khung chỉnh mẫu">
      <div className={styles.toolbar}>
        <strong>Chỉnh nội dung</strong>
        <select
          aria-label="Đi tới mục trong tài liệu"
          className={styles.select}
          value=""
          onChange={(e) => {
            const target = inputs.current[e.target.value];
            target?.focus();
            target?.scrollIntoView({ block: "center", behavior: "smooth" });
          }}
        >
          <option value="">Đi tới mục…</option>
          {headings.map((b) => (
            <option value={b.id} key={b.id}>
              {b.text.slice(0, 100)}
            </option>
          ))}
        </select>
      </div>
      <div className={styles.scroll}>
        {extraction ? (
          <div className={styles.paper}>
            <WordDocumentLayout
              blocks={blocks}
              layouts={tableLayouts}
              afterBlock={insertedAfter}
              renderBlock={(block) => (
                <>
                  {block.pageBreak && (
                    <div className={styles.pageBreak} role="separator" aria-label="Ngắt trang">
                      Trang mới
                    </div>
                  )}
                  {!block.dropImages &&
                    block.images?.map((image, index) => (
                      <div
                        key={index}
                        style={{ textAlign: block.align === "justify" ? undefined : (block.align ?? undefined) }}
                      >
                        {/* eslint-disable-next-line @next/next/no-img-element */}
                        <img
                          src={`data:${image.mime};base64,${image.base64}`}
                          alt="Ảnh có sẵn trong mẫu Word"
                          style={{ maxWidth: "100%", height: "auto" }}
                        />
                      </div>
                    ))}
                  <textarea
                    aria-label={block.text.trim().slice(0, 60) || "Nội dung trống"}
                    data-block-id={block.id}
                    className={
                      /^(Điều\s+\d|HỢP ĐỒNG|BIÊN BẢN|CỘNG HOÀ|CỘNG HÒA)/i.test(block.text.trim()) ? styles.heading : ""
                    }
                    ref={(el) => {
                      inputs.current[block.id] = el;
                    }}
                    value={block.text}
                    rows={1}
                    maxLength={20000}
                    disabled={busy}
                    style={{ textAlign: block.align ?? undefined }}
                    onFocus={() => setActive(block.id)}
                    onChange={(e) => {
                      setBlocks((old) => old.map((b) => (b.id === block.id ? withText(b, e.target.value) : b)));
                      invalidate();
                    }}
                  />
                  {block.tableId == null && block.location.startsWith("Nội dung") && block.text.trim() && (
                    <button
                      type="button"
                      className={styles.lineAdd}
                      disabled={busy}
                      title="Thêm dòng bên dưới, cùng định dạng"
                      aria-label={`Thêm dòng sau: ${block.text.trim().slice(0, 40)}`}
                      onClick={() => addLineAfter(block)}
                    >
                      +
                    </button>
                  )}
                </>
              )}
            />
          </div>
        ) : (
          <p className={styles.empty}>Chọn file Word để mở tài liệu.</p>
        )}
      </div>
    </section>
  );
  // Bên A, dates… changed after the Word was filled. The Word is never refilled while someone types (each refill reopens it and
  // ONLYOFFICE takes the focus): only when the customer is set (chosen or just created), and otherwise by the Điền dữ liệu button.
  const stale = draftOffice && !!office?.filledFor && office.filledFor !== draftData;
  const customerId = inline?.content.customerId ?? "";
  const filledCustomer = useRef(customerId);
  useEffect(() => {
    if (customerId === filledCustomer.current) return;
    filledCustomer.current = customerId;
    if (!customerId || !draftOffice || !office || busy || wordEdited.current || !extraction) return;
    void openDraftOffice(extraction);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [customerId]);
  const [unfilled, setUnfilled] = useState<string[]>([]);
  async function refillDraftOffice() {
    if (!extraction || !inline) return;
    invalidate();
    setUnfilled([]);
    if (!wordEdited.current) {
      void openDraftOffice(extraction);
      return;
    }
    setBusy(true);
    try {
      const version = revision.current,
        content = officeContent();
      const result = await fillEdited();
      if (revision.current !== version) {
        setError("Nội dung vừa được sửa trong lúc điền. Bấm Điền dữ liệu lại.");
        return;
      }
      takeItems(result.items, result.vatPercent);
      setUnfilled(unfilledLabels(result.unfilled));
      setOffice({
        id: Date.now(),
        fileName: "hop-dong.docx",
        base64: result.documentBase64,
        sourceToken: result.sourceToken,
        filledFor: draftData,
        filledWith: content,
      });
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  const officePane = office && (
    <section
      className={styles.pane}
      aria-label="Khung soạn Word"
      style={
        inline || page
          ? fullScreen
            ? { position: "fixed", inset: 0, zIndex: 50, height: "100dvh", background: "var(--background)" }
            : { height: "80vh" }
          : undefined
      }
    >
      <div className={styles.toolbar}>
        <Button type="button" variant="outline" aria-pressed={fullScreen} onClick={() => setFull((value) => !value)}>
          {fullScreen ? (
            <>
              <Minimize2 size={16} />
              Thu nhỏ
            </>
          ) : (
            <>
              <Maximize2 size={16} />
              Toàn màn hình
            </>
          )}
        </Button>
        {inline?.download}
        {/* Only a draft can open its print; saving stores the Word as it stands, for drafts and templates alike. */}
        {inline && (
          <Button
            type="button"
            variant="outline"
            disabled={busy || officeDown}
            onClick={() => {
              if (preview && previewCurrent) setPreviewOpen(true);
              else void refreshFromOffice();
            }}
          >
            Xem trước
          </Button>
        )}
        <span className={styles.selection} role="status">
          {busy
            ? "Đang xử lý tài liệu…"
            : inline
              ? previewCurrent
                ? "Bản in đã cập nhật."
                : "Lưu nháp sẽ lưu luôn nội dung Word."
              : "Lưu mẫu sẽ lưu luôn nội dung Word."}
        </span>
        {stale && !busy && (
          <Button type="button" onClick={() => void refillDraftOffice()}>
            Điền dữ liệu
          </Button>
        )}
      </div>
      {/* No padding and an exact box: OnlyOffice taller than its frame got scrolled inside it, hiding its own toolbar. */}
      <div className={styles.scroll} style={{ overflow: "hidden", padding: 0, position: "relative" }}>
        {/* Not typed in while it is being saved: the page then reopens the saved file, which would lose it. */}
        <div style={{ position: "absolute", inset: 0 }} inert={inline ? !!inline.saving : busy}>
          <OnlyOfficeEditor
            key={office.id}
            ref={officeEditor}
            lockUntilClick={!!inline}
            fileName={office.fileName}
            base64={office.base64}
            onChange={() => {
              wordEdited.current = true;
              invalidate();
            }}
            onError={setOfficeFailed}
          />
        </div>
      </div>
    </section>
  );
  const officeDownPanel = (
    <div role="alert" className="grid gap-2 rounded-md border border-red-300 bg-red-50 p-4 text-red-700">
      <strong>Không mở được trình soạn thảo Word (ONLYOFFICE).</strong>
      <span>
        {officeFailed} Máy chủ soạn thảo có thể chưa chạy. Nội dung chưa bị thay đổi; liên hệ quản trị hoặc thử lại sau.
      </span>
      <Button type="button" variant="outline" className="w-fit" disabled={busy} onClick={retryOffice}>
        Thử lại
      </Button>
      {inline?.download && <div className="flex flex-wrap items-center gap-2">{inline.download}</div>}
    </div>
  );
  const editPane = officeDown ? (
    <section className={styles.pane} aria-label="Khung soạn thảo">
      {officeDownPanel}
    </section>
  ) : useOffice && officePane ? (
    officePane
  ) : (
    editor
  );
  /** A draft's print, opened from Xem trước once it is up to date. */
  const previewDialog = (
    <Dialog open={previewOpen && !!preview && previewCurrent} onOpenChange={setPreviewOpen}>
      <DialogContent
        style={{
          width: "min(960px, 94vw)",
          maxWidth: "94vw",
          height: "92dvh",
          display: "flex",
          flexDirection: "column",
          overflow: "hidden",
        }}
      >
        <DialogHeader>
          <DialogTitle>Xem trước hợp đồng</DialogTitle>
          <DialogDescription>Bản in theo nội dung Word lần cập nhật gần nhất.</DialogDescription>
        </DialogHeader>
        <div style={{ flex: 1, minHeight: 0 }}>
          {preview && <WordPdfViewer key={preview.url} url={preview.url} pageWidth={760} fill />}
        </div>
      </DialogContent>
    </Dialog>
  );
  if (inline)
    return (
      <>
        {partyWarnings.map((message) => (
          <p key={message} role="status">
            {message}
          </p>
        ))}
        {unfilled.length > 0 && (
          <p role="status">Văn bản không còn dòng để điền: {unfilled.join(", ")}. Hãy tự thêm vào Word nếu cần.</p>
        )}
        {error && <p role="alert">{error}</p>}
        {!extraction && !busy && (
          <Button type="button" onClick={() => void openEditor()}>
            Tải lại nội dung Word
          </Button>
        )}
        {busy && !extraction && <p role="status">Đang đọc nội dung Word…</p>}
        {draftOffice && extraction && (officePane || <p role="status">Đang chuẩn bị văn bản Word…</p>)}
        {officeDown && officeDownPanel}
        {!draftOffice && !officeDown && extraction && (
          <WordClauseForm
            cards={cards}
            blocks={blocks}
            select={setActive}
            active={active}
            readOnly={inline.readOnly}
            busy={busy}
            font={
              inline.content.templateSnapshot?.printFormat?.wordOverrides?.includes("font")
                ? inline.content.templateSnapshot.printFormat.fontFamily
                : undefined
            }
            update={(next, values) => {
              setCards(next);
              setBlocks(values);
              invalidate();
            }}
            anchors={new Set([...tables, ...additions].map((a) => a.afterBlockId))}
            after={insertedAfter}
            table={addTable}
            image={(at?: string) => {
              imageAnchor.current = at ?? null;
              imageInput.current?.click();
            }}
            signers={{
              a: inline.content.fields.CUSTOMER_CONTACT_NAME || inline.content.fields.CUSTOMER_COMPANY,
              b: inline.content.fields.PROVIDER_REPRESENTATIVE_NAME,
            }}
            rows={wordTableRows}
            layouts={tableLayouts}
            itemsTable={
              itemsTable && {
                tableId: itemsTable.tableId,
                anchors: itemsTable.wordsAnchor
                  ? new Set([...itemsTable.itemAnchors, itemsTable.wordsAnchor])
                  : itemsTable.itemAnchors,
              }
            }
          />
        )}
        {previewDialog}
        <input
          type="file"
          aria-label="Ảnh chèn thêm"
          ref={imageInput}
          hidden
          accept="image/png,image/jpeg"
          onChange={(e) => void addImage(e.target.files?.[0])}
        />
      </>
    );
  const metadata = (
    <fieldset
      disabled={busy}
      className={page ? s.fields : styles.metadata}
      style={page ? { border: 0, padding: 0, minWidth: 0 } : undefined}
      hidden={!page && fullScreen}
    >
      <FileInput
        label={
          <span>
            File Word (.doc, .docx, tối đa 10 MB)
            <span className={styles.required} aria-hidden>
              *
            </span>
          </span>
        }
        accept=".doc,.docx"
        onChange={(e) => void extract(e.target.files?.[0])}
      />
      {!editTemplate && (
        <Button
          type="button"
          variant="outline"
          className={page ? "w-fit" : undefined}
          disabled={busy}
          onClick={() => void createBlank()}
        >
          Hoặc tạo văn bản trắng
        </Button>
      )}
      <label className={page ? s.label : undefined}>
        <span>
          Tên mẫu
          <span className={styles.required} aria-hidden>
            *
          </span>
        </span>
        <Input
          className={page ? ui.field : undefined}
          value={name}
          maxLength={500}
          placeholder="Tên hợp đồng"
          onChange={(e) => {
            setName(e.target.value);
            invalidate();
          }}
        />
      </label>
      <label className={page ? s.label : undefined}>
        <span>
          Loại mẫu
          <span className={styles.required} aria-hidden>
            *
          </span>
        </span>
        <select
          className={page ? ui.field : styles.select}
          value={otherCategory ? "other" : documentType}
          onChange={(e) => {
            if (e.target.value === "other") setOtherCategory(true);
            else {
              setOtherCategory(false);
              setDocumentType(Number(e.target.value));
            }
            invalidate();
          }}
        >
          {!documentType && (
            <option value={0} disabled>
              Chọn loại mẫu
            </option>
          )}
          {typeOptions(updatedCategories ?? categories, documentType || null).map((c) => (
            <option value={c.id} key={c.id} disabled={!!parent && c.id === 1}>
              {c.name}
            </option>
          ))}
          <option value="other">Khác…</option>
        </select>
      </label>
      {otherCategory && (
        <div>
          <label className={page ? s.label : undefined}>
            Tên loại văn bản
            <Input
              className={page ? ui.field : undefined}
              value={categoryName}
              maxLength={200}
              onChange={(e) => setCategoryName(e.target.value)}
            />
          </label>
          <Button type="button" disabled={!categoryName.trim()} onClick={() => void chooseCategory()}>
            Dùng loại này
          </Button>
        </div>
      )}
    </fieldset>
  );
  // OnlyOffice has its own formatting, fonts, margins and spacing; this block is for the fallback editor.
  const formatTools = !(useOffice && office) && !officeDown && (extraction || format) && (
    <details className="shrink-0 rounded-md border p-3">
      <summary className="cursor-pointer font-medium">
        Công cụ soạn thảo &amp; tham số hợp đồng (in đậm, cỡ chữ, căn lề, chèn mục, phông chữ, lề, khoảng cách)
        {formatChanged ? " · tham số chưa lưu" : ""}
      </summary>
      {/* Scrolls inside, so opening it never pushes the two panes out of the dialog. */}
      <div className="mt-3 grid max-h-[40vh] gap-4 overflow-y-auto pr-2">
        {tools && (
          <section aria-label="Công cụ soạn thảo" className="grid gap-2">
            <strong className="text-sm">Công cụ soạn thảo</strong>
            {tools}
          </section>
        )}
        {format && (
          <section aria-label="Thiết lập tham số hợp đồng" className="grid gap-2 border-t pt-3">
            <strong className="text-sm">Thiết lập tham số hợp đồng</strong>
            <ContractFormatPanel
              value={format}
              fonts={fonts}
              word={formatWord}
              name={name}
              templateId={formatTemplateId}
              disabled={busy}
              onChange={(next) => {
                setFormat(next);
                setFormatChanged(true);
              }}
            />
            <p className="text-sm text-muted-foreground">Lưu cùng mẫu khi bấm kích hoạt hoặc lưu thay đổi.</p>
          </section>
        )}
      </div>
    </details>
  );
  if (page)
    return (
      <>
        <div className={s.editorHeader}>
          <Link href="/workspace/templates" className={s.iconButton} aria-label="Về danh sách">
            <ArrowLeft size={20} />
          </Link>
          <div>
            <h1>
              {editTemplate
                ? "Chỉnh sửa mẫu văn bản"
                : replace
                  ? "Thay file Word của mẫu"
                  : parent
                    ? "Tạo mẫu con"
                    : "Tạo mẫu văn bản"}
            </h1>
            {(replace || parent) && <p className={s.muted}>{replace ? replace.name : `Thuộc mẫu ${parent!.name}`}</p>}
          </div>
          <div className={s.actions}>
            <span className={`${s.badge} ${dirty ? s.warning : ""}`}>
              {dirty ? "Chưa lưu thay đổi" : editTemplate ? "Đã lưu" : "Mẫu mới"}
            </span>
            <button
              type="button"
              disabled={busy || !extraction || officeDown}
              className={ui.primaryButton}
              onClick={() => void saveTemplate()}
            >
              <Save size={17} />
              {busy && extraction ? "Đang xử lý…" : "Lưu mẫu"}
            </button>
          </div>
        </div>
        {(error || message) && (
          <div className={s.messages}>
            {error && (
              <div role="alert" className={ui.error}>
                {error}
              </div>
            )}
            {message && !dirty && (
              <div role="status" className={ui.notice}>
                {message}
              </div>
            )}
          </div>
        )}
        <div className={s.editorBody} style={{ display: "block", height: "auto" }}>
          <div className={s.formPane}>
            <section className={s.section}>
              <h2>
                <FileText />
                Thông tin mẫu
              </h2>
              {metadata}
              {formatTools && <div style={{ marginTop: 16 }}>{formatTools}</div>}
            </section>
            <section className={s.section}>
              <h2>
                <Files />
                Nội dung văn bản
              </h2>
              {officeDown
                ? officeDownPanel
                : officePane || (
                    <div className={s.empty}>
                      {busy ? "Đang đọc nội dung Word…" : "Chọn file Word hoặc tạo văn bản trắng để bắt đầu soạn."}
                    </div>
                  )}
            </section>
          </div>
        </div>
      </>
    );
  return (
    <>
      <Button type="button" variant="outline" disabled={disabled} onClick={() => void openEditor()}>
        Tạo mẫu văn bản
      </Button>
      {message && <p role="status">{message}</p>}
      <Dialog
        open={open}
        onOpenChange={(value) => {
          if (busy) return;
          if (value) setOpen(true);
          else closeEditor();
        }}
      >
        <DialogContent
          className={styles.dialog}
          style={{ width: "98vw", maxWidth: "98vw", height: "96dvh", display: "flex", overflow: "hidden" }}
          onInteractOutside={(e) => e.preventDefault()}
          onEscapeKeyDown={(e) => {
            if (fullScreen) {
              e.preventDefault();
              setFull(false);
            }
          }}
        >
          <DialogHeader hidden={fullScreen}>
            <DialogTitle>Tạo mẫu văn bản</DialogTitle>
            <DialogDescription>
              Soạn văn bản như Word (định dạng, bảng, ảnh, đánh số…). Lưu mẫu sẽ lưu luôn nội dung Word.
            </DialogDescription>
          </DialogHeader>
          {metadata}
          {formatTools}
          <div className={styles.workspace}>{editPane}</div>
          {busy && <p role="status">Đang xử lý tài liệu…</p>}
          {error && (
            <p role="alert" className="text-red-600">
              {error}
            </p>
          )}
          <div className={styles.footer}>
            <Button type="button" variant="outline" disabled={busy} onClick={closeEditor}>
              Đóng
            </Button>
            <Button type="button" disabled={busy || !extraction || officeDown} onClick={() => void saveTemplate()}>
              Lưu mẫu
            </Button>
          </div>
        </DialogContent>
      </Dialog>
    </>
  );
}
