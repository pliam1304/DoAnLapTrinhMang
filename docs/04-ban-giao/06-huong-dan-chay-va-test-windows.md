---
id: huong-dan-chay-va-test-windows
title: Hướng dẫn chạy và kiểm thử trên Windows
---

# Hướng dẫn chạy và kiểm thử trên Windows

Tài liệu này hướng dẫn chạy cấu hình phát triển trên Windows và kiểm tra các chức năng qua Dashboard. Kiểm thử loopback chứng minh ứng dụng chạy trên cùng máy; nó không chứng minh UDP broadcast qua LAN hoặc thao tác Windows thật.

## 1. Yêu cầu và chuẩn bị

- Windows 10/11 64-bit, PowerShell 7 hoặc Windows PowerShell.
- .NET SDK phiên bản được khai báo trong `global.json`/CI. Kiểm tra bằng `dotnet --info` và `dotnet --list-sdks`.
- Git để lấy source; mở PowerShell tại thư mục repo.
- Cổng mặc định TCP `8888`, HTTP `5050`, UDP discovery `9999` phải sẵn dùng.
- Demo mặc định an toàn: giữ `PHONGMAY_ALLOW_REAL_SHUTDOWN=false`, `PHONGMAY_ALLOW_OS_CAPTURE=false`; không dùng tài khoản hay cluster key thật.

```powershell
Set-Location C:\duong-dan\DoAnLapTrinhMang
dotnet --info
dotnet restore .\QuanLyPhongMay.slnx
dotnet build .\QuanLyPhongMay.slnx -c Release --no-restore
```

Nếu solution tên khác, kiểm tra file `*.slnx` ở thư mục gốc. Không bỏ qua lỗi restore/build trước khi demo.

## 2. Khởi động cấu hình local an toàn

Server `dev` chỉ bind loopback; simulator trong Server tự tạo workstation mô phỏng. Chạy trong PowerShell:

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

Mở `http://127.0.0.1:5050`. Đăng nhập bằng tài khoản/PIN do cấu hình hoặc màn hình khởi tạo của phiên bản hiện tại cung cấp. Không chép thông tin đăng nhập production vào tài liệu hoặc ảnh trình chiếu. Dừng Server bằng `Ctrl+C`.

Server đã có simulator in-process. Đừng đồng thời chạy Agent mô phỏng trùng `ClientId`. Muốn thử Agent ngoài tiến trình, trước khi khởi động Server đặt `PHONGMAY_DEFAULT_SIMULATED_COUNT=0`; sau đó mở terminal khác và chạy:

```powershell
$env:PHONGMAY_SECURITY_PROFILE = 'dev'
$env:PHONGMAY_BIND_HOST = '127.0.0.1'
$env:PHONGMAY_CLUSTER_KEY = 'phongmay-demo-local-only'
$env:PHONGMAY_ALLOW_REAL_SHUTDOWN = 'false'
$env:PHONGMAY_ALLOW_OS_CAPTURE = 'false'
dotnet run --project .\src\QuanLyPhongMay.Agent\QuanLyPhongMay.Agent.csproj -c Release --no-build -- --simulate 3 --server 127.0.0.1
```

Tham số `--server` là kết nối trực tiếp, không phải bằng chứng Agent tự tìm Server bằng UDP.

## 3. Chạy test tự động

```powershell
dotnet test .\tests\QuanLyPhongMay.Tests\QuanLyPhongMay.Tests.csproj -c Release --no-restore --nologo -m:1 -p:UseSharedCompilation=false
```

Ghi lại exit code và số test từ kết quả thực tế. Test xanh trên máy Windows chỉ chứng minh các test đó chạy được trên cấu hình này; không tự chứng minh tác động input, capture hay shutdown của Windows.

Một số test tích hợp dùng socket loopback. Nếu Windows Firewall hiện hộp thoại, chỉ cho phép trên Private network khi cần cho test local; không mở Public profile. Kiểm tra cổng trước khi kết luận ứng dụng lỗi:

```powershell
Get-NetTCPConnection -LocalPort 5050,8888 -State Listen -ErrorAction SilentlyContinue
Get-NetUDPEndpoint -LocalPort 9999 -ErrorAction SilentlyContinue
```

## 4. Kiểm tra chức năng trên Dashboard

Khởi động cấu hình local ở mục 2, rồi lần lượt kiểm tra và ghi kết quả:

