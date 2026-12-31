"use client";

import { useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import {
  ArrowLeft,
  BellRing,
  CheckCircle2,
  FileText,
  Headset,
  HelpCircle,
  ImagePlus,
  Loader2,
  Mail,
  PhoneCall,
  Send,
  Trash2,
  Wrench,
  ZoomIn,
} from "lucide-react";
import { toast } from "@/components/ui/sonner";

import {
  Card,
  CardContent,
  CardHeader,
  CardTitle,
} from "@/components/ui/card";
import { Input } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import { Textarea } from "@/components/ui/textarea";
import { internalStyles as ui } from "@/components/internal/internal-theme";
import ImageViewer from "@/components/portal/image-viewer";
import PortalHeader from "@/components/portal/portal-header";
import s from "@/components/internal/workspace.module.css";
import { cn } from "@/lib/utils";
import {
  customerTicketApi,
  SupportServiceItemDto,
  TicketPriority,
} from "@/services/portal-ticket-api";

const DEPARTMENTS = [
  {
    id: 2,
    code: "Phòng Kỹ Thuật & Hỗ Trợ",
    title: "Phòng Kỹ Thuật & Hỗ Trợ",
    desc: "Hướng dẫn & xử lý sự cố phần mềm, ký số điện tử",
    icon: Wrench,
  },
  {
    id: 5,
    code: "Phòng Hành Chính - Pháp Chế",
    title: "Phòng Hành Chính - Pháp Chế",
    desc: "Chính sách dịch vụ, tài khoản, hồ sơ pháp lý hợp đồng",
    icon: HelpCircle,
  },
];

interface AttachedImageItem {
  name: string;
  dataUrl: string;
}

function readImageAsDataUrl(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => {
      const result = typeof reader.result === "string" ? reader.result : "";
      if (!result) {
        reject(new Error("Empty image"));
        return;
      }
      const img = new window.Image();
      img.onload = () => {
        const maxDim = 1600;
        let { width, height } = img;
        if (width > maxDim || height > maxDim) {
          if (width > height) {
            height = Math.round((height * maxDim) / width);
            width = maxDim;
          } else {
            width = Math.round((width * maxDim) / height);
            height = maxDim;
          }
          const canvas = document.createElement("canvas");
          canvas.width = width;
          canvas.height = height;
          const ctx = canvas.getContext("2d");
          if (ctx) {
            ctx.drawImage(img, 0, 0, width, height);
            resolve(canvas.toDataURL("image/jpeg", 0.88));
            return;
          }
        }
        resolve(result);
      };
      img.onerror = () => resolve(result);
      img.src = result;
    };
    reader.onerror = () => reject(new Error("Failed to read file"));
    reader.readAsDataURL(file);
  });
}

