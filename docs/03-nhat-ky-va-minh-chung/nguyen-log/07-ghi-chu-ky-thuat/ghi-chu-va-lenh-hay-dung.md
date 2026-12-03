---
title: Ghi Chú Kỹ Thuật & Lệnh Hay Dùng
---

# Ghi Chú Kỹ Thuật & Lệnh Hay Dùng

Nơi tổng hợp các câu lệnh thao tác nhanh trong quá trình phát triển, debug mạng và kiểm thử hệ thống **Nega**, cùng các ghi chú kiến thức cần nhớ.

---

## 1. Lệnh .NET & Chạy Hệ Thống Nega

```bash
# Chạy toàn bộ Unit Tests
dotnet test tests/Nega.Tests/Nega.Tests.csproj --verbosity normal

# Build & chạy Server (mặc định :5050 HTTP, :8888 TCP, :9999 UDP)
dotnet run --project src/Nega.Server/Nega.Server.csproj

# Chạy Agent độc lập kết nối tới Server
dotnet run --project src/Nega.Agent/Nega.Agent.csproj
```

---

## 2. Lệnh Kiểm Tra Mạng & Cổng Trên macOS / LAN

```bash
# Kiểm tra tiến trình đang mở cổng 5050, 8888, 9999
lsof -i :5050 -i :8888 -i :9999

# Xem địa chỉ IP LAN hiện tại trên macOS (Wi-Fi thường là en0)
ifconfig en0 | grep inet

# Bắt gói tin UDP Discovery (:9999) hoặc TCP Stream (:8888) bằng tcpdump
sudo tcpdump -i en0 udp port 9999 -vv
sudo tcpdump -i en0 tcp port 8888 -nn
```

---

## 3. Quy Trình Git Cá Nhân (Nhóm 3 Thành Viên)

```bash
# Luôn cập nhật nhánh mới nhất trước khi làm việc
git status
git pull origin main

# Kiểm tra thay đổi trước khi commit
git diff --stat
```

> **Lưu ý an toàn:** Tuyệt đối không commit tệp `.env` chứa thông tin nhạy cảm (`NEGA_CLUSTER_KEY`, `NEGA_ADMIN_PIN`) hoặc các tệp build tạm (`bin/`, `obj/`).

---

## 4. Ghi Chú Nghiên Cứu Cá Nhân

* *(Ghi lại các điểm cần nhớ về `System.Net.Sockets`, `NetworkStream`, `SemaphoreSlim`, `SimpleJpegEncoder`, ASP.NET Core Minimal API, Docusaurus...)*
