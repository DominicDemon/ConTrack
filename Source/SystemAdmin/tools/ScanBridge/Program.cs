using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NAPS2.Wia;

internal static class Program
{
    // WIA 1.0 Automation compatibility properties exposed by the HP network drivers.
    const int Capabilities = 3086,
        Source = 3088,
        Pages = 3096,
        Intent = 6146;
    const int Feeder = 1,
        Glass = 2,
        Duplex = 4;
    const string Bmp = "{B96B3CAB-0728-11D3-9D7B-0000F81EF32E}";

    static string stage = "kết nối thiết bị";
    const int HandlingStatus = 3087,
        FeedReady = 1;
    const uint Busy = 0x80210006,
        GeneralError = 0x80210001;
    const string NoPaper = "Khay ADF chưa báo có giấy. Nạp giấy vào khay trên rồi thử lại.";

    static string Id(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    static void Send(object value) => PageSender.Send(value);

    // "stop" on the input, or the web server closing it, ends the scan after the sheet being fed.
    static volatile bool stop;

    static void ListenForStop() =>
        new Thread(() =>
        {
            while (Console.In.ReadLine() is { } line && line != "stop") { }
            stop = true;
        })
        {
            IsBackground = true,
        }.Start();

    static int Get(dynamic obj, int id) => (int)obj.Properties[id.ToString()].Value;

    static void Set(dynamic obj, int id, int value) => obj.Properties[id.ToString()].Value = value;

    [STAThread]
    static void Main(string[] args)
    {
        try
        {
            using var gate = new Mutex(false, @"Local\ConTrack.Wia");
            try
            {
                if (!gate.WaitOne(10_000))
                    throw new InvalidOperationException("Máy quét đang bận. Hãy đợi lượt quét hiện tại kết thúc.");
            }
            catch (AbandonedMutexException) { }
            try
            {
                Run(args);
            }
            finally
            {
                gate.ReleaseMutex();
            }
        }
        catch (Exception e)
        {
            uint code = e is WiaException wia ? wia.ErrorCode : (uint)e.HResult;
            var message = code switch
            {
                0x80210002 => "Máy bị kẹt giấy. Kiểm tra khay nạp.",
                0x80210003 => NoPaper,
                0x80070057 => $"WIA báo tham số không hợp lệ khi {stage} (0x80070057). Kiểm tra nguồn giấy hoặc thử driver HP khác.",
                0x80210005 or 0x8021000A => "Không kết nối được máy quét. Kiểm tra nguồn và mạng.",
                0x80210006 or 0x8021000D => "Máy đang bận. Hãy đóng HP Scan rồi thử lại.",
                0x80210016 => "Đóng nắp máy quét rồi thử lại.",
                _ => e is InvalidOperationException
                    ? e.Message
                    : $"Driver WIA không thực hiện được yêu cầu (0x{code:X8}). Hãy thử một mặt, 300 DPI.",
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
            if ((int)info.Type != 1)
                continue;
            string id = Id((string)info.DeviceID);
            string name = (string)info.Properties["Name"].Value;
            if (args is ["list"])
            {
                string? port = null;
                try
                {
                    port = info.Properties["Port"].Value as string;
                }
                catch (COMException) { }
                var wsd = port?.StartsWith("urn:uuid:", StringComparison.OrdinalIgnoreCase) == true;
                devices.Add(
                    new
                    {
                        id,
                        name,
                        wsd,
                    }
                );
                continue;
            }
            if (args.Length != 6 || args[1] != id)
                continue;
            dynamic device = info.Connect();
            int caps = Get(device, Capabilities);
            int source = args[2] switch
            {
                "glass" => Glass,
                "adf" => Feeder,
                "duplex" => Feeder | Duplex,
                _ => 0,
            };
            if (source == 0 || (caps & source) != source)
                throw new InvalidOperationException("Driver không hỗ trợ nguồn giấy đã chọn.");
            int dpi = args[3] switch
            {
                "200" => 200,
                "300" => 300,
                "600" => 600,
                _ => throw new ArgumentException(),
            };
            int intent = args[4] switch
            {
                "color" => 1,
                "gray" => 2,
                "mono" => 4,
                _ => throw new ArgumentException(),
            };
            int limit = int.Parse(args[5]);
            int maxPages =
                source == Glass ? 1
                : source == Feeder ? 50
                : 100;
            if (limit < 1 || limit > maxPages)
                throw new ArgumentException();
            if (args[0] is not ("scan" or "check"))
                throw new ArgumentException();
            if (source != Glass)
            {
                RunFeeder(id, dpi, intent, limit, source != Feeder, args[0] == "check");
                return;
            }
            stage = "chọn khay giấy";
            Set(device, Source, source);
            if ((Get(device, Source) & source) != source)
                throw new InvalidOperationException("Máy không nhận chế độ đã chọn. Thử driver khác.");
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
            if (args[0] == "check")
            {
                Send(
                    new
                    {
                        name,
                        caps,
                        source,
                        dpi,
                        intent,
                        feederReady = (bool?)null,
                    }
                );
                return;
            }
            ListenForStop();
            stage = "quét mặt kính";
            dynamic image = item.Transfer(Bmp);
            stage = "đọc ảnh từ máy quét";
            using var input = new MemoryStream((byte[])image.FileData.BinaryData);
            using var sender = new PageSender(dpi);
            sender.Add(input);
            sender.Finish();
            Send(new { done = true, warning = (string?)null });
            return;
        }
        if (args is ["list"])
            Send(new { devices });
        else
            throw new InvalidOperationException("Không tìm thấy máy quét. Hãy tải lại danh sách thiết bị.");
    }

    // The automation API starts a new scan job for every sheet, and the HP answers "busy" when the next job comes
    // right after a sheet. WIA 2.0 feeds the whole stack in one job and sends one stream per side.
    static void RunFeeder(string id, int dpi, int intent, int limit, bool duplex, bool check)
    {
        int sides = duplex ? 2 : 1;
        if (limit < sides || limit % sides != 0)
            throw new ArgumentException();
        using var manager = new NAPS2.Wia.WiaDeviceManager();
        foreach (var info in manager.GetDeviceInfos())
        {
            using var descriptor = info;
            string deviceId = (string)info.Properties[2].Value;
            if (Id(deviceId) != id)
                continue;
            string name = (string)info.Properties[7].Value;
            using var device = manager.FindDevice(deviceId);
            using var feeder = device.FindSubItem("Feeder")
                ?? throw new InvalidOperationException("Không tìm thấy khay ADF. Hãy chọn driver HP (NET).");
            stage = duplex ? "cấu hình hai mặt" : "cấu hình một mặt";
            feeder.SetProperty(Source, duplex ? WiaPropertyValue.DUPLEX : WiaPropertyValue.FRONT_ONLY);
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
                batchSize = sides;
            }
            if (batchSize != AllPages)
            {
                feeder.SetProperty(Pages, sides);
                batchSize = (int)feeder.Properties[Pages].Value;
                if (batchSize != sides)
                    throw new InvalidOperationException("Driver không nhận số mặt cần quét.");
            }
            if ((((int)feeder.Properties[Source].Value & Duplex) != 0) != duplex)
                throw new InvalidOperationException($"Máy chưa nhận thiết lập {(duplex ? "hai" : "một")} mặt. Thử driver HP (NET).");
            bool Ready() => ((int)device.Properties[HandlingStatus].Value & FeedReady) != 0;
            bool feederReady = Ready();
            if (check)
            {
                Send(
                    new
                    {
                        name,
                        source = duplex ? Feeder | Duplex : Feeder,
                        dpi,
                        intent,
                        feederReady,
                        batchSize,
                    }
                );
                return;
            }
            if (!feederReady)
                throw new InvalidOperationException(NoPaper);
            ListenForStop();
            using var pages = new PageSender(dpi);
            string? warning = null;
            int busyRetries = 0;
            while (pages.Count < limit && !stop)
            {
                int before = pages.Count;
                try
                {
                    stage = duplex ? "quét ADF hai mặt" : "quét ADF một mặt";
                    using var transfer = feeder.StartTransfer();
                    transfer.PageScanned += (_, e) =>
                    {
                        using var input = e.Stream;
                        if (pages.Count >= limit)
                        {
                            transfer.Cancel();
                            return;
                        }
                        pages.Add(input);
                        if (stop)
                            transfer.Cancel();
                        if (pages.Count == limit)
                        {
                            warning = "Đã đạt giới hạn trang. Kiểm tra giấy còn lại trong khay.";
                            transfer.Cancel();
                        }
                    };
                    transfer.Progress += (_, _) =>
                    {
                        if (stop)
                            transfer.Cancel();
                    };
                    try
                    {
                        transfer.Download();
                    }
                    catch (WiaException ex) when (!stop && ex.ErrorCode is 0x80210003 or 0x80004005 or GeneralError)
                    {
                        // Some drivers signal an empty feeder at the end of a successful batch. The HP 4103 (WSD) closes
                        // the job after the last sheet and then answers with a general error, while its sensor keeps saying
                        // "paper ready"; a jam or a lost connection has a code of its own. The web asks to compare the count.
                        if (pages.Count == 0)
                            throw new InvalidOperationException("Máy không lấy được giấy. Kiểm tra giấy trong khay ADF rồi quét lại.");
                        if (pages.Count % sides != 0)
                            warning = "Thiếu mặt sau của tờ cuối. Kiểm tra trước khi lưu.";
                        break;
                    }
                    if (warning != null || stop)
                        break;
                    if (pages.Count == before || (pages.Count - before) % sides != 0)
                    {
                        warning = duplex
                            ? "Máy không trả đủ hai mặt. Kiểm tra các trang trước khi lưu."
                            : "Máy còn giấy nhưng không trả thêm trang. Kiểm tra các trang trước khi lưu.";
                        break;
                    }
                    // A few drivers still end a transfer after one sheet. Allow the
                    // feeder sensor to settle before deciding there is no next sheet.
                    for (int retry = 0; retry < 8 && !Ready(); retry++)
                        Thread.Sleep(250);
                    if (!Ready())
                        break;
                    busyRetries = 0;
                }
                catch (WiaException ex) when (ex.ErrorCode == Busy && pages.Count == before && busyRetries < 20)
                {
                    // The job was refused before any sheet moved: the device is still finishing the last one.
                    busyRetries++;
                    Thread.Sleep(1000);
                }
                catch (Exception) when (stop)
                {
                    break;
                }
                catch (Exception ex) when (pages.Count > 0)
                {
                    uint code = ex is WiaException wia ? wia.ErrorCode : (uint)ex.HResult;
                    warning ??=
                        $"Quét dừng sau {pages.Count} {(duplex ? "mặt" : "trang")} (0x{code:X8}). Kiểm tra giấy còn lại trong khay.";
                    break;
                }
            }
            pages.Finish();
            if (stop)
                warning = "Đã dừng quét. Kiểm tra giấy còn lại trong khay.";
            else if (pages.Count == 0)
                throw new InvalidOperationException(warning ?? NoPaper);
            Send(new { done = true, warning });
            return;
        }
        throw new InvalidOperationException("Không tìm thấy máy quét WIA 2.0. Chọn lại driver HP (NET).");
    }
}
