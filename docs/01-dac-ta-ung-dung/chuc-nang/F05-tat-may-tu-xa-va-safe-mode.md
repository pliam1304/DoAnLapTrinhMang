---
id: F05-tat-may-tu-xa-va-safe-mode
title: F05 - Tắt Máy Từ Xa Có Đếm Ngược, Hủy Lệnh & Safe Mode
sidebar_position: 5
---

# F05 - Tắt Máy Từ Xa Có Đếm Ngược, Hủy Lệnh & Safe Mode

## 1. Mục Tiêu & Yêu Cầu Kỹ Thuật

Chức năng `F05` cho phép kết thúc ca thực hành bằng lệnh tắt nguồn hàng loạt hoặc đơn lẻ (`0x04 CMD_SHUTDOWN`), đồng thời thiết lập các hàng rào an toàn nghiêm ngặt để phòng tránh mất dữ liệu khi kiểm thử hoặc thao tác nhầm.

### Các yêu cầu cốt lõi

- **Đếm ngược và hủy.** Agent quản lý thời gian chờ 5–300 giây và gửi ACK `SHUTDOWN` khi bắt đầu. Trong thời gian chờ, lệnh hủy dừng đồng hồ của Agent và trả ACK `CANCEL_SHUTDOWN`.
- **Chế độ demo mặc định.** Dashboard bật ô demo khi mở hộp thoại. Để tắt thật, khởi động Server và Windows Agent với `PHONGMAY_ALLOW_REAL_SHUTDOWN=true`, rồi bỏ chọn demo trước khi gửi lệnh. Dashboard hiển thị thông báo cấu hình khi Server chưa cho phép. Agent từ chối bằng ACK lỗi nếu nhận lệnh tắt thật nhưng chưa bật cấu hình.
- **Gọi Windows khi hết giờ.** Agent chạy `shutdown.exe /s /t 0` với danh sách đối số, cắt lý do tối đa 80 ký tự và bỏ ký tự điều khiển. Mã thoát khác 0 được trả trong ACK lỗi `SHUTDOWN_COMPLETED`. Mã 0 cho biết Windows đã tiếp nhận yêu cầu. Xác nhận tắt nguồn bằng trạng thái VM hoặc máy thật. [Tài liệu shutdown của Microsoft](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/shutdown/)

## 2. Luồng Thực Thi & Hủy Tắt Máy (Sequence Diagram)

```mermaid
sequenceDiagram
    actor Admin as Host / CoAdmin
    participant API as POST /api/control/shutdown
    participant TCP_S as TcpControlServer
    participant Exec as RemoteControlExecutor
    participant Reg as WorkstationRegistry

    Admin->>API: Chọn DelaySeconds (VD: 15s), Reason, DryRun
    API->>API: Kiểm quyền, đích và cấu hình tắt thật
    API->>TCP_S: SendShutdownCommandAsync(...)
    TCP_S->>Exec: 0x04 CmdShutdown (Action="shutdown", DelaySeconds, DryRun)
    Exec->>Exec: Tính toán _shutdownTargetUtc & tạo CancellationTokenSource
    Exec-->>TCP_S: 0x07 Ack (CommandType="SHUTDOWN")
    TCP_S->>Reg: IsShutdownPending = true

    alt Admin bấm Hủy lệnh trước khi hết giờ
        Admin->>API: action = "cancel"
        TCP_S->>Exec: 0x04 CmdShutdown (Action="cancel")
        Exec->>Exec: Hủy đồng hồ đếm ngược
        Exec-->>TCP_S: 0x07 Ack (CommandType="CANCEL_SHUTDOWN")
        TCP_S->>Reg: IsShutdownPending = false
    else Đếm ngược hoàn tất về 0
        opt Windows thật đã bật cấu hình tắt thật
            Exec->>Exec: Chạy shutdown.exe /s /t 0 và kiểm tra mã thoát
        end
        Exec-->>TCP_S: 0x07 Ack (CommandType="SHUTDOWN_COMPLETED")
        TCP_S->>Reg: IsShutdownPending = false
    end
```

---

## 3. Các Tệp Mã Nguồn & Kiểm Thử Triển Khai

* **Kiểm soát cờ Safe Mode & điều phối:** [`src/QuanLyPhongMay.Server/TcpServer/TcpControlServer.cs`](../../../src/QuanLyPhongMay.Server/TcpServer/TcpControlServer.cs), [`src/QuanLyPhongMay.Common/Security/QuanLyPhongMayRuntimeConfig.cs`](../../../src/QuanLyPhongMay.Common/Security/QuanLyPhongMayRuntimeConfig.cs)
* **Thực thi đếm ngược & làm sạch tham số:** [`src/QuanLyPhongMay.Agent/Control/RemoteControlExecutor.cs`](../../../src/QuanLyPhongMay.Agent/Control/RemoteControlExecutor.cs)
* **Kiểm thử tự động:** [`tests/QuanLyPhongMay.Tests/RemoteControlExecutorTests.cs`](../../../tests/QuanLyPhongMay.Tests/RemoteControlExecutorTests.cs)


Bài kiểm thử Mac–UTM ghi lại cả ACK hủy và trạng thái VM khi tắt thật. [Biên bản kiểm thử](../../04-ban-giao/15-tinh-nang-phong-may-lan.md)
