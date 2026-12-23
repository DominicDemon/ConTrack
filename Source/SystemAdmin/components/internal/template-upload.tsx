"use client";
import WordDocumentLayout, { layoutPayload, visibleBlocks, type DocumentBlock, type TableLayout, type WordTextFormat } from "./word-document-layout";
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
import { Panel, PanelGroup, PanelResizeHandle, type ImperativePanelHandle } from "react-resizable-panels";
import { Maximize2, Minimize2 } from "lucide-react";
import styles from "./template-workspace.module.css";
import { contentForServer, internalApi, loadContractFormat, loadDocumentCategories, type ContractFormat, type DocumentCategory, type DraftContent, type DraftItem, type TemplateDefinition } from "@/services/internal-api";
import ContractFormatPanel from "./contract-format-panel";
import { pxToTwips } from "./table-resize";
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
  const formatting = block.formatting.map(f => ({
    ...f,
    start: f.start <= left ? f.start : Math.max(left, f.start >= end ? f.start + delta : left),
    end: f.end <= left ? f.end : f.end >= end ? f.end + delta : end + delta,
  })).filter(f => f.end > f.start);
  return { ...block, text, formatting };
}
function formattedText(block: Block) {
  const formats = block.formatting ?? [];
  const cuts = [...new Set([0, block.text.length, ...formats.flatMap(f => [f.start, f.end])])].sort((a, b) => a - b);
  return cuts.slice(1).map((end, i) => {
    const start = cuts[i];
    const applicable = formats.filter(f => f.start <= start && f.end >= end);
    const bold = applicable.filter(f => f.bold !== undefined).at(-1)?.bold;
    const size = applicable.filter(f => f.size !== undefined).at(-1)?.size;
    return <span key={start} style={{ fontWeight: bold === undefined ? undefined : bold ? 700 : 400, fontSize: size && `${size}pt` }}>{block.text.slice(start, end)}</span>;
  });
}
const CONTRACT_VALUES: [string, string][] = [["CONTRACT_NUMBER", "Số hợp đồng"], ["VAT", "Tiền VAT"], ["TOTAL_AMOUNT", "Tổng sau VAT (bằng số)"], ["TOTAL_AMOUNT_WORDS", "Tổng sau VAT (bằng chữ)"],
  ["PAYMENT_METHOD", "Phương thức thanh toán"], ["PAYMENT_SCHEDULE", "Lịch thanh toán"], ["ITEM_LIST", "Danh sách hạng mục (SL, đơn vị, đơn giá, VAT, thành tiền)"],
  ["SUBTOTAL", "Tạm tính trước VAT"], ["CONTRACT_NAME", "Tên hợp đồng"], ["EFFECTIVE_DATE", "Ngày hiệu lực"], ["EXPIRE_DATE", "Ngày hết hạn"]];
// Backend DraftCompletionPolicy.PartyFields.
const PARTY_VALUES: [string, string][] = [["CUSTOMER_COMPANY", "Tên bên khách hàng"], ["CUSTOMER_CONTACT_NAME", "Người đại diện khách hàng"],
  ["CUSTOMER_ADDRESS", "Địa chỉ khách hàng"], ["CUSTOMER_CONTACT_PHONE", "SĐT khách hàng"], ["CUSTOMER_EMAIL", "Email khách hàng"], ["CUSTOMER_TAX_CODE", "Mã số thuế khách hàng"],
  ["PROVIDER_LEGAL_NAME", "Tên pháp lý công ty"], ["PROVIDER_REPRESENTATIVE_NAME", "Đại diện công ty"], ["PROVIDER_ADDRESS", "Địa chỉ công ty"], ["PROVIDER_TAX_CODE", "Mã số thuế công ty"]];
type Extraction = { name: string; documentBase64: string; blocks: Block[]; sourceToken: string; placeholderCount?: number; hasItemsTable?: boolean };
export function wordBlob(base64: string, type: string) {
  return new Blob([Uint8Array.from(atob(base64), c => c.charCodeAt(0))], { type });
}
/**
 * parent: the new template is a child (appendix, handover record…) of this contract template.
 * replace: new Word content for this existing template; drafts already made keep their own copy.
 * editTemplate: opens this template's own Word content in the editor (no new file), saved in place.
 * trigger: the page's own button; without it a default "Tạo mẫu văn bản" button opens the editor.
 */
