# Quét tài liệu trên web nhân viên

Cầu nối chạy theo từng yêu cầu trên chính máy Windows chạy SystemAdmin. Không mở thêm cổng. Cần Windows, .NET 10 Desktop Runtime, .NET 10 SDK để biên dịch và driver WIA của máy quét.

## Cài trên máy Windows khác

1. Kiểm tra máy quét trong Windows Scan hoặc HP Scan, sau đó đóng ứng dụng quét.
2. Tại thư mục Source/SystemAdmin chạy `dotnet build tools/ScanBridge -c Release`.
3. Thêm dòng `CONTRACK_LOCAL_SCAN=1` vào .env.local, giữ các biến khác trên máy.
4. Chạy API nội bộ và `npm run dev -- --hostname 127.0.0.1` cho SystemAdmin. Chỉ sử dụng trực tiếp trên máy đó, không đưa đường dẫn /api/local-scanner qua proxy công khai.
5. Mở http://localhost:3001/workspace/scanned-contracts bằng tài khoản có quyền tải bản scan. Trên màn hình hợp đồng đã ký, chức năng này cũng có trong form thêm hoặc thay bản ký.

## Kiểm tra

- Kiểm tra kết nối đặt tham số WIA, không gọi Transfer. Lệnh `tools\ScanBridge\bin\Release\net10.0-windows\ScanBridge.exe list` liệt kê thiết bị.
- Mặc định chọn HP (NET) và khay ADF một mặt. Xác nhận đã đặt giấy trước khi bấm Bắt đầu quét. Nếu driver báo khay chưa sẵn sàng, cầu nối dừng trước khi lấy ảnh. Khi có giấy hãy bắt đầu với một tờ A4, 300 DPI có màu. Thử mặt kính, ADF một mặt rồi ADF hai mặt với số trang đánh dấu ở cả hai bên. So sánh số trang và thứ tự trước khi lưu. Chế độ hai mặt dùng NAPS2.Wia 2.0.3 (WIA 2.0) nhận từng mặt riêng, ưu tiên driver HP (NET). Nếu thiếu trang thử mục HP khác hoặc quét một mặt.
- Mỗi lượt ADF tối đa 50 tờ (50 trang một mặt hoặc 100 trang hai mặt). Mặt kính quét một trang mỗi lượt. ScanBridge giảm kích thước ảnh khi cần để PDF không vượt 20 MiB. Nếu gián đoạn, kiểm tra lại các trang đã nhận. Không để tài liệu của người khác trên thiết bị.
- API chỉ nhận POST cùng origin từ localhost:3001 hoặc 127.0.0.1:3001, xác nhận phiên và quyền qua API nội bộ. Ảnh đi qua bộ nhớ, không ghi ra thư mục chia sẻ. Tắt bằng cách bỏ biến CONTRACK_LOCAL_SCAN rồi khởi động lại web.
