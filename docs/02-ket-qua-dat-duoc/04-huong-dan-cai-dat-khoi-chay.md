---
id: huong-dan-cai-dat-khoi-chay
title: Hướng Dẫn Cài Đặt & Khởi Chạy Hệ Thống
sidebar_position: 4
---

# Hướng Dẫn Cài Đặt & Khởi Chạy Hệ Thống

## 1. Yêu Cầu Môi Trường

* .NET SDK 10.0 để đọc solution `.slnx`; các project ứng dụng target `net8.0` nên cần runtime .NET 8 khi chạy bản build.
* Trình duyệt web hiện đại (Chrome, Edge, Safari, Firefox) để truy cập QuanLyPhongMay Dashboard tại cổng `5050`.
* Chế độ `dev` mặc định chỉ bind loopback. Muốn chạy LAN, xem [hướng dẫn cấu hình bảo mật local/LAN](../05-dinh-huong-phat-trien/10-huong-dan-cau-hinh-bao-mat-local-lan.md), provision CA và certificate cho Server cùng từng Agent trước.

---

## 2. Cấu Hình Biến Môi Trường Cục Bộ (`.env`)

Hệ thống mặc định chạy ở profile `dev`, bind `127.0.0.1`, dùng HTTP/plain TCP cho demo local. Để cấu hình, sao chép tệp mẫu từ thư mục gốc:

```bash
cp .env.example .env
```

Các biến cấu hình quan trọng hỗ trợ trong [`.env.example`](../../.env.example):

| Biến Môi Trường | Giá Trị Mặc Định | Ý Nghĩa |
|---|---|---|
| `PHONGMAY_UDP_PORT` | `9999` | Cổng phát và lắng nghe gói UDP Broadcast (`DISCOVER` / `ANNOUNCE`) |
| `PHONGMAY_TCP_PORT` | `8888` | Cổng máy chủ TCP Control & truyền luồng ảnh nhị phân JPEG |
| `PHONGMAY_HTTP_PORT` | `5050` | Cổng Web Dashboard & REST API của `QuanLyPhongMay.Server` |
| `PHONGMAY_SECURITY_PROFILE` | `dev` | `dev` chỉ loopback; `lan` yêu cầu HMAC, CA, certificate/key và expected identity hợp lệ, bật HTTPS + TCP mTLS |
| `PHONGMAY_BIND_HOST` | `127.0.0.1` | Interface bind; profile dev từ chối địa chỉ không loopback |
| `PHONGMAY_ADMIN_PIN` | *(tự sinh ngẫu nhiên)* | Mã PIN đăng nhập tài khoản `admin` (`Host`) từ máy khác trong LAN |
| `PHONGMAY_REQUIRE_PIN_ON_LOCALHOST` | `false` | Đặt `true` nếu muốn bắt buộc đăng nhập cả khi mở từ `localhost` |
| `PHONGMAY_CLUSTER_KEY` | *(trống - Dev mở)* | Khóa bí mật chung bật chữ ký `HMAC-SHA256` cho gói tin UDP & TCP Handshake |
| `PHONGMAY_ALLOW_REAL_SHUTDOWN` | `false` | Giữ `false` để mọi lệnh tắt máy chạy Safe Mode (`DryRun`); chỉ bật `true` khi demo thật |
| `PHONGMAY_ALLOW_OS_CAPTURE` | `false` | Bật `true` trên macOS thật để chụp màn hình hệ điều hành qua `/usr/sbin/screencapture` |
| `PHONGMAY_MASK_HOST_IDENTITY` | `true` | Ẩn tên máy tính và tên đăng nhập OS thật khỏi UI và log |
| `PHONGMAY_DEFAULT_SIMULATED_COUNT` | `5` | Số máy giả lập tự khởi chạy trong dev; simulator LAN bị tắt vì mỗi Agent cần identity riêng |

---

## 3. Biên Dịch & Khởi Chạy `QuanLyPhongMay.Server`

Từ thư mục gốc repository:

```bash
dotnet build QuanLyPhongMay.slnx
dotnet run --project src/QuanLyPhongMay.Server
```

Sau khi khởi động profile dev, Console hiển thị thông tin cùng mã PIN phiên nếu tự sinh. Dashboard chỉ mở trên máy này:
* Trên chính máy chủ: **`http://localhost:5050`**

Không dùng HTTP dev để truy cập từ máy khác. Để mở LAN, cấu hình `PHONGMAY_SECURITY_PROFILE=lan` và toàn bộ biến certificate/identity theo tài liệu bảo mật; Dashboard dùng HTTPS.

---

## 4. Khởi Chạy `QuanLyPhongMay.Agent` Trên Máy Trạm Khác Hoặc Tham Số CLI

Chạy trực tiếp trên máy trạm khác trong cùng phòng LAN để tự động tìm Server qua UDP Broadcast (`:9999`):

```bash
dotnet run --project src/QuanLyPhongMay.Agent
```

Các tham số dòng lệnh được hỗ trợ tại [`src/QuanLyPhongMay.Agent/Program.cs`](../../src/QuanLyPhongMay.Agent/Program.cs):

* **Chỉ định thủ công IP Server (dùng khi Wi-Fi trường chặn gói Broadcast):**
  ```bash
  dotnet run --project src/QuanLyPhongMay.Agent -- --server 192.168.1.50
  ```
* **Khởi chạy hàng loạt máy trạm giả lập kết nối từ một máy khác (`1..30` máy):**
  ```bash
  dotnet run --project src/QuanLyPhongMay.Agent -- --simulate 8 --server 192.168.1.50
  ```
* **Định danh tên máy và IP tùy chọn khi demo LAN:**
  ```bash
  dotnet run --project src/QuanLyPhongMay.Agent -- --name LAB-PC-12 --ip 10.10.0.112 --server 192.168.1.50
  ```

---

## 5. Chạy Bộ Kiểm Thử Tự Động (Unit Tests)

Thực thi toàn bộ test trong `tests/QuanLyPhongMay.Tests`:

```bash
dotnet test tests/QuanLyPhongMay.Tests/QuanLyPhongMay.Tests.csproj
```

CI chạy restore/build solution Release và full test trên Ubuntu với .NET SDK 10.0. LAN broadcast, Windows OS hooks và benchmark 30 máy thật không được bao phủ bởi CI.
