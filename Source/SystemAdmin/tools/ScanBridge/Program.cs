using NAPS2.Wia;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

internal static class Program
{
    // WIA 1.0 Automation compatibility properties exposed by the HP network drivers.
    const int Capabilities = 3086, Source = 3088, Pages = 3096, Intent = 6146;
    const int Feeder = 1, Glass = 2, Duplex = 4;
    const string Bmp = "{B96B3CAB-0728-11D3-9D7B-0000F81EF32E}";

    static string stage = "kết nối thiết bị";
    const int HandlingStatus = 3087, FeedReady = 1;
    const string NoPaper = "Khay ADF chưa báo có giấy. Nạp giấy vào khay trên rồi thử lại.";

    static bool? FeederReady(dynamic device)
    {
        try { return (Get(device, HandlingStatus) & FeedReady) != 0; }
        catch (COMException) { return null; } // Not all WIA drivers expose a sensor.
    }

    static string Id(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    static void Send(object value) => Console.Write(JsonSerializer.Serialize(value));
    static int Get(dynamic obj, int id) => (int)obj.Properties[id.ToString()].Value;
    static void Set(dynamic obj, int id, int value) => obj.Properties[id.ToString()].Value = value;

    // Leave room for the PDF objects under the 20 MiB upload cap.
    const int ImageBudget = 19 * 1024 * 1024;

    static long FitPages(List<byte[]> pages, int targetCount)
    {
        int perPage = ImageBudget / targetCount;
        for (int i = 0; i < pages.Count; i++)
        {
            if (pages[i].Length <= perPage) continue;
            using var input = new MemoryStream(pages[i]);
            using var original = Image.FromStream(input);
            int width = original.Width;
            while (pages[i].Length > perPage)
            {
                double scale = Math.Clamp(Math.Sqrt((double)perPage / pages[i].Length), 0.65, 0.9);
                width = Math.Max(1, (int)(width * scale));
                int height = Math.Max(1, (int)Math.Round((double)width * original.Height / original.Width));
                using var reduced = new Bitmap(original, width, height);
                using var output = new MemoryStream();
                reduced.Save(output, ImageFormat.Jpeg);
                pages[i] = output.ToArray();
            }
        }
        return pages.Sum(page => (long)page.Length);
    }

    [STAThread]
    static void Main(string[] args)
    {
        try
        {
            using var gate = new Mutex(false, @"Local\ConTrack.Wia");
            try { if (!gate.WaitOne(0)) throw new InvalidOperationException("Máy quét đang bận. Hãy đợi lượt quét hiện tại kết thúc."); }
            catch (AbandonedMutexException) { }
            try { Run(args); } finally { gate.ReleaseMutex(); }
        }
        catch (Exception e)
        {
            var message = (uint)e.HResult switch
            {
                0x80210002 => "Máy bị kẹt giấy. Kiểm tra khay nạp.",
                0x80210003 => NoPaper,
                0x80070057 => $"WIA báo tham số không hợp lệ khi {stage} (0x80070057). Kiểm tra nguồn giấy hoặc thử driver HP khác.",
                0x80210005 or 0x8021000A => "Không kết nối được máy quét. Kiểm tra nguồn và mạng.",
                0x80210006 or 0x8021000D => "Máy đang bận. Hãy đóng HP Scan rồi thử lại.",
                0x80210016 => "Đóng nắp máy quét rồi thử lại.",
                _ => e is InvalidOperationException ? e.Message : $"Driver WIA không thực hiện được yêu cầu (0x{e.HResult:X8}). Hãy thử một mặt, 300 DPI."
            };
            Send(new { error = message });
        }
    }

    static void Run(string[] args)
    {
        dynamic manager = Activator.CreateInstance(Type.GetTypeFromProgID("WIA.DeviceManager", true)!)!;
        var devices = new List<object>();
        foreach (dynamic info in manager.DeviceInfos)
        {
            if ((int)info.Type != 1) continue;
            string id = Id((string)info.DeviceID);
            string name = (string)info.Properties["Name"].Value;
            if (args is ["list"]) { devices.Add(new { id, name }); continue; }
            if (args.Length != 6 || args[1] != id) continue;
            dynamic device = info.Connect();
            int caps = Get(device, Capabilities);
            int source = args[2] switch { "glass" => Glass, "adf" => Feeder, "duplex" => Feeder | Duplex, _ => 0 };
            if (source == 0 || (caps & source) != source)
                throw new InvalidOperationException("Driver không hỗ trợ nguồn giấy đã chọn.");
            int dpi = args[3] switch { "200" => 200, "300" => 300, "600" => 600, _ => throw new ArgumentException() };
            int intent = args[4] switch { "color" => 1, "gray" => 2, "mono" => 4, _ => throw new ArgumentException() };
            int limit = int.Parse(args[5]);
            int maxPages = source == Glass ? 1 : source == Feeder ? 50 : 100;
            if (limit < 1 || limit > maxPages) throw new ArgumentException();
            if (args[0] is not ("scan" or "check")) throw new ArgumentException();
            if (source == (Feeder | Duplex))
            {
                RunDuplex(id, dpi, intent, limit, args[0] == "check");
                return;
            }
            stage = "chọn khay giấy";
            Set(device, Source, source);
            if ((Get(device, Source) & source) != source)
                throw new InvalidOperationException("Máy không nhận chế độ đã chọn. Thử driver khác.");
            if (source != Glass) Set(device, Pages, 1);
            dynamic item = device.Items[1];
            stage = "đặt màu và độ phân giải";
            Set(item, Intent, intent);
            Set(item, 6147, dpi);
            Set(item, 6148, dpi);
            stage = "đặt vùng quét A4";
            Set(item, 6149, 0);
            Set(item, 6150, 0);
            Set(item, 6151, Math.Min((int)item.Properties["6151"].SubTypeMax, (int)Math.Round(dpi * 210 / 25.4)));
            Set(item, 6152, Math.Min((int)item.Properties["6152"].SubTypeMax, (int)Math.Round(dpi * 297 / 25.4)));
            bool? feederReady = source == Glass ? null : FeederReady(device);
            if (args[0] == "check") { Send(new { name, caps, source, dpi, intent, feederReady }); return; }
            if (feederReady == false) throw new InvalidOperationException(NoPaper);
            if (args[0] != "scan") throw new ArgumentException();
            var pages = new List<byte[]>();
            string? warning = null;
            long bytes = 0;
            while (pages.Count < limit)
            {
                try
                {
                    stage = source == Glass ? "quét mặt kính" : "quét ADF một mặt";
                    dynamic image = item.Transfer(Bmp);
                    stage = "đọc ảnh từ máy quét";
                    int count = image.FrameCount;
                    if (count < 1 || count > limit - pages.Count)
                        throw new InvalidOperationException("Số trang driver trả về không hợp lệ. Hãy thử quét từng mặt.");
                    for (int i = 1; i <= count; i++)
                    {
                        if (count > 1) image.ActiveFrame = i;
                        using var input = new MemoryStream((byte[])image.FileData.BinaryData);
                        using var bitmap = Image.FromStream(input);
                        if (count > 1 && bitmap.FrameDimensionsList.Contains(FrameDimension.Page.Guid) && bitmap.GetFrameCount(FrameDimension.Page) >= i)
                            bitmap.SelectActiveFrame(FrameDimension.Page, i - 1);
                        using var output = new MemoryStream();
                        bitmap.Save(output, ImageFormat.Jpeg);
                        bytes += output.Length;
                        pages.Add(output.ToArray());
                        if (bytes > 36 * 1024 * 1024) bytes = FitPages(pages, limit);
                    }
                    if (source == Glass) break;
                    if (FeederReady(device) == false) break;
                    if (pages.Count >= limit) warning = "Đã đạt giới hạn trang. Kiểm tra giấy còn lại trong khay.";
                }
                catch (COMException ex) when (pages.Count > 0 && (uint)ex.HResult == 0x80210003) { break; }
                catch (Exception) when (pages.Count > 0)
                {
                    warning = "Quét bị gián đoạn. Kiểm tra số trang và thứ tự trước khi lưu.";
                    break;
                }
            }
            if (bytes > ImageBudget) FitPages(pages, pages.Count);
            Send(new { pages, warning });
            return;
        }
        if (args is ["list"]) Send(new { devices });
        else throw new InvalidOperationException("Không tìm thấy máy quét. Hãy tải lại danh sách thiết bị.");
    }

    // The automation API returns only one ImageFile. WIA 2.0 sends one stream per side.
    static void RunDuplex(string id, int dpi, int intent, int limit, bool check)
    {
        if (limit < 2 || limit % 2 != 0) throw new ArgumentException();
        using var manager = new NAPS2.Wia.WiaDeviceManager();
        foreach (var info in manager.GetDeviceInfos())
        {
            using var descriptor = info;
            string deviceId = (string)info.Properties[2].Value;
            if (Id(deviceId) != id) continue;
            string name = (string)info.Properties[7].Value;
            using var device = manager.FindDevice(deviceId);
            using var feeder = device.FindSubItem("Feeder")
                ?? throw new InvalidOperationException("Không tìm thấy khay ADF. Hãy chọn driver HP (NET).");
            stage = "cấu hình hai mặt";
            feeder.SetProperty(Source, WiaPropertyValue.DUPLEX);
            feeder.SetProperty(Intent, intent);
            feeder.SetProperty(6147, dpi);
            feeder.SetProperty(6148, dpi);
            feeder.SetProperty(6151, (int)Math.Round(dpi * 210 / 25.4));
            feeder.SetProperty(6152, (int)Math.Round(dpi * 297 / 25.4));
            // WIA_IPS_PAGES counts sides. ALL_PAGES lets the driver feed the stack
            // without a sensor check between two sheets.
            const int AllPages = 0;
            int batchSize;
            try
            {
                feeder.SetProperty(Pages, AllPages);
                batchSize = (int)feeder.Properties[Pages].Value;
            }
            catch (WiaException ex) when (ex.ErrorCode == 0x80070057)
            {
                batchSize = 2;
            }
            if (batchSize != AllPages)
            {
                feeder.SetProperty(Pages, 2);
                batchSize = (int)feeder.Properties[Pages].Value;
                if (batchSize != 2) throw new InvalidOperationException("Driver không nhận số mặt cần quét.");
            }
            if (((int)feeder.Properties[Source].Value & Duplex) == 0)
                throw new InvalidOperationException("Máy chưa nhận thiết lập hai mặt. Thử driver HP (NET).");
            bool Ready() => ((int)device.Properties[HandlingStatus].Value & FeedReady) != 0;
            bool feederReady = Ready();
            if (check) { Send(new { name, source = Feeder | Duplex, dpi, intent, feederReady, batchSize }); return; }
            if (!feederReady) throw new InvalidOperationException(NoPaper);
            var pages = new List<byte[]>();
            string? warning = null;
            long bytes = 0;
            while (pages.Count < limit)
            {
                try
                {
                    int before = pages.Count;
                    stage = "quét ADF hai mặt";
                    using var transfer = feeder.StartTransfer();
                    transfer.PageScanned += (_, e) =>
                    {
                        using var input = e.Stream;
                        if (pages.Count >= limit) { transfer.Cancel(); return; }
                        if (input.CanSeek) input.Position = 0;
                        using var bitmap = Image.FromStream(input);
                        using var output = new MemoryStream();
                        bitmap.Save(output, ImageFormat.Jpeg);
                        bytes += output.Length;
                        pages.Add(output.ToArray());
                        if (bytes > 36 * 1024 * 1024) bytes = FitPages(pages, limit);
                        if (pages.Count == limit)
                        {
                            warning = "Đã đạt giới hạn trang. Kiểm tra giấy còn lại trong khay.";
                            transfer.Cancel();
                        }
                    };
                    try { transfer.Download(); }
                    catch (WiaException ex) when (ex.ErrorCode == 0x80210003 && pages.Count > 0)
                    {
                        // Some drivers signal an empty feeder at the end of a successful batch.
                        if (pages.Count % 2 != 0) warning = "Thiếu mặt sau của tờ cuối. Kiểm tra trước khi lưu.";
                        break;
                    }
                    if (warning != null) break;
                    if (pages.Count == before || (pages.Count - before) % 2 != 0)
                    {
                        warning = "Máy không trả đủ hai mặt. Kiểm tra các trang trước khi lưu.";
                        break;
                    }
                    // A few drivers still end a transfer after one pair. Allow the
                    // feeder sensor to settle before deciding there is no next sheet.
                    for (int retry = 0; retry < 8 && !Ready(); retry++) Thread.Sleep(250);
                    if (!Ready()) break;
                }
                catch (Exception ex) when (pages.Count > 0)
                {
                    uint code = ex is WiaException wia ? wia.ErrorCode : (uint)ex.HResult;
                    warning ??= $"Quét dừng sau {pages.Count} mặt (0x{code:X8}). Kiểm tra giấy còn lại trong khay.";
                    break;
                }
            }
            if (pages.Count == 0) throw new InvalidOperationException(warning ?? NoPaper);
            if (bytes > ImageBudget) FitPages(pages, pages.Count);
            Send(new { pages, warning });
            return;
        }
        throw new InvalidOperationException("Không tìm thấy máy quét WIA 2.0. Chọn lại driver HP (NET).");
    }
}
