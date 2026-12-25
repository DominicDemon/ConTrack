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
- Mặc định chọn HP (NET) và khay ADF một mặt. Nếu driver báo khay chưa sẵn sàng, cầu nối dừng trước khi lấy ảnh. Khi có giấy hãy bắt đầu với một tờ A4, 300 DPI có màu. Thử mặt kính, ADF một mặt rồi ADF hai mặt với số trang đánh dấu ở cả hai bên. So sánh số trang và thứ tự trước khi lưu. Khay ADF (một mặt và hai mặt) dùng NAPS2.Wia 2.0.3 (WIA 2.0) quét cả xấp trong một lệnh và nhận từng mặt riêng, ưu tiên driver HP (NET). Nếu máy báo bận giữa hai lệnh, cầu nối đợi tối đa 20 giây rồi thử lại. Nếu thiếu trang thử mục HP khác hoặc quét một mặt.
- Mỗi lượt ADF tối đa 50 tờ (50 trang một mặt hoặc 100 trang hai mặt). Mặt kính quét một trang mỗi lượt. Mỗi trang được gửi về web ngay khi quét xong (một dòng JSON mỗi trang, gồm bản gốc và bản đã làm sạch), nên nếu gián đoạn hoặc bấm Dừng quét thì các trang đã nhận vẫn còn. Khi ghép, web nén lại ảnh nếu cần để PDF không vượt 20 MB.
- Làm sạch trang (PageCleaner.cs): bỏ sọc dọc do bụi trên kính khay ADF, bỏ viền đen ngoài tờ giấy, làm trắng nền, làm thẳng trang nghiêng tối đa khoảng 6 độ và đánh dấu trang trắng. Sọc xuất hiện nhiều thì lau dải kính hẹp bên trái mặt kính bằng khăn mềm, đây mới là cách xử lý tận gốc.
- Sau khi pull code có sửa thư mục này phải chạy lại lệnh build ở trên. Không để tài liệu của người khác trên thiết bị.
- API chỉ nhận POST cùng origin từ localhost:3001 hoặc 127.0.0.1:3001, xác nhận phiên và quyền qua API nội bộ. Ảnh đi qua bộ nhớ, không ghi ra thư mục chia sẻ. Tắt bằng cách bỏ biến CONTRACK_LOCAL_SCAN rồi khởi động lại web.