export default function TemplateUpload({ onImported, disabled, draft, locate, inline, parent, replace, trigger, editTemplate, onClose, startOpen }: { inline?: { readOnly?:boolean; templateId:string; renewalId?:string; content:DraftContent; saved?:DraftContent; previewHost?:HTMLElement|null; changed:() => void; receipt: {current:string|null|undefined};
  /** The items read from the items table of the Word content (null: the content has no items table). */
  onItems?: (value: { items: DraftItem[]; vatPercent: number } | null) => void }; locate?: {location:string|null;request:number}|null; onImported: (template: TemplateDefinition) => void; disabled?: boolean; draft?: {id:string};
  parent?: { id: string; name: string }; replace?: { id: string; name: string; documentType: number }; trigger?: (open: () => void) => ReactNode;
  editTemplate?: Pick<TemplateDefinition, "id" | "name">; onClose?: () => void; startOpen?: boolean }) {
  const categories = useDocumentCategories();
  const [updatedCategories, setUpdatedCategories] = useState<DocumentCategory[] | null>(null);
  const [otherCategory, setOtherCategory] = useState(false);
  const [categoryName, setCategoryName] = useState("");
  async function chooseCategory() {
    const name = categoryName.trim();
    if (!name || busy) return;
    setBusy(true); setError("");
    const find = (list: DocumentCategory[]) => list.find(c => c.name.trim().toLocaleLowerCase("vi") === name.toLocaleLowerCase("vi"));
    try {
      let list = await loadDocumentCategories(true);
      let category = find(list);
      if (!category) {
        try {
          category = await internalApi<DocumentCategory>("/document-categories", "POST", {
            name, active: true, effectiveLabel: "Ngày văn bản", effectiveRequired: false,
            expireShown: false, itemsLabel: "Nội dung"
          });
        } catch (e) {
          list = await loadDocumentCategories(true);
          category = find(list);
          if (!category) throw e;
        }
      }
      if (!category.active) throw new Error("Loại văn bản đã bị ẩn. Hãy bật lại trong danh mục Loại văn bản.");
      if (parent && category.id === 1) throw new Error("Mẫu con cần loại văn bản khác Hợp đồng.");
      setUpdatedCategories([...list.filter(c => c.id !== category.id), category]);
      setDocumentType(category.id); setOtherCategory(false); setCategoryName(""); invalidate();
    } catch (e) { setError((e as Error).message); }
    finally { setBusy(false); }
  }
  const endpoint = draft ? `/contract-drafts/${draft.id}/word` : inline ? (inline.renewalId ? `/contract-drafts/from-renewal/${inline.renewalId}/word` : `/contract-drafts/from-template/${inline.templateId}/word`) : editTemplate ? `/template-library/${editTemplate.id}` : "/contract-templates/word";
  const [mobile, setMobile] = useState(false);
  const [tab, setTab] = useState("edit");
  const [previewCurrent, setPreviewCurrent] = useState(false);
  /** The draft's PDF, opened from the Word toolbar once it is up to date. */
  const [previewOpen, setPreviewOpen] = useState(false);
  useEffect(() => {
    const query = window.matchMedia("(max-width: 850px)");
    const update = () => setMobile(query.matches);
    update();
    query.addEventListener("change", update);
    return () => query.removeEventListener("change", update);
  }, []);
  const [open, setOpen] = useState(!!editTemplate || !!startOpen);
  // Thiết lập tham số hợp đồng, set while the template is made or edited and saved with it.
  const [format, setFormat] = useState<ContractFormat | null>(null);
  const [fonts, setFonts] = useState<string[]>([]);
  const [formatChanged, setFormatChanged] = useState(false);
  const [formatWord, setFormatWord] = useState(true);
  const formatTemplateId = editTemplate?.id ?? replace?.id;
  useEffect(() => {
    if (inline || !open) return;
    let active = true;
    const load = formatTemplateId ? loadContractFormat(formatTemplateId)
      : internalApi<{ format: ContractFormat; fonts: string[] }>("/contract-templates/format-defaults").then(r => ({ ...r, word: true }));
    void load.then(r => { if (active) { setFormat(r.format); setFonts(r.fonts); setFormatWord(r.word); setFormatChanged(false); } }).catch(() => undefined);
    return () => { active = false; };
  }, [inline, open, formatTemplateId]);
  const [stamp, setStamp] = useState("");
  const [editFields, setEditFields] = useState<TemplateDefinition["fields"]>([]);
  const [manual, setManual] = useState(true);
  function closeEditor() { setFull(false); setOtherCategory(false); setCategoryName(""); setOpen(false); onClose?.(); }
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [source, setSource] = useState<{ fileName: string; base64: string } | null>(null);
  const [extraction, setExtraction] = useState<Extraction | null>(null);
  const [name, setName] = useState("");
  const [documentType, setDocumentType] = useState(1);
  const [cards,setCards] = useState<Card[]>([]);
  const [blocks, setBlocks] = useState<Block[]>([]);
  const [tables, setTables] = useState<AddedTable[]>([]);
  const [additions, setAdditions] = useState<AddedContent[]>([]);
  const [rowAdds, setRowAdds] = useState<AddedRow[]>([]);
  // Rows and columns removed from the Word tables, and their dragged sizes.
  const [layouts, setLayouts] = useState<TableLayout[]>([]);
  const imageInput = useRef<HTMLInputElement>(null);
  // Templates and contract drafts are written in OnlyOffice; a read-only draft keeps the block view. Without a Document Server
  // nothing is edited: the old block editor could not be saved either (its preview needs OnlyOffice too), so a retry is offered.
  // sourceToken / filledFor: a draft's file, the token of the file it was opened from and the draft data it was filled with.
  const [office, setOffice] = useState<{ id: number; fileName: string; base64: string; sourceToken?: string; filledFor?: string } | null>(null);
  const [officeFailed, setOfficeFailed] = useState("");
  const [copied, setCopied] = useState("");
  const officeEditor = useRef<OnlyOfficeHandle>(null);
  /** Typed in OnlyOffice since the draft's data was last filled in: refilling would lose it, so it is only offered then. */
  const wordEdited = useRef(false);
  const useOffice = !officeFailed && (inline ? !inline.readOnly : !draft);
  const draftOffice = !!inline && useOffice;
  const officeDown = !!officeFailed && (inline ? !inline.readOnly : !draft);
  // The draft data the Word text was filled with; when it changes, the text (Bên A…) is stale until filled again.
  // The items come from the Word items table itself, so they are not part of it.
  const draftData = inline ? JSON.stringify({ ...inline.content, terms: undefined, templateSnapshot: undefined, items: undefined, vatPercent: undefined, totals: undefined, missingFields: undefined, wordItemsTable: undefined }) : "";
  const officeContent = () => ({ ...contentForServer(inline!.content), customerId: inline!.content.customerId || "0", templateSnapshot: null });
  // Full screen: the Word pane takes the whole dialog. Everything else is hidden or collapsed, never moved, so OnlyOffice's iframe never reloads.
  const [full, setFull] = useState(false);
  const fullScreen = full && useOffice && !!office;
  const previewPanel = useRef<ImperativePanelHandle>(null);
  useEffect(() => { if (fullScreen) previewPanel.current?.collapse(); else previewPanel.current?.expand(); }, [fullScreen]);
  const [tableRows, setTableRows] = useState(2);
  const [tableColumns, setTableColumns] = useState(3);

  const [preview, setPreview] = useState<{ url: string; token: string } | null>(null);
  const [confirmed, setConfirmed] = useState(false);
  const [active, setActive] = useState("");
  const inputs = useRef<Record<string, HTMLTextAreaElement | null>>({});
  const previewUrl = preview?.url;
  useEffect(() => () => { if (previewUrl) URL.revokeObjectURL(previewUrl); }, [previewUrl]);
  const revision = useRef(0);
  const lastContent = useRef(inline?.content);
  // Set while the items read from the Word items table are being written into the draft: that change is not an edit.
  const ownItems = useRef(false);
  useEffect(() => {
    if (lastContent.current !== inline?.content) {
      lastContent.current = inline?.content;
      if (ownItems.current) { ownItems.current = false; return; }
      revision.current++;
      setPreviewCurrent(false);
    }
  }, [inline?.content]);
  useEffect(() => () => { revision.current++; }, []);
  const [partyWarnings, setPartyWarnings] = useState<string[]>([]);
  const syncedCustomer = useRef<{ extraction: Extraction; values: Map<string, string> } | null>(null);
  useEffect(() => {
    if (!inline || inline.readOnly || !inline.content.customerId || !extraction) return;
    const warnings: string[] = [];
    const values = wordCustomerValues(extraction.blocks, inline.content.fields, inline.content.partyType, warnings);
    setPartyWarnings([...new Set(warnings)]);
    // A new draft takes Bên A from the chosen customer. A saved draft keeps its Word text as stored: only Bên A values
    // that differ from what was saved (customer details refilled after opening it) are written into the Word content.
    const previous = syncedCustomer.current?.extraction === extraction ? syncedCustomer.current.values
      : draft && inline.saved ? wordCustomerValues(extraction.blocks, inline.saved.fields, inline.saved.partyType) : null;
    const changed = new Map([...values].filter(([id, value]) => previous?.get(id) !== value));
    syncedCustomer.current = { extraction, values };
    if (!changed.size) return;
    setBlocks(current => current.map(block => changed.has(block.id) ? { ...block, text: changed.get(block.id)! } : block));
    invalidate();
  }, [inline?.content, inline?.readOnly, draft, extraction]);

  useEffect(() => {
    if (!inline || !extraction) return;
    const number = inline.content.contractNumber || "Chờ cấp số khi lưu nháp";
    const changes = new Map<string, string>();
    for (const block of extraction.blocks.filter(block => block.bodyUnit != null)) {
      if (/^\s*(căn\s+cứ|điều\s+\d|hôm\s+nay)/iu.test(block.text)) break;
      if (/^\s*Số(?:\s+hợp\s+đồng)?\s*[:：]/iu.test(block.text)) {
        changes.set(block.id, block.text.replace(/^(\s*Số(?:\s+hợp\s+đồng)?\s*[:：]\s*).*$/iu, "$1" + number));
        break;
      }
    }
    setBlocks(current => current.map(block => changes.has(block.id) ? { ...block, text: changes.get(block.id)! } : block));
  }, [extraction, inline?.content.contractNumber]);

  function invalidate(edit = true) { if (inline && edit) { revision.current++; inline.receipt.current = null; inline.changed(); } setPreviewCurrent(false); setConfirmed(false); setError(""); }
  /** A blank contract from the server, opened like an uploaded file. */
  async function createBlank() {
    setBusy(true); setError("");
    try {
      const blank = await internalApi<{ fileName: string; base64: string }>("/contract-templates/word/blank", "POST", {});
      const bytes = Uint8Array.from(atob(blank.base64), c => c.charCodeAt(0));
      setBusy(false);
      await extract(new File([bytes], blank.fileName));
    } catch (e) { setError((e as Error).message); setBusy(false); }
  }
  /** keep: the file is the OnlyOffice copy being re-read, so the name and type the user set stay and the editor stays open. */
  async function extract(file?: File, keep = false) {
    if (!file) return;
    invalidate(); setPreview(null); setSource(null); setExtraction(null); setMessage(""); setTables([]); setAdditions([]); setRowAdds([]); setLayouts([]);
    if (!/\.(doc|docx)$/i.test(file.name) || file.size === 0 || file.size > 10 * 1024 * 1024) {
      setError("Chọn Word .doc hoặc .docx có nội dung, tối đa 10 MB."); return;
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
      setSource(original); setExtraction(result); setName(editTemplate || keep ? name : replace?.name ?? result.name);
      if (!keep) setOffice({ id: Date.now(), fileName: file.name.replace(/\.docx?$/i, "") + ".docx", base64: result.documentBase64 }); setBlocks(result.blocks);
      setActive("");
      const guessed = /ĐNTT|DNTT/i.test(file.name) ? 5 : /BienBan|Biên bản/i.test(file.name) ? 3 : /PLHD|PLHĐ|PhuLuc|Phụ lục/i.test(file.name) ? 2 : 1;
      // Editing or replacing keeps the template's type; a child template is never a contract.
      const type = editTemplate || keep ? documentType : replace ? replace.documentType : parent && guessed === 1 ? 2 : guessed;
      setDocumentType(type);
      await render({
        ...original, documentBase64: result.documentBase64, sourceToken: result.sourceToken,
        name: editTemplate || keep ? name : replace?.name ?? result.name, documentType: type,
        blocks: result.blocks.map(({ images, ...block }) => { void images; return block; }),
        fields: editFields, tables: [], additions: [], sampleValues: {}, manualContent: manual,
      }, keep);
    } catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  }
  function payload() {
    const original = new Set(extraction!.blocks.map(b=>b.id));
    const retained = new Set(cards.flatMap(c=>c.ids));
    const byId = new Map(blocks.map(b=>[b.id,b]));
    const bodyOrder = inline ? [...new Set(cards.flatMap(c=>c.ids.map(id=>byId.get(id)!.bodyUnit!)))].map(id=>({id,text:original.has(id)?undefined:byId.get(id)!.text,heading:cards.some(c=>c.title===id&&!c.fixed),align:original.has(id)?undefined:byId.get(id)!.align??undefined})) : undefined;
    return { ...source!, documentBase64: extraction!.documentBase64, sourceToken: extraction!.sourceToken,
      name, documentType, bodyOrder, blocks: blocks.filter(b=>original.has(b.id)).map(({ images, ...block }) => { void images; return block; }), fields: editFields, tables:tables.filter(t=>!inline||retained.has(t.afterBlockId)).map(({widths,heights,...t})=>({...t,columnWidths:widths??null,rowHeights:heights?.map(pxToTwips)??null})), additions:additions.filter(a=>!inline||retained.has(a.afterBlockId)), rows: rowAdds.map(({ order, ...row }) => ({ ...row, order })), layouts: layoutPayload(layouts), sampleValues: {}, manualContent: manual };
  }
  async function render(input: Omit<ReturnType<typeof payload>,"bodyOrder"|"rows"|"layouts"> & Partial<Pick<ReturnType<typeof payload>,"bodyOrder"|"rows"|"layouts">> = payload(), showPreview = true) {
    const version = revision.current; setBusy(true); invalidate(false);
    try {
      const result = await internalApi<{ pdfBase64: string; previewToken: string }>(`${endpoint}/${inline ? "editor-preview" : "preview"}`, "POST", inline ? { document:input, content:officeContent() } : input);
      if (revision.current !== version) return;
      setPreview({ url: URL.createObjectURL(wordBlob(result.pdfBase64, "application/pdf")), token: result.previewToken });
      setPreviewCurrent(true);
      if (inline && inline.receipt.current !== undefined) inline.receipt.current = result.previewToken;
      if (showPreview) setTab("preview");
    } catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  }
  /**
   * A draft's Word for OnlyOffice: the server fills in the draft's data and rebuilds the items table from its items. Bên A
   * lines written without placeholders get the chosen customer, as the block editor does (a saved draft: only what changed).
   */
  /** In OnlyOffice the items are typed in the Word items table: what the server read from it becomes the draft's items. */
  function takeItems(items: DraftItem[] | null, vatPercent: number) {
    if (!inline?.onItems) return;
    // null: the Word has no items table, which the draft is told too (no item is then required).
    if (!items) { inline.onItems(null); return; }
    ownItems.current = JSON.stringify(items) !== JSON.stringify(inline.content.items) || vatPercent !== inline.content.vatPercent;
    inline.onItems({ items, vatPercent });
  }
  async function openDraftOffice(ext: Extraction) {
    if (!inline) return;
    wordEdited.current = false;
    setBusy(true); setError("");
    try {
      const values = wordCustomerValues(ext.blocks, inline.content.fields, inline.content.partyType);
      const saved = draft && inline.saved ? wordCustomerValues(ext.blocks, inline.saved.fields, inline.saved.partyType) : null;
      const filled = ext.blocks.map(({ images, ...b }) => { void images; return values.has(b.id) && saved?.get(b.id) !== values.get(b.id) ? { ...b, text: values.get(b.id)! } : b; });
      const document = { fileName: "hop-dong.docx", base64: ext.documentBase64, documentBase64: ext.documentBase64, sourceToken: ext.sourceToken, name: ext.name,
        documentType: 1, blocks: filled, fields: [], tables: [], additions: [], sampleValues: {}, manualContent: true };
      const result = await internalApi<{ documentBase64: string; sourceToken: string; items: DraftItem[] | null; vatPercent: number }>(`${endpoint}/office-open`, "POST", { document, content: officeContent() });
      takeItems(result.items, result.vatPercent);
      setOffice({ id: Date.now(), fileName: "hop-dong.docx", base64: result.documentBase64, sourceToken: result.sourceToken, filledFor: draftData });
      // A new draft is saved with the file written here, so it is previewed before saving.
      if (!draft && inline.receipt.current === undefined) inline.receipt.current = null;
    } catch (e) { setOfficeFailed((e as Error).message); } finally { setBusy(false); }
  }
  function retryOffice() {
    setOfficeFailed("");
    if (office) setOffice({ ...office, id: Date.now() });
    else if (inline && extraction) void openDraftOffice(extraction);
  }
  /** Reads the document back from OnlyOffice and previews it: a draft through office-preview, a template through the same extract → preview path as an upload. */
  async function refreshFromOffice() {
    if (!office || !officeEditor.current) return;
    setBusy(true); setError("");
    try {
      const version = revision.current;
      const base64 = await officeEditor.current.getDocx();
      if (inline) {
        const result = await internalApi<{ pdfBase64: string; previewToken: string; items: DraftItem[] | null; vatPercent: number }>(`${endpoint}/office-preview`, "POST",
          { documentBase64: base64, sourceToken: office.sourceToken, content: officeContent() });
        if (revision.current !== version) return;
        setPreview({ url: URL.createObjectURL(wordBlob(result.pdfBase64, "application/pdf")), token: result.previewToken });
        setPreviewCurrent(true);
        // The token covers these items, so they go into the draft before it is kept.
        takeItems(result.items, result.vatPercent);
        if (inline.receipt.current !== undefined) inline.receipt.current = result.previewToken;
        return;
      }
      setBusy(false);
      await extract(new File([wordBlob(base64, "application/vnd.openxmlformats-officedocument.wordprocessingml.document")], office.fileName), true);
    } catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  }
  async function copyValue(key: string) {
    if (!key) return;
    try { await navigator.clipboard.writeText("{{" + key + "}}"); setCopied(key); }
    catch { setError("Trình duyệt không cho chép. Gõ tay {{" + key + "}} vào văn bản."); }
  }
  async function activate() {
    if (otherCategory || !preview || !previewCurrent || !confirmed) return;
    setBusy(true); setError("");
    try {
      const template = editTemplate
        ? await internalApi<TemplateDefinition>(`/template-library/${editTemplate.id}?stamp=${stamp}`, "PUT", { input: payload(), previewToken: preview.token })
        : await internalApi<TemplateDefinition>("/contract-templates/word/activate", "POST",
          { input: payload(), previewToken: preview.token, parentTemplateId: parent?.id ?? null, replaceTemplateId: replace?.id ?? null });
      if (format && formatChanged) await internalApi<ContractFormat>(`/contract-templates/${template.id}/format`, "PUT", format);
      onImported(template);
      setMessage((editTemplate ? "Đã lưu thay đổi mẫu " : replace ? "Đã thay file Word của mẫu " : "Đã kích hoạt mẫu ") + name + ".");
      closeEditor(); invalidate();
    } catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  }
  useEffect(() => {
    if (!editTemplate) return;
    let active = true;
    async function load(id: string) {
      setBusy(true);
      try {
        const { extraction: result, stamp, template } = await internalApi<{extraction: Extraction & {coreFields:{key:string}[]}; stamp:string; template:TemplateDefinition}>(`/template-library/${id}/editor`);
        const type = template.documentType ?? 1;
        if (!active) return;
        const original = {fileName:"template.docx", base64:result.documentBase64};
        const fields = template.fields.filter(f => !result.coreFields.some(core => core.key === f.key));
        const manualContent = template.manualWordContent ?? false;
        setStamp(stamp); setEditFields(fields); setManual(manualContent); setSource(original); setExtraction(result);
        setBlocks(result.blocks); setName(template.name); setDocumentType(type);
        setOffice({ id: Date.now(), fileName: "mau-van-ban.docx", base64: result.documentBase64 });
        await render({...original, documentBase64:result.documentBase64, sourceToken:result.sourceToken,
          name:template.name, documentType:type, blocks:result.blocks.map(({images,...b})=>b), fields, tables:[], additions:[],
          sampleValues:{}, manualContent}, false);
      } catch(e) { if (active) setError((e as Error).message); }
      finally { if (active) setBusy(false); }
    }
    void load(editTemplate.id);
    return () => {active=false;};
  }, [editTemplate?.id]);
  async function openEditor() {
    setOpen(true); setMessage("");
    if (!draft && !inline) return;
    setBusy(true); invalidate(false); setPreview(null); setTables([]); setAdditions([]); setRowAdds([]); setLayouts([]);
    try {
      const result = inline?.readOnly ? await internalApi<Extraction>(`${endpoint}/content`) : await internalApi<Extraction>(`${endpoint}/extract`, "POST", {});
      setCards(wordCards(result.blocks));
      setSource({fileName:"hop-dong.docx",base64:result.documentBase64});
      setExtraction(result); setName(editTemplate ? name : result.name); setBlocks(result.blocks); setDocumentType(1); setActive("");
      if (inline && !inline.readOnly && useOffice) await openDraftOffice(result);
      if (inline && !inline.readOnly) await render({fileName:"hop-dong.docx", base64:result.documentBase64, documentBase64:result.documentBase64, sourceToken:result.sourceToken, name:result.name, documentType:1, blocks:result.blocks.map(({images,...b}) => b), fields:[], tables:[], additions:[], sampleValues:{}, manualContent:true}, false);
    } catch(e) { setError((e as Error).message); } finally {setBusy(false);}
  }
  useEffect(() => { if (inline) void openEditor(); }, [endpoint]);
  const located = useRef<number | null>(null);
  useEffect(() => { if (!open || !locate?.location || busy || located.current === locate.request) return; const input = inputs.current[locate.location] ?? document.querySelector<HTMLElement>(`[data-word-ids~="${CSS.escape(locate.location)}"]`); if(input){input.scrollIntoView({block:"center"}); input.focus(); located.current=locate.request;} }, [open, busy, blocks, locate]);
  const activeBlock = blocks.find(b => b.id === active);
  function formatSelection(change: Pick<WordTextFormat, "bold" | "size">) {
    if (!activeBlock) return;
    const input = inputs.current[activeBlock.id];
    if (!input) return;
    const start = input.selectionStart;
    const end = input.selectionEnd;
    if (start === end) { setError("Bôi đen phần chữ cần định dạng trước."); return; }
    setBlocks(current => current.map(b => b.id === activeBlock.id
      ? { ...b, formatting: [...(b.formatting ?? []), { start, end, ...change }] } : b));
    invalidate();
    input.focus();
    input.setSelectionRange(start, end);
  }
  function setLayout(patch: Pick<Block, "align" | "pageBreak" | "dropImages">) {
    if (!activeBlock) return;
    setBlocks(current => current.map(b => b.id === activeBlock.id ? { ...b, ...patch } : b));
    invalidate();
  }
  function insertContractValue(key: string) {
    if (!activeBlock || !key) return;
    const input = inputs.current[activeBlock.id];
    const start = input?.selectionStart ?? activeBlock.text.length;
    const end = input?.selectionEnd ?? start;
    const text = activeBlock.text.slice(0, start) + "{{" + key + "}}" + activeBlock.text.slice(end);
    setBlocks(current => current.map(block => block.id === activeBlock.id ? withText(block, text) : block));
    invalidate();
    input?.focus();
  }
  const headings = blocks.filter(b => b.heading && b.text.trim());
  /** `at`: the block to insert after (the "+" under a clause); without it, the selected block. */
  function addTable(at?: unknown) {
    const base = typeof at === "string" ? blocks.find(b => b.id === at) : activeBlock;
    if (!base || !base.location.startsWith("Nội dung")) return;
    // Insert after the whole existing table when an original table cell is selected.
    const anchor = base.tableId == null ? base : blocks.filter(b => b.tableId === base.tableId).at(-1)!;
    setTables(old => [...old, {...createTable(anchor.id, tableRows, tableColumns), order:nextOrder()}]); invalidate();
  }
  function nextOrder() { return Math.max(0,...tables.map(t => t.order ?? 0),...additions.map(a => a.order)) + 1; }
  /** Where an image chosen from the "+" under a clause goes; null: after the selected block. */
  const imageAnchor = useRef<string | null>(null);
  function anchorId() {
    const base = imageAnchor.current ? blocks.find(b => b.id === imageAnchor.current) : activeBlock;
    return base?.tableId == null ? base?.id : blocks.filter(b => b.tableId === base.tableId).at(-1)?.id;
  }
  /** A new line right under `block`, in the same form (indent, numbering, font): "1.2 …" gets "1.3 ", "a) …" gets "b) ". */
  function addLineAfter(block: Block) {
    const text = block.text;
    const number = text.match(/^(\s*)((?:\d+\.)*)(\d+)([.)]?)(\s+)/u);
    const letter = text.match(/^(\s*)([a-zA-Z])([.)])(\s+)/u);
    const bullet = text.match(/^(\s*)([-–•+*])(\s+)/u);
    const start = number ? number[1] + number[2] + (Number(number[3]) + 1) + number[4] + " "
      : letter ? letter[1] + String.fromCharCode(letter[2].charCodeAt(0) + 1) + letter[3] + " "
      : bullet ? bullet[1] + bullet[2] + " " : "";
    setAdditions(old => [...old, { id: crypto.randomUUID(), afterBlockId: block.id, kind: "paragraph", title: "", text: start, widthCm: 12, align: "center", order: nextOrder() }]);
    invalidate();
  }
  /** A list of the clause titles, placed after the selected block (Mục lục). */
  function addContents() {
    const afterBlockId = anchorId(); if (!afterBlockId) return;
    const titles = blocks.filter(b => b.tableId == null && /^\s*(điều|chương|phụ\s+lục|mục)\s+[\dIVXLC]+/iu.test(b.text)).map(b => b.text.trim());
    setAdditions(old => [...old, { id: crypto.randomUUID(), afterBlockId, kind: "clause", title: "MỤC LỤC", text: titles.join("\n"), widthCm: 12, align: "center", order: nextOrder() }]); invalidate();
  }
  function addContent(kind: Exclude<AddedContent["kind"], "image">) {
    const afterBlockId = anchorId(); if (!afterBlockId) return;
    setAdditions(old => [...old,{id:crypto.randomUUID(),afterBlockId,kind,title:kind === "definition" ? "Định nghĩa" : kind === "appendix" ? "Phụ lục" : "",text:"",widthCm:12,align:"center",order:nextOrder()}]); invalidate();
  }
  async function addImage(file?: File) {
    const afterBlockId = anchorId(); if (!file || !afterBlockId) return;
    if (!["image/png","image/jpeg"].includes(file.type) || file.size > 5*1024*1024 || !file.size) {setError("Chọn ảnh PNG/JPEG, tối đa 5 MB.");return;}
    if (additions.reduce((size,item) => size + (item.imageBase64?.length ?? 0)*0.75, 0) + file.size > 10*1024*1024) {setError("Tổng ảnh chèn thêm tối đa 10 MB.");return;}
    setBusy(true); setError("");
    try {
      const base64 = await new Promise<string>((resolve,reject) => {const reader=new FileReader(); reader.onload=()=>resolve(String(reader.result).split(",")[1]); reader.onerror=()=>reject(new Error("Không đọc được ảnh.")); reader.readAsDataURL(file);});
      setAdditions(old => [...old,{id:crypto.randomUUID(),afterBlockId,kind:"image",title:"",text:"",imageBase64:base64,imageMime:file.type,widthCm:12,align:"center",order:nextOrder()}]); invalidate();
    } catch(e) {setError((e as Error).message);} finally {setBusy(false); imageAnchor.current = null; if(imageInput.current) imageInput.current.value="";}
  }
  const canInsert = !busy && !!activeBlock?.location.startsWith("Nội dung") && additions.length < 50;
  // The items table of the contract works like the old items box: its amount, VAT and total cells follow the items.
  const itemsTable = useMemo(() => {
    if (!inline || !extraction || draftOffice) return null;
    const kept = new Set(cards.flatMap(c => c.ids));
    // Rows and columns removed are not part of it (deleting the VAT row leaves no VAT row to fill).
    return readItemsTable(visibleBlocks(blocks.filter(b => kept.has(b.id)), layouts), rowAdds, inline.content.vatPercent, layouts);
  }, [inline?.content.vatPercent, extraction, cards, blocks, rowAdds, layouts, draftOffice]);
  useEffect(() => {
    if (!inline || inline.readOnly || !itemsTable) return;
    const blocksChange = blocks.some(b => itemsTable.cellText.has(b.id) && b.text !== itemsTable.cellText.get(b.id));
    const rowsChange = rowAdds.some(r => itemsTable.addedRowText.has(r.id) && JSON.stringify(r.cells) !== JSON.stringify(itemsTable.addedRowText.get(r.id)));
    if (blocksChange) setBlocks(current => current.map(b => itemsTable.cellText.has(b.id) ? { ...b, text: itemsTable.cellText.get(b.id)! } : b));
    if (rowsChange) setRowAdds(current => current.map(r => itemsTable.addedRowText.has(r.id) ? { ...r, cells: itemsTable.addedRowText.get(r.id)! } : r));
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
    add: (anchor: string, cells: number) => { setRowAdds(old => [...old, { id: crypto.randomUUID(), afterBlockId: anchor, cells: Array.from({ length: cells }, () => ""), order: Math.max(0, ...old.map(r => r.order)) + 1,
      ...(anchor === itemsTable?.wordsAnchor ? { words: true } : {}) }]); invalidate(); },
    change: (id: string, cells: string[]) => { setRowAdds(old => old.map(r => r.id === id ? { ...r, cells } : r)); invalidate(); },
    remove: (id: string) => { setRowAdds(old => old.filter(r => r.id !== id)); invalidate(); },
  };
  // The items table shows its total in words too: a row goes under its total row once (it can be removed).
  const wordsAdded = useRef(false);
  useEffect(() => {
    const anchor = itemsTable?.wordsAnchor;
    if (!inline || inline.readOnly || !anchor || wordsAdded.current) return;
    wordsAdded.current = true;
    const source = blocks.find(b => b.id === anchor);
    const cells = new Set(blocks.filter(b => b.tableId === source?.tableId && b.row === source?.row).map(b => b.cell)).size;
    if (cells) wordTableRows.add(anchor, cells);
  }, [itemsTable?.wordsAnchor]);
  const tableLayouts = {
    get: (tableId: number) => layouts.find(l => l.tableId === tableId),
    set: (layout: TableLayout) => { setLayouts(old => [...old.filter(l => l.tableId !== layout.tableId), layout]); invalidate(); },
  };
  function insertedAfter(block: Block) {
    return [...tables.filter(t => t.afterBlockId === block.id).map(t => ({order:t.order ?? 0,id:t.id,table:t,content:null})),
      ...additions.filter(a => a.afterBlockId === block.id).map(a => ({order:a.order,id:a.id,table:null,content:a}))]
      .sort((a,b) => a.order-b.order).map(item => <div key={item.id} className={styles.added}>{item.table ? <WordTableEditor table={item.table} disabled={busy}
        onChange={value => {setTables(old => old.map(t => t.id === value.id ? value : t)); invalidate();}}
        onDelete={() => {setTables(old => old.filter(t => t.id !== item.id)); invalidate();}}/> : <WordContentEditor value={item.content!} disabled={busy}
        onChange={value => {setAdditions(old => old.map(a => a.id === value.id ? value : a)); invalidate();}}
        onDelete={() => {setAdditions(old => old.filter(a => a.id !== item.id)); invalidate();}}/>}</div>);
  }
  /** Formatting and insert tools of the template editor, kept with the contract settings above the two panes. */
  const tools = extraction && <div className="grid gap-3">
        <span className={styles.selection}>Bôi đen chữ để chỉnh độ đậm và cỡ chữ. Chọn một đoạn để chèn nội dung.</span>
        <div className={styles.formatBar} role="group" aria-label="Định dạng chữ đã chọn">
          <Button type="button" variant="outline" disabled={busy || !activeBlock} onMouseDown={e => e.preventDefault()} onClick={() => formatSelection({ bold: true })}><strong>In đậm</strong></Button>
          <Button type="button" variant="outline" disabled={busy || !activeBlock} onMouseDown={e => e.preventDefault()} onClick={() => formatSelection({ bold: false })}>Bỏ đậm</Button>
          <label className={styles.toolField}>Cỡ chữ <select className={styles.select} disabled={busy || !activeBlock} value="" onChange={e => formatSelection({ size: Number(e.target.value) })}>
            <option value="" disabled>— pt</option>{[8,9,10,11,12,13,14,15,16,18,20,22,24,26,28,32,36,48,72].map(n => <option key={n} value={n}>{n} pt</option>)}
          </select></label>
          <label className={styles.toolField}>Căn lề <select className={styles.select} disabled={busy || !activeBlock} value={activeBlock?.align ?? ""} onChange={e => setLayout({ align: e.target.value as Block["align"] })}>
            <option value="" disabled>Theo file</option><option value="left">Trái</option><option value="center">Giữa</option><option value="right">Phải</option><option value="justify">Đều hai bên</option>
          </select></label>
          <label className={styles.toolField}><input type="checkbox" disabled={busy || !activeBlock || activeBlock.tableId != null} checked={!!activeBlock?.pageBreak} onChange={e => setLayout({ pageBreak: e.target.checked })}/> Bắt đầu trang mới</label>
          {!!activeBlock?.images?.length && !activeBlock.dropImages && <Button type="button" variant="outline" disabled={busy} onClick={() => setLayout({ dropImages: true })}>Xóa ảnh của đoạn</Button>}
        </div>
        {activeBlock?.formatting?.length ? <div className={styles.formatSample}><small>Định dạng đoạn đang chọn</small><p>{formattedText(activeBlock)}</p></div> : null}
        {documentType === 1 && <label>Điền từ hồ sơ <select disabled={busy || !activeBlock} value="" onChange={e => insertContractValue(e.target.value)}>
          <option value="">Chọn chữ trong Word rồi chọn giá trị</option>
          {CONTRACT_VALUES.map(([key, label]) => <option key={key} value={key}>{label}</option>)}
        </select></label>}
        <div className={styles.insertTools}>
          <select aria-label="Thêm mục sau vị trí chọn" className={styles.select} disabled={!canInsert} value="" onChange={e => {
            const kind = e.target.value;
            if (kind === "paragraph" || kind === "clause" || kind === "definition" || kind === "appendix") addContent(kind);
            else if (kind === "contents") addContents();
          }}>
            <option value="">Thêm mục</option>
            <option value="paragraph">Đoạn văn</option>
            <option value="clause">Điều khoản</option>
            <option value="definition">Định nghĩa</option>
            <option value="appendix">Phụ lục</option>
            <option value="contents">Mục lục</option>
          </select>
          <Button type="button" variant="outline" disabled={!canInsert} onClick={() => imageInput.current?.click()}>Chèn ảnh</Button>
          <input ref={imageInput} type="file" aria-label="Ảnh chèn thêm" accept="image/png,image/jpeg" hidden disabled={!canInsert} onChange={e => void addImage(e.target.files?.[0])}/>
        </div>
        <div className={styles.insertTools} role="group" aria-label="Chèn bảng">
          <label className={styles.toolField}>Hàng <NumberInput aria-label="Số hàng bảng mới" className={styles.tableDimension} min={1} max={50} value={tableRows} disabled={busy} onValueChange={v => setTableRows(Math.max(1, Math.min(50, v ?? 1)))}/></label>
          <label className={styles.toolField}>Cột <NumberInput aria-label="Số cột bảng mới" className={styles.tableDimension} min={1} max={12} value={tableColumns} disabled={busy} onValueChange={v => setTableColumns(Math.max(1, Math.min(12, v ?? 1)))}/></label>
          <Button type="button" variant="outline" disabled={busy || tables.length >= 20 || !activeBlock?.location.startsWith("Nội dung")} onClick={addTable}>Chèn bảng</Button>
        </div>
  </div>;
  const editor = <section className={styles.pane} aria-label="Khung chỉnh mẫu">
    <div className={styles.toolbar}>
      <strong>Chỉnh nội dung</strong>
      <select aria-label="Đi tới mục trong tài liệu" className={styles.select} value="" onChange={e => {
        const target = inputs.current[e.target.value]; target?.focus(); target?.scrollIntoView({ block: "center", behavior: "smooth" });
      }}><option value="">Đi tới mục…</option>{headings.map(b => <option value={b.id} key={b.id}>{b.text.slice(0, 100)}</option>)}</select>
    </div>
    <div className={styles.scroll}>
      {extraction ? <div className={styles.paper}><WordDocumentLayout blocks={blocks} layouts={tableLayouts}
        afterBlock={insertedAfter} renderBlock={block => <>
        {block.pageBreak && <div className={styles.pageBreak} role="separator" aria-label="Ngắt trang">Trang mới</div>}
        {!block.dropImages && block.images?.map((image,index) => <div key={index} style={{textAlign:block.align === "justify" ? undefined : block.align ?? undefined}}>
          {/* eslint-disable-next-line @next/next/no-img-element */}
          <img src={`data:${image.mime};base64,${image.base64}`} alt="Ảnh có sẵn trong mẫu Word" style={{maxWidth:"100%",height:"auto"}}/>
        </div>)}
        <textarea aria-label={block.text.trim().slice(0,60) || "Nội dung trống"} data-block-id={block.id}
          className={/^(Điều\s+\d|HỢP ĐỒNG|BIÊN BẢN|CỘNG HOÀ|CỘNG HÒA)/i.test(block.text.trim()) ? styles.heading : ""}
          ref={el => {inputs.current[block.id] = el;}} value={block.text} rows={1} maxLength={20000} disabled={busy} style={{textAlign:block.align ?? undefined}}
          onFocus={() => setActive(block.id)}
          onChange={e => {setBlocks(old => old.map(b => b.id === block.id ? withText(b, e.target.value) : b)); invalidate();}}/>
        {block.tableId == null && block.location.startsWith("Nội dung") && block.text.trim() && <button type="button" className={styles.lineAdd} disabled={busy}
          title="Thêm dòng bên dưới, cùng định dạng" aria-label={`Thêm dòng sau: ${block.text.trim().slice(0, 40)}`} onClick={() => addLineAfter(block)}>+</button>}
      </>}/></div> : <p className={styles.empty}>Chọn file Word để mở tài liệu.</p>}
    </div>
  </section>;
  // Bên A, dates… changed after the Word was filled: refilled by itself while nothing was typed in Word, else offered.
  const stale = draftOffice && !!office?.filledFor && office.filledFor !== draftData;
  useEffect(() => {
    if (!stale || busy || wordEdited.current || !extraction) return;
    // Waits for typing to pause: each refill reopens the document.
    const timer = setTimeout(() => void openDraftOffice(extraction), 1200);
    return () => clearTimeout(timer);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [stale, busy, draftData]);
  function refillDraftOffice() {
    if (!extraction || !window.confirm("Điền lại thông tin hợp đồng vào văn bản? Những gì đã sửa trong Word sẽ mất.")) return;
    invalidate();
    void openDraftOffice(extraction);
  }
  const officePane = office && <section className={styles.pane} aria-label="Khung soạn Word"
    style={inline ? fullScreen ? { position: "fixed", inset: 0, zIndex: 50, height: "100dvh", background: "var(--background)" } : { height: "80vh" } : undefined}>
    <div className={styles.toolbar}>
      <Button type="button" variant="outline" aria-pressed={fullScreen} onClick={() => setFull(value => !value)}>
        {fullScreen ? <><Minimize2 size={16}/>Thu nhỏ</> : <><Maximize2 size={16}/>Toàn màn hình</>}</Button>
      {/* A draft has no preview pane: the PDF a draft saves with is made from here, and opened from the link. */}
      {inline ? <>
        <Button type="button" variant="outline" disabled={busy || officeDown} onClick={() => void refreshFromOffice()}>Cập nhật bản xem trước</Button>
        <Button type="button" variant="outline" disabled={busy || !preview || !previewCurrent} onClick={() => setPreviewOpen(true)}>Xem trước</Button>
        <span className={styles.selection} role="status">{busy ? "Đang xử lý tài liệu…" : previewCurrent ? "Bản in đã cập nhật." : "Cập nhật bản xem trước trước khi lưu nháp."}</span>
      </> : <label className={styles.toolField}>Chép trường dữ liệu <select className={styles.select} disabled={busy} value="" onChange={e => void copyValue(e.target.value)}>
        <option value="">Chọn trường rồi Ctrl+V vào văn bản</option>
        {documentType === 1 && <optgroup label="Hợp đồng">{CONTRACT_VALUES.map(([key, label]) => <option key={key} value={key}>{label}</option>)}</optgroup>}
        <optgroup label="Các bên">{PARTY_VALUES.map(([key, label]) => <option key={key} value={key}>{label}</option>)}</optgroup>
        {editFields.length > 0 && <optgroup label="Trường riêng của mẫu">{editFields.map(f => <option key={f.key} value={f.key}>{f.label}</option>)}</optgroup>}
      </select></label>}
      {stale && !busy && wordEdited.current && <><span role="alert" className="text-amber-700">Thông tin hợp đồng đã đổi (Bên A, ngày…) sau khi bạn sửa trong Word.</span>
        <Button type="button" variant="outline" onClick={refillDraftOffice}>Điền lại dữ liệu</Button></>}
      {/* Only the result of copying a field is said here; the buttons speak for themselves. */}
      {!inline && <span className={styles.selection} role="status">{copied ? `Đã chép {{${copied}}}. Đặt con trỏ trong văn bản rồi nhấn Ctrl+V.` : ""}</span>}
    </div>
    {/* No padding and an exact box: OnlyOffice taller than its frame got scrolled inside it, hiding its own toolbar. */}
    <div className={styles.scroll} style={{ overflow: "hidden", padding: 0, position: "relative" }}>
      <div style={{ position: "absolute", inset: 0 }}>
        <OnlyOfficeEditor key={office.id} ref={officeEditor} fileName={office.fileName} base64={office.base64} onChange={() => { wordEdited.current = true; invalidate(); }} onError={setOfficeFailed}/>
      </div>
    </div>
  </section>;
  const officeDownPanel = <div role="alert" className="grid gap-2 rounded-md border border-red-300 bg-red-50 p-4 text-red-700">
    <strong>Không mở được trình soạn thảo Word (ONLYOFFICE).</strong>
    <span>{officeFailed} Máy chủ soạn thảo có thể chưa chạy. Nội dung chưa bị thay đổi; liên hệ quản trị hoặc thử lại sau.</span>
    <Button type="button" variant="outline" className="w-fit" disabled={busy} onClick={retryOffice}>Thử lại</Button>
  </div>;
  const editPane = officeDown ? <section className={styles.pane} aria-label="Khung soạn thảo">{officeDownPanel}</section> : useOffice && officePane ? officePane : editor;
  const previewPane = <section className={styles.pane} aria-label="Khung xem trước">
    <div className={styles.toolbar}><strong>Bản in từ Word</strong>
      {extraction && <Button type="button" variant="outline" disabled={busy || officeDown} onClick={() => void (useOffice && office ? refreshFromOffice() : render())}>Cập nhật bản xem trước</Button>}
      <p className={styles.selection} role="status">{busy ? "Đang xử lý tài liệu…" : previewCurrent ? "Bản in đã cập nhật." : extraction ? "Cập nhật bản xem trước để kiểm tra các thay đổi." : "Bố cục, ảnh và đường viền được lấy từ file Word."}</p>
    </div>
    <div className={styles.scroll}>
      {preview ? <><a href={preview.url} target="_blank" rel="noreferrer">Mở PDF</a><WordPdfViewer key={preview.url} url={preview.url}/></> : <p className={styles.empty}>{busy ? "Đang chuyển Word sang bản xem trước…" : extraction ? "Chưa có bản in. Bấm Cập nhật bản xem trước để thử lại." : "Chọn file Word để xem bản in tại đây."}</p>}
    </div>
  </section>;
  if (inline) return <>
    {partyWarnings.map(message => <p key={message} role="status">{message}</p>)}
    {error && <p role="alert">{error}</p>}
    {!extraction && !busy && <Button type="button" onClick={() => void openEditor()}>Tải lại nội dung Word</Button>}
    {busy && !extraction && <p role="status">Đang đọc nội dung Word…</p>}
    {draftOffice && extraction && (officePane || <p role="status">Đang chuẩn bị văn bản Word…</p>)}
    {officeDown && officeDownPanel}
    {!draftOffice && !officeDown && extraction && <WordClauseForm cards={cards} blocks={blocks} select={setActive} active={active} readOnly={inline.readOnly} busy={busy}
      font={inline.content.templateSnapshot?.printFormat?.wordOverrides?.includes("font") ? inline.content.templateSnapshot.printFormat.fontFamily : undefined}
      update={(next,values)=>{setCards(next);setBlocks(values);invalidate();}} anchors={new Set([...tables,...additions].map(a=>a.afterBlockId))}
      after={insertedAfter} table={addTable} image={(at?: string)=>{imageAnchor.current=at ?? null; imageInput.current?.click();}}
      signers={{ a: inline.content.fields.CUSTOMER_CONTACT_NAME || inline.content.fields.CUSTOMER_COMPANY, b: inline.content.fields.PROVIDER_REPRESENTATIVE_NAME }}
      rows={wordTableRows} layouts={tableLayouts} itemsTable={itemsTable && { tableId: itemsTable.tableId, anchors: itemsTable.wordsAnchor ? new Set([...itemsTable.itemAnchors, itemsTable.wordsAnchor]) : itemsTable.itemAnchors }}/>}
    <Dialog open={previewOpen && !!preview && previewCurrent} onOpenChange={setPreviewOpen}>
      <DialogContent style={{width:"90vw",maxWidth:"90vw",height:"92dvh",display:"flex",flexDirection:"column",overflow:"hidden"}}>
        <DialogHeader><DialogTitle>Xem trước hợp đồng</DialogTitle><DialogDescription>Bản in theo nội dung Word lần cập nhật gần nhất.</DialogDescription></DialogHeader>
        <div style={{flex:1,minHeight:0,overflow:"auto"}}>{preview && <WordPdfViewer key={preview.url} url={preview.url}/>}</div>
      </DialogContent>
    </Dialog>
    <input type="file" aria-label="Ảnh chèn thêm" ref={imageInput} hidden accept="image/png,image/jpeg" onChange={e=>void addImage(e.target.files?.[0])}/>
  </>;
  return <>
    {!editTemplate && (trigger ? trigger(() => void openEditor()) : <Button type="button" variant="outline" disabled={disabled} onClick={() => void openEditor()}>Tạo mẫu văn bản</Button>)}
    {message && !trigger && !editTemplate && <p role="status">{message}</p>}
    <Dialog open={open} onOpenChange={value => {if (busy) return; if (value) setOpen(true); else closeEditor();}}>
      <DialogContent className={styles.dialog} style={{width:"98vw",maxWidth:"98vw",height:"96dvh",display:"flex",overflow:"hidden"}} onInteractOutside={e => e.preventDefault()}
        onEscapeKeyDown={e => { if (fullScreen) { e.preventDefault(); setFull(false); } }}>
        <DialogHeader hidden={fullScreen}><DialogTitle>{editTemplate ? `Sửa nội dung mẫu · ${editTemplate.name}` : replace ? `Thay file Word · ${replace.name}` : parent ? `Tạo mẫu con cho ${parent.name}` : "Tạo mẫu văn bản"}</DialogTitle><DialogDescription>Bên trái soạn văn bản như Word (định dạng, bảng, ảnh, đánh số…). Bên phải xem bản in giữ bố cục của file Word.</DialogDescription></DialogHeader>
        <fieldset disabled={busy} className={styles.metadata} hidden={!!draft || fullScreen}>
          <label><span>File Word (.doc, .docx, tối đa 10 MB)<span className={styles.required} aria-hidden>*</span></span><Input type="file" accept=".doc,.docx" onChange={e => void extract(e.target.files?.[0])}/></label>
          {!editTemplate && <Button type="button" variant="outline" disabled={busy} onClick={() => void createBlank()}>Hoặc tạo văn bản trắng</Button>}
          <label><span>Tên mẫu<span className={styles.required} aria-hidden>*</span></span><Input value={name} maxLength={500} placeholder="Ví dụ: Hợp đồng cung cấp phần mềm 2026" onChange={e => {setName(e.target.value); invalidate();}}/></label>
          <label><span>Loại mẫu<span className={styles.required} aria-hidden>*</span></span><select className={styles.select} value={otherCategory ? "other" : documentType} onChange={e => {if (e.target.value === "other") setOtherCategory(true); else { setOtherCategory(false); setDocumentType(Number(e.target.value)); } invalidate();}}>
            {typeOptions(updatedCategories ?? categories, documentType).map(c => <option value={c.id} key={c.id} disabled={!!parent && c.id === 1}>{c.name}</option>)}
            <option value="other">Khác…</option>
          </select></label>
          {otherCategory && <div>
            <label>Tên loại văn bản<Input value={categoryName} maxLength={200} onChange={e => setCategoryName(e.target.value)}/></label>
            <Button type="button" disabled={!categoryName.trim()} onClick={() => void chooseCategory()}>Dùng loại này</Button>
          </div>}
        </fieldset>
        {/* OnlyOffice has its own formatting, fonts, margins and spacing; this block is for the fallback editor. */}
        {!(useOffice && office) && !officeDown && (extraction || format) && <details className="shrink-0 rounded-md border p-3">
          <summary className="cursor-pointer font-medium">Công cụ soạn thảo &amp; tham số hợp đồng (in đậm, cỡ chữ, căn lề, chèn mục, phông chữ, lề, khoảng cách){formatChanged ? " · tham số chưa lưu" : ""}</summary>
          {/* Scrolls inside, so opening it never pushes the two panes out of the dialog. */}
          <div className="mt-3 grid max-h-[40vh] gap-4 overflow-y-auto pr-2">
            {tools && <section aria-label="Công cụ soạn thảo" className="grid gap-2"><strong className="text-sm">Công cụ soạn thảo</strong>{tools}</section>}
            {format && <section aria-label="Thiết lập tham số hợp đồng" className="grid gap-2 border-t pt-3"><strong className="text-sm">Thiết lập tham số hợp đồng</strong>
              <ContractFormatPanel value={format} fonts={fonts} word={formatWord} name={name} templateId={formatTemplateId} disabled={busy}
                onChange={next => { setFormat(next); setFormatChanged(true); }}/>
              <p className="text-sm text-muted-foreground">Lưu cùng mẫu khi bấm kích hoạt hoặc lưu thay đổi.</p></section>}
          </div>
        </details>}
        <div className={styles.tabs} hidden={fullScreen}><Button type="button" variant={tab==="edit"?"default":"outline"} onClick={() => setTab("edit")}>Chỉnh mẫu</Button><Button type="button" variant={tab==="preview"?"default":"outline"} onClick={() => setTab("preview")}>Xem trước</Button></div>
        <div className={styles.workspace}>{mobile ? <><div className={styles.mobilePane} hidden={tab!=="edit"}>{editPane}</div><div className={styles.mobilePane} hidden={tab!=="preview"}>{previewPane}</div></> :
          <PanelGroup direction="horizontal"><Panel defaultSize={50} minSize={30}>{editPane}</Panel><PanelResizeHandle className={styles.handle} aria-label="Điều chỉnh chiều rộng hai khung" hidden={fullScreen}>⋮</PanelResizeHandle><Panel ref={previewPanel} collapsible collapsedSize={0} defaultSize={38} minSize={25} onExpand={() => setFull(false)}>{previewPane}</Panel></PanelGroup>}
        </div>
        {busy && <p role="status">Đang xử lý tài liệu…</p>}
        {error && <p role="alert" className="text-red-600">{error}</p>}
        <div className={styles.footer}>
          {preview && <label><input type="checkbox" checked={confirmed} disabled={busy || !previewCurrent} onChange={e => setConfirmed(e.target.checked)}/> Tôi đã kiểm tra nội dung và bố cục PDF đối chiếu.</label>}
          <Button type="button" variant="outline" disabled={busy} onClick={closeEditor}>Đóng</Button>
          <Button type="button" disabled={busy || otherCategory || !preview || !previewCurrent || !confirmed} onClick={() => void activate()}>{editTemplate ? "Lưu thay đổi" : "Kích hoạt mẫu"}</Button>
        </div>
      </DialogContent>
    </Dialog>
  </>;
}