export default function CreateSupportTicketPage() {
  const router = useRouter();
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const [services, setServices] = useState<SupportServiceItemDto[]>([]);
  const [selectedServiceId, setSelectedServiceId] = useState<string>("");
  const [selectedDepartment, setSelectedDepartment] = useState(
    DEPARTMENTS[0].code,
  );
  const [subject, setSubject] = useState("");
  const [description, setDescription] = useState("");
  const [images, setImages] = useState<AttachedImageItem[]>([]);
  const [previewImage, setPreviewImage] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  useEffect(() => {
    let active = true;
    customerTicketApi.getServices().then((list) => {
      if (!active) return;
      setServices(list);
      if (list.length > 0) {
        setSelectedServiceId(String(list[0].serviceId));
      }
    });
    return () => {
      active = false;
    };
  }, []);

  const processImageFiles = async (fileList: File[]) => {
    const validImages = fileList.filter((f) => f.type.startsWith("image/"));
    if (validImages.length < fileList.length) {
      toast.warning(
        "Chỉ hỗ trợ gửi hình ảnh (PNG, JPG, JPEG, WEBP, GIF), không hỗ trợ gửi tệp tài liệu khác.",
      );
    }
    if (validImages.length === 0) return;

    const loaded: AttachedImageItem[] = [];
    for (const file of validImages) {
      try {
        const dataUrl = await readImageAsDataUrl(file);
        loaded.push({ name: file.name, dataUrl });
      } catch {
        toast.error(`Không thể đọc ảnh ${file.name}`);
      }
    }

    setImages((prev) => {
      const merged = [...prev, ...loaded];
      if (merged.length > 3) {
        toast.warning("Chỉ được đính kèm tối đa 3 hình ảnh minh họa.");
        return merged.slice(0, 3);
      }
      return merged;
    });
  };

  const handleSelectFiles = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const files = e.target.files;
    if (!files || files.length === 0) return;
    await processImageFiles(Array.from(files));
    e.target.value = "";
  };

  const handlePasteImages = async (
    e: React.ClipboardEvent<HTMLTextAreaElement>,
  ) => {
    const items = e.clipboardData?.items;
    if (!items) return;
    const pastedFiles: File[] = [];
    for (let i = 0; i < items.length; i++) {
      if (items[i].type.startsWith("image/")) {
        const f = items[i].getAsFile();
        if (f) pastedFiles.push(f);
      }
    }
    if (pastedFiles.length > 0) {
      await processImageFiles(pastedFiles);
      toast.success("Đã dán hình ảnh từ bộ nhớ tạm!");
    }
  };

  const handleSubmit = async (e?: React.FormEvent) => {
    e?.preventDefault();
    if (!selectedServiceId) {
      toast.error("Vui lòng chọn dịch vụ cần hỗ trợ");
      return;
    }
    if (!subject.trim()) {
      toast.error("Vui lòng nhập tiêu đề yêu cầu hỗ trợ");
      return;
    }
    if (!description.trim()) {
      toast.error("Vui lòng nhập nội dung câu hỏi / mô tả chi tiết");
      return;
    }

    const deptObj =
      DEPARTMENTS.find((d) => d.code === selectedDepartment) ?? DEPARTMENTS[0];
    const svcObj = services.find(
      (s) => String(s.serviceId) === selectedServiceId,
    );

    setSubmitting(true);
    try {
      const created = await customerTicketApi.create({
        subject: subject.trim(),
        description: description.trim(),
        priority: TicketPriority.Medium,
        departmentId: deptObj.id,
        department: deptObj.code,
        serviceId: svcObj ? svcObj.serviceId : Number(selectedServiceId),
        serviceName: svcObj?.serviceName ?? "Dịch vụ chung",
        module: svcObj?.serviceName ?? "Dịch vụ chung",
        attachmentNames: images.map((img) => img.name),
        attachmentUrls: images.map((img) => img.dataUrl),
      });

      toast.success(
        `Đã gửi yêu cầu hỗ trợ ${created.ticketCode} thành công.`,
      );
      router.push(`/portal/support/${created.ticketSupportId}`);
    } catch (e) {
      toast.error(e instanceof Error ? e.message : "Không thể gửi yêu cầu hỗ trợ. Vui lòng thử lại.");
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <>
      <PortalHeader loadName />

      <div className={`${s.page} space-y-6`}>
        <div>
          <Link href="/portal/support" className={s.signingBack}><ArrowLeft size={16}/> Yêu cầu hỗ trợ</Link>
          <div className={s.titleRow} style={{ marginBottom: 0 }}><div><span className={s.eyebrow}>Cổng khách hàng</span><h1>Gửi yêu cầu hỗ trợ</h1></div></div>
        </div>

        <form
          onSubmit={handleSubmit}
          className="grid grid-cols-1 items-start gap-6 lg:grid-cols-12"
        >
          <div className="space-y-6 lg:col-span-7 xl:col-span-8">
            <Card className="border-border shadow-sm">
              <CardHeader className="border-b pb-4">
                <div className="flex items-center justify-between">
                  <div className="flex items-center gap-2.5">
                    <div className="flex size-9 items-center justify-center rounded-lg bg-primary/10 text-primary">
                      <Headset className="size-5" />
                    </div>
                    <div>
                      <CardTitle className="text-base font-semibold">
                        Dịch vụ & Phòng ban tiếp nhận
                      </CardTitle>
                    </div>
                  </div>
                </div>
              </CardHeader>
              <CardContent className="space-y-5 pt-5">
                <div className="space-y-1.5">
                  <Label className="text-xs font-medium">
                    Chọn dịch vụ cần hỗ trợ{" "}
                    <span className="text-destructive">*</span>
                  </Label>
                  <Select
                    value={selectedServiceId}
                    onValueChange={setSelectedServiceId}
                  >
                    <SelectTrigger className="h-10 w-full bg-card">
                      <SelectValue placeholder="Chọn dịch vụ cần hỗ trợ" />
                    </SelectTrigger>
                    <SelectContent>
                      {services.map((svc) => (
                        <SelectItem
                          key={svc.serviceId}
                          value={String(svc.serviceId)}
                        >
                          {svc.serviceName}
                          {svc.serviceCode ? ` (${svc.serviceCode})` : ""}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                </div>

                <div className="space-y-2">
                  <Label className="text-xs font-medium">
                    Phòng ban tiếp nhận xử lý{" "}
                    <span className="text-destructive">*</span>
                  </Label>
                  <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                    {DEPARTMENTS.map((dept) => {
                      const Icon = dept.icon;
                      const active = selectedDepartment === dept.code;
                      return (
                        <button
                          key={dept.code}
                          type="button"
                          onClick={() => setSelectedDepartment(dept.code)}
                          className={cn(
                            "flex items-start gap-3 rounded-xl border p-3.5 text-left transition-colors",
                            active
                              ? "border-primary bg-primary/5 ring-1 ring-primary"
                              : "border-border bg-card hover:bg-secondary/40",
                          )}
                        >
                          <div
                            className={cn(
                              "mt-0.5 flex size-9 shrink-0 items-center justify-center rounded-lg",
                              active
                                ? "bg-primary text-primary-foreground"
                                : "bg-secondary text-muted-foreground",
                            )}
                          >
                            <Icon className="size-4" />
                          </div>
                          <div className="min-w-0">
                            <p className="text-sm font-semibold text-foreground">
                              {dept.title}
                            </p>
                            <p className="mt-0.5 text-xs text-muted-foreground line-clamp-2">
                              {dept.desc}
                            </p>
                          </div>
                        </button>
                      );
                    })}
                  </div>
                </div>
              </CardContent>
            </Card>

            <Card className="border-border shadow-sm">
              <CardHeader className="border-b pb-4">
                <div className="flex items-center justify-between">
                  <div className="flex items-center gap-2.5">
                    <div className="flex size-9 items-center justify-center rounded-lg bg-primary/10 text-primary">
                      <FileText className="size-5" />
                    </div>
                    <div>
                      <CardTitle className="text-base font-semibold">
                        Nội dung yêu cầu
                      </CardTitle>
                    </div>
                  </div>
                </div>
              </CardHeader>
              <CardContent className="space-y-4 pt-5">
                <div className="space-y-1.5">
                  <Label
                    htmlFor="ticket-subject"
                    className="text-xs font-medium"
                  >
                    Tiêu đề yêu cầu <span className="text-destructive">*</span>
                  </Label>
                  <Input
                    id="ticket-subject"
                    maxLength={200}
                    value={subject}
                    onChange={(e) => setSubject(e.target.value)}
                    placeholder="Tóm tắt vấn đề"
                    className="h-10"
                  />
                </div>

                <div className="space-y-1.5">
                  <div className="flex items-center justify-between">
                    <Label
                      htmlFor="ticket-description"
                      className="text-xs font-medium"
                    >
                      Nội dung{" "}
                      <span className="text-destructive">*</span>
                    </Label>
                    <span className="text-xs tabular-nums text-muted-foreground">
                      {description.length}/4000
                    </span>
                  </div>
                  <Textarea
                    id="ticket-description"
                    rows={8}
                    maxLength={4000}
                    value={description}
                    onChange={(e) => setDescription(e.target.value)}
                    onPaste={handlePasteImages}
                    placeholder="Mô tả vấn đề. Dán ảnh bằng Ctrl+V"
                    className="min-h-[200px] resize-y text-sm leading-relaxed"
                  />
                </div>

                <div className="space-y-3 pt-1">
                  <Label className="text-xs font-medium">
                    Hình ảnh minh họa (tối đa 3 ảnh)
                  </Label>
                  <input
                    ref={fileInputRef}
                    type="file"
                    multiple
                    accept="image/png,image/jpeg,image/jpg,image/webp,image/gif"
                    className="hidden"
                    onChange={handleSelectFiles}
                  />
                  <div
                    onClick={() => fileInputRef.current?.click()}
                    className="flex cursor-pointer flex-col items-center justify-center rounded-xl border border-dashed border-border bg-secondary/20 px-4 py-5 text-center transition-colors hover:bg-secondary/40"
                  >
                    <ImagePlus className="size-6 text-primary" />
                    <p className="mt-1.5 text-xs font-medium text-foreground">
                      Nhấn để chọn ảnh minh họa ({images.length}/3)
                    </p>
                    <p className="mt-0.5 text-xs text-muted-foreground">
                      PNG, JPG, WEBP hoặc GIF
                    </p>
                  </div>

                  {images.length > 0 && (
                    <div className="grid grid-cols-2 gap-3 pt-1 sm:grid-cols-3">
                      {images.map((img, idx) => (
                        <div
                          key={`${img.name}-${idx}`}
                          className="group relative overflow-hidden rounded-xl border border-border bg-muted/30 shadow-xs"
                        >
                          <button
                            type="button"
                            onClick={() => {
                              setPreviewImage(img.dataUrl);
                            }}
                            className="relative block h-36 w-full cursor-zoom-in overflow-hidden bg-slate-950/5"
                            title="Bấm vào để xem ảnh phóng to"
                          >
                            <img
                              src={img.dataUrl}
                              alt={img.name}
                              className="h-full w-full object-cover transition-transform duration-200 group-hover:scale-105"
                            />
                            <span className="absolute inset-0 flex items-center justify-center bg-black/30 opacity-0 transition-opacity group-hover:opacity-100">
                              <span className="inline-flex items-center gap-1 rounded-full bg-black/75 px-2.5 py-1 text-xs font-medium text-white">
                                <ZoomIn className="size-3.5" />
                                Xem ảnh to
                              </span>
                            </span>
                          </button>

                          <button
                            type="button"
                            onClick={() =>
                              setImages((prev) =>
                                prev.filter((_, i) => i !== idx),
                              )
                            }
                            className="absolute top-2 right-2 flex size-7 items-center justify-center rounded-full bg-black/70 text-white transition-colors hover:bg-rose-600"
                            title="Xóa ảnh này"
                            aria-label={`Xóa ảnh ${img.name}`}
                          >
                            <Trash2 className="size-3.5" />
                          </button>
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              </CardContent>
            </Card>
            <div className="flex flex-wrap justify-end gap-3">
              <Link href="/portal/support" className={ui.secondaryButton}>Hủy</Link>
              <button type="submit" className={ui.primaryButton} disabled={submitting}>
                {submitting ? <Loader2 className="size-4 animate-spin"/> : <Send size={16}/>}{submitting ? "Đang gửi…" : "Gửi yêu cầu"}
              </button>
            </div>
          </div>

          <div className="space-y-6 lg:col-span-5 xl:col-span-4 lg:sticky lg:top-6">
            <Card className="border-border shadow-sm">
              <CardHeader className="border-b pb-4">
                <div className="flex items-center gap-2.5">
                  <div className="flex size-9 items-center justify-center rounded-lg bg-primary/10 text-primary">
                    <BellRing className="size-5" />
                  </div>
                  <div>
                    <CardTitle className="text-base font-semibold">
                      Quy trình tiếp nhận & xử lý
                    </CardTitle>
                  </div>
                </div>
              </CardHeader>
              <CardContent className="space-y-3.5 pt-4 text-xs text-muted-foreground">
                <div className="flex items-start gap-2.5">
                  <CheckCircle2 className="mt-0.5 size-4 shrink-0 text-primary" />
                  <p>
                    <span className="font-semibold text-foreground">
                      1. Gửi đúng Trưởng bộ phận:
                    </span>{" "}
                    Phiếu yêu cầu được chuyển thẳng tới Trưởng phòng của bộ phận
                    bạn đã chọn.
                  </p>
                </div>
                <div className="flex items-start gap-2.5">
                  <CheckCircle2 className="mt-0.5 size-4 shrink-0 text-primary" />
                  <p>
                    <span className="font-semibold text-foreground">
                      2. Xử lý trực tiếp hoặc Phân công:
                    </span>{" "}
                    Trưởng phòng có thể trực tiếp xử lý ngay hoặc phân công kèm
                    độ ưu tiên cho chuyên viên trong phòng.
                  </p>
                </div>
                <div className="flex items-start gap-2.5">
                  <CheckCircle2 className="mt-0.5 size-4 shrink-0 text-primary" />
                  <p>
                    <span className="font-semibold text-foreground">
                      3. Nhận kết quả:
                    </span>{" "}
                    Kết quả được gửi qua thông báo và email. Nếu vấn đề chưa được
                    giải quyết, bạn có thể mở lại yêu cầu trong trang chi tiết.
                  </p>
                </div>
              </CardContent>
            </Card>

            <Card className="border-border shadow-sm">
              <CardHeader className="border-b pb-3">
                <CardTitle className="text-sm font-semibold">
                  Kênh liên hệ trực tiếp
                </CardTitle>
              </CardHeader>
              <CardContent className="space-y-3 pt-4 text-xs">
                <div className="flex items-center gap-2.5 text-muted-foreground">
                  <PhoneCall className="size-4 text-primary" />
                  <span>Hotline hỗ trợ: <a href="tel:+842435573636" className="font-medium text-foreground hover:underline">024 3557.3636</a></span>
                </div>
                <div className="flex items-center gap-2.5 text-muted-foreground">
                  <Mail className="size-4 text-primary" />
                  <span>Email: <a href="mailto:support@dtctech.vn" className="font-medium text-foreground hover:underline">support@dtctech.vn</a></span>
                </div>
              </CardContent>
            </Card>
          </div>
        </form>
      </div>

      <ImageViewer url={previewImage} onClose={() => setPreviewImage(null)}/>
    </>
  );
}
