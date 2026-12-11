---
id: kich-ban-demo-thuyet-trinh
title: Kịch bản demo thuyết trình đồ án
---

# Kịch bản demo thuyết trình đồ án

Kịch bản 8 phút dưới đây ưu tiên trình diễn ổn định trên một máy Windows với simulator. Nội dung chứng minh luồng quản lý và trao đổi mạng local; không trình bày simulator như 30 máy LAN hoặc thao tác Windows OS đã nghiệm thu.

## Trước buổi thuyết trình

Một ngày trước:

- Chạy [hướng dẫn Windows](06-huong-dan-chay-va-test-windows.md) trên đúng máy sẽ thuyết trình.
- Chạy Release build và test; lưu kết quả. Mở thử Dashboard, xác nhận cổng 5050/8888/9999 không bị ứng dụng khác chiếm.
- Chọn ba máy mô phỏng; đóng instance Agent thừa. Giữ shutdown thật và OS capture tắt.
- Chuẩn bị ảnh chụp Dashboard và log đã che thông tin nhạy cảm để dự phòng nếu mạng/phòng máy chiếu trục trặc.

Trước giờ bắt đầu:

```powershell
$env:PHONGMAY_SECURITY_PROFILE = 'dev'
$env:PHONGMAY_BIND_HOST = '127.0.0.1'
$env:PHONGMAY_CLUSTER_KEY = 'phongmay-demo-local-only'
$env:PHONGMAY_ALLOW_REAL_SHUTDOWN = 'false'
$env:PHONGMAY_ALLOW_OS_CAPTURE = 'false'
$env:PHONGMAY_DEFAULT_SIMULATED_COUNT = '3'
$env:PHONGMAY_MASK_HOST_IDENTITY = 'true'
dotnet run --project .\src\QuanLyPhongMay.Server\QuanLyPhongMay.Server.csproj -c Release --no-build --no-launch-profile
```

Mở `http://127.0.0.1:5050`, đăng nhập tài khoản demo và kiểm tra có ba Agent mô phỏng. Để terminal Server chạy, ẩn secrets khỏi máy chiếu. Simulator nằm trong tiến trình Server; không chạy thêm Agent cùng ClientId.

## Timeline và lời dẫn

| Thời gian | Thao tác | Lời dẫn gợi ý / điểm cần chứng minh |
|---|---|---|
| 0:00–0:40 | Nêu bài toán phòng máy và mục tiêu quản lý tập trung | “Đồ án tập trung giao tiếp Server–Agent trong mạng nội bộ; các chức năng yêu cầu là discovery UDP, truyền JPEG TCP và lệnh điều khiển có ACK.” |
| 0:40–1:30 | Chỉ sơ đồ kiến trúc: Dashboard/API, UDP discovery, TCP control/JPEG, Agent | Nói rõ demo hiện tại chạy local simulator để tái lập; không gọi đây là kiểm thử hai máy LAN. |
| 1:30–2:20 | Mở Dashboard, chỉ danh sách ba workstation và trạng thái online | Giải thích ClientId/session/telemetry. Local simulator có thể seed địa chỉ loopback, nên chưa chứng minh tự tìm máy bằng broadcast. |
| 2:20–3:10 | Chọn một máy, mở khung hình JPEG; chỉ frame/time/FPS nếu giao diện có | “Đường xem dùng framing TCP; trong demo ảnh có thể là mô phỏng, chưa khẳng định capture desktop Windows thật.” |
| 3:10–4:20 | Gửi LOCK, quan sát trạng thái/ACK, sau đó UNLOCK | Chỉ trình bày state của Agent mô phỏng và ACK. Không tuyên bố input Windows bị khóa thật. |
| 4:20–5:10 | Gửi ALERT và chỉ kết quả trên UI | Nếu chỉ thấy trạng thái/overlay thì nói là xử lý logic; native Windows popup cần acceptance riêng. |
| 5:10–6:00 | Gửi SHUTDOWN ở Safe Mode, sau đó CANCEL countdown | Nhấn mạnh cờ shutdown thật đang tắt; minh họa xác nhận/cancel, máy không tắt. |
| 6:00–6:50 | Dừng một Agent mô phỏng hoặc ngắt phiên; quan sát offline/ACK | Nêu heartbeat, session lifecycle và fail-safe ở protocol; không suy ra Windows hook. |
| 6:50–7:30 | Mở trang test/report, chỉ Release test count và giới hạn | Chỉ nêu con số gắn với commit/lệnh đã chạy. Phân biệt loopback, Windows OS, LAN hai host và cohort 30 máy. |
| 7:30–8:00 | Chốt phần đã đạt và roadmap kiểm chứng | Nêu việc còn lại theo evidence: Windows input/capture/UI, UDP hai host, LAN cohort, hosted CI nếu chưa có run. |

## Kịch bản dự phòng nếu live demo lỗi

1. Dừng thao tác lặp hoặc retry liên tục; giữ log lỗi và thời điểm.
2. Chuyển sang ảnh/video quay trước và báo rõ đó là bản ghi, không phải live.
3. Tiếp tục giải thích framing, ACK/retry/session bằng sơ đồ và test report.
4. Nếu Dashboard mất kết nối, không đổi tùy tiện sang địa chỉ direct rồi gọi là UDP discovery.
5. Nếu cert hoặc profile LAN lỗi, quay về demo `dev` loopback đã rehearsal; không tắt xác thực TLS.

## Những thao tác không làm trên máy trình bày

- Không bật `PHONGMAY_ALLOW_REAL_SHUTDOWN`.
- Không dùng `BlockInput`, hook chuột/bàn phím hoặc quyền Administrator để tạo hiệu ứng giả.
- Không thay certificate validation bằng callback chấp nhận mọi cert.
- Không đưa cluster key, PIN, cookie, password, invite token hoặc private key lên slide/terminal chiếu.
- Không nói “đã chạy 30 máy LAN” nếu chỉ có cohort loopback cùng host.

## Nếu giảng viên yêu cầu demo UDP hoặc Windows thật

Đây là phiên kiểm thử riêng, không nhét vào demo 8 phút nếu chưa tổng duyệt. Với UDP cần hai host cùng broadcast domain, Agent không truyền `--server`, key chung, firewall Private mở đúng UDP/TCP/HTTPS, certificate SAN/EKU hợp lệ và log DISCOVER → ANNOUNCE → TLS → registry. Với Windows OS cần máy disposable Windows, interactive session/quyền phù hợp, kế hoạch unlock/recovery và shutdown dry-run/cancel trước. Nếu chưa có môi trường, trình bày đây là hạng mục chưa nghiệm thu và mở runbook kiểm thử thay vì tuyên bố thành công.

## Checklist ngay trước khi lên trình bày

- [ ] Server khởi động từ Release và Dashboard mở được.
- [ ] Ba workstation mô phỏng hiện online.
- [ ] JPEG/frame, LOCK/UNLOCK, ALERT, Safe Mode/CANCEL đã rehearsal.
- [ ] Shutdown thật và OS capture tắt.
- [ ] Không có secrets trên màn hình chiếu.
- [ ] Ảnh dự phòng và báo cáo test mở sẵn.
- [ ] Mỗi claim được nói rõ là local, Windows thật, LAN hay CI; không đánh đồng các loại bằng chứng.