| Chức năng | Thao tác | Kết quả cần thấy | Giới hạn cần ghi |
|---|---|---|---|
| Danh sách máy | Mở Dashboard, chờ simulator kết nối | Các Agent mô phỏng online, có ClientId/trạng thái | Simulator có thể được seed loopback; không chứng minh UDP LAN |
| JPEG qua TCP | Chọn máy, mở khung xem | Frame cập nhật, không đứng vô hạn khi đóng Agent | Trên Windows hiện có thể là JPEG mô phỏng; capture thật chưa được xác nhận |
| LOCK/UNLOCK | Gửi LOCK rồi UNLOCK một Agent mô phỏng | Trạng thái lệnh, ACK và telemetry đổi tương ứng | Chỉ xác nhận policy/process state; chưa chứng minh bàn phím/chuột Windows bị chặn |
| ALERT | Gửi thông báo ngắn | Lệnh và trạng thái ACK hiện trên Dashboard | Không tuyên bố native popup nếu chưa quan sát UI Windows thật |
| SHUTDOWN Safe Mode | Gửi lệnh với thời gian ngắn rồi CANCEL | Countdown được hủy, máy vẫn hoạt động | Không bật cờ shutdown thật trên máy phát triển |
| Mất kết nối | Dừng một Agent mô phỏng hoặc đóng phiên | Offline/heartbeat timeout và trạng thái fail-safe được ghi nhận | Fail-safe trong protocol chưa chứng minh OS input hook |
| Retry | Chọn lệnh còn trong thời hạn retry theo giao diện | Kết quả terminal được trả lại hoặc trạng thái lỗi/hết hạn rõ ràng | Không diễn giải thành exactly-once qua crash/restart |
| Tài khoản/quyền | Thử màn hình bằng vai trò được cấp | Quyền bị giới hạn đúng vai trò | Dùng tài khoản demo riêng; không đưa PIN/token vào log công khai |

Chụp log/ảnh kết quả nhưng che PIN, cookie, invite token, cluster key, địa chỉ nhạy cảm và thông tin người dùng.

## 5. Kiểm tra UDP discovery giữa hai máy Windows

Chỉ thực hiện khi có hai máy/VM Windows cùng broadcast domain và được phép chỉnh firewall. Trên Server, dùng profile `lan`, certificate/CA hợp lệ và cluster key chung theo [hướng dẫn cấu hình local/LAN](../05-dinh-huong-phat-trien/10-huong-dan-cau-hinh-bao-mat-local-lan.md). Mỗi Agent cần certificate identity riêng. Không dùng simulator LAN.

1. Ghi OS/build, địa chỉ hai máy, subnet, NIC, cổng và hash commit; đồng bộ giờ hệ thống.
2. Mở firewall Private scope giới hạn đúng subnet cho UDP `9999`, TCP `8888` và HTTPS `5050` (hoặc port đã cấu hình). Không tạo rule rộng cho mọi profile.
3. Khởi động Server LAN bằng certificate đã provision; xác nhận endpoint HTTPS và không có listener HTTP plaintext.
4. Khởi động Agent thật không truyền `--server` để Agent nhận DISCOVER/ANNOUNCE. Xác minh log Server ghi ClientId, địa chỉ nguồn, profile/TLS port, sau đó TLS và registry handshake thành công.
5. Dừng sau một Agent nếu discovery hoặc certificate validation lỗi; lưu log đã loại secrets. Không đổi sang direct IP rồi gọi đó là UDP discovery.

Hướng dẫn này không thay thế nghiệm thu LAN hai host. Hiện chưa có bằng chứng phòng máy 30 máy Windows trong repository.

## 6. Chức năng OS thật và an toàn

- Không bật `PHONGMAY_ALLOW_REAL_SHUTDOWN=true` trên máy đang làm việc hoặc máy trình bày. Kiểm thử schedule/cancel shutdown chỉ trên Windows VM/máy disposable có snapshot, người phụ trách tại chỗ và quy trình dừng đã thử.
- Không coi trạng thái LOCK là Windows input hook. Chỉ đánh dấu đạt khi kiểm tra được input thực bị chặn và được mở lại, kể cả Agent mất kết nối/restart.
- Capture phải xác nhận ảnh đến từ desktop Windows thật. Alert phải xác nhận native UI hiển thị. ACK đơn thuần không đủ.
- Nếu chưa có máy test Windows riêng/quyền cần thiết, ghi `BLOCKED_ENV` cho kiểm chứng OS; không đổi trạng thái thành pass.

## 7. Gỡ lỗi nhanh

- `Address already in use`: kiểm tra port 5050/8888/9999 và dừng instance cũ.
- Dashboard không mở: xác nhận Server log đúng `127.0.0.1:5050`, profile `dev` và không dùng `--launch-profile` ghi đè URL.
- Agent không vào danh sách: kiểm cluster key giống nhau, TCP port, log handshake và không trùng ClientId.
- Test socket fail: kiểm firewall Private, VPN/proxy/filter mạng và chạy lại đúng test lỗi; không kết luận UDP broadcast hỏng từ test loopback.
- LAN TLS fail: kiểm thời hạn cert, EKU, SAN/URI identity, CA trust, giờ hệ thống và mapping `urn:phongmay:agent:{ClientId}`. Không tắt validation để cho kết nối chạy.

## 8. Phiếu ghi nhận lần chạy

Ngày/giờ: ______  Windows edition/build: ______  .NET SDK: ______  Commit: ______

Profile: ______  Topology (loopback/2-host): ______  Agent count: ______

Build exit/count: ______  Test exit/pass/fail/skip: ______

F01 UDP: ______  F02 JPEG: ______  F03 LOCK: ______  F04 ALERT: ______  F05 shutdown safe/cancel: ______

Log đã che secrets lưu tại: ______  Lỗi còn lại/điều kiện môi trường: ______
