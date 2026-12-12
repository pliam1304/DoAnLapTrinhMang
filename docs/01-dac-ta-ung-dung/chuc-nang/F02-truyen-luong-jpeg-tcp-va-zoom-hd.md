---
id: F02-truyen-luong-jpeg-tcp-va-zoom-hd
title: F02 - Truyền Luồng Màn Hình JPEG Qua TCP & Zoom HD
sidebar_position: 2
---

# F02 - Truyền Luồng Màn Hình JPEG Qua TCP & Zoom HD

## 1. Mục Tiêu & Yêu Cầu Kỹ Thuật

Chức năng `F02` đảm nhận truyền ảnh tổng quan của các máy trạm hoặc luồng theo dõi một máy về Máy chủ Quản trị trên kênh TCP `:8888` với độ trễ thấp, hình ảnh sắc nét khi phóng to và tiêu tốn băng thông hợp lý khi giám sát cùng lúc nhiều máy.

### Các yêu cầu cốt lõi
* **Đóng khung nhị phân chống dính gói (`PacketFramer`):** Đóng gói mảng byte JPEG nguyên bản (không Base64) với phần đầu `7 bytes` `[0xAA][0x55][0x02][Length Big-Endian]`, tách khung bằng vòng lặp `ReadExactAsync`.
* **Hàng đợi 1 phần tử chống TCP Buffer Bloat (`LatestFrameSlot`):** Luồng chụp ảnh liên tục ghi đè khung hình mới nhất bằng `Interlocked.Exchange`; luồng gửi TCP chỉ rút khung mới nhất để đẩy lên mạng, triệt tiêu hiện tượng hình bị trễ hàng chục giây khi mạng chậm.
* **Bộ mã hóa JPEG Baseline thuần C# (`SimpleJpegEncoder`):** Cài đặt hoàn chỉnh chuyển đổi RGB -> YCbCr, biến đổi Cosine rời rạc 2D (`8×8 DCT`), lượng tử hóa theo Q-Table chất lượng `Quality`, chạy ZigZag và mã hóa Huffman (byte stuffing `0xFF -> 0xFF 0x00`), không phụ thuộc thư viện C/native. Khi bật `PHONGMAY_ALLOW_OS_CAPTURE=true`, Agent chụp desktop Windows bằng GDI hoặc macOS qua `/usr/sbin/screencapture` + `/usr/bin/sips`.
* **Tối ưu băng thông thích ứng (Grid vs Zoom HD):** Mặc định truyền độ phân giải nhỏ (tối đa `480×270`, chất lượng `45%`, `1 FPS`) ở các pha ổn định khác nhau. Khi người giám sát mở một máy, Server gửi `0x06 CMD_STREAM_CONFIG` để máy đó chuyển sang **Zoom HD** (tối đa `960×540`, chất lượng `75%`, mục tiêu `18 FPS`) và tạm dừng gửi ảnh ở các máy còn lại.

---

## 2. Luồng Xử Lý & Chuyển Đổi Chế Độ Luồng

```mermaid
sequenceDiagram
    actor Admin as Người giám sát (Dashboard)
    participant API as ServerApiEndpoints (/api)
    participant TCP_S as TcpControlServer / ClientSession
    participant Reg as WorkstationRegistry
    participant TCP_A as Agent đang xem
    participant Peers as Các Agent khác
    participant Slot as LatestFrameSlot & Capture

    TCP_A->>TCP_S: 0x01 Handshake (ClientId, Hostname, AuthTag)
    TCP_S->>Reg: UpsertFromTcpHandshake()
    TCP_A->>TCP_S: 0x02 ScreenFrame (Ảnh JPEG khởi tạo tức thì)
    TCP_S->>Reg: UpdateScreenFrame(clientId, jpegBytes)

    loop 1 FPS theo pha của từng Agent hoặc mục tiêu 18 FPS khi xem chi tiết
        Slot->>Slot: CaptureJpegFrameAsync() -> PublishFrame() ghi đè slot
        Slot->>TCP_A: WaitAndTakeFrameAsync()
        TCP_A->>TCP_S: 0x02 ScreenFrame
        TCP_S->>Reg: Cập nhật LatestJpegFrame, EMA CurrentFps, BandwidthKbps
    end

    Admin->>API: GET /api/frame/{clientId}/live
    API->>TCP_S: Khóa lượt theo dõi một máy
    TCP_S->>TCP_A: 0x06 CmdStreamConfig (960x540, Quality=75, Fps=18)
    TCP_S->>Peers: 0x06 CmdStreamConfig (paused, Fps=0)
    API-->>Admin: Luồng MJPEG, chỉ gửi khung hình mới
    Admin-->>API: Đóng luồng
    API->>TCP_S: Khôi phục tổng quan
    TCP_S->>TCP_A: 0x06 CmdStreamConfig (grid, Fps=1)
    TCP_S->>Peers: 0x06 CmdStreamConfig (grid, Fps=1)
```

---

## 3. Các Tệp Mã Nguồn & Kiểm Thử Triển Khai

* **Đóng khung & TCP Server:** [`src/QuanLyPhongMay.Common/Protocol/PacketFramer.cs`](../../../src/QuanLyPhongMay.Common/Protocol/PacketFramer.cs), [`src/QuanLyPhongMay.Server/TcpServer/ClientSession.cs`](../../../src/QuanLyPhongMay.Server/TcpServer/ClientSession.cs)
* **TCP Client & Single-Slot Queue:** [`src/QuanLyPhongMay.Agent/TcpClient/TcpClientAgent.cs`](../../../src/QuanLyPhongMay.Agent/TcpClient/TcpClientAgent.cs), [`src/QuanLyPhongMay.Agent/TcpClient/LatestFrameSlot.cs`](../../../src/QuanLyPhongMay.Agent/TcpClient/LatestFrameSlot.cs)
* **Chụp & Mã hóa JPEG Baseline:** [`src/QuanLyPhongMay.Agent/Capture/ScreenCaptureService.cs`](../../../src/QuanLyPhongMay.Agent/Capture/ScreenCaptureService.cs), [`src/QuanLyPhongMay.Agent/Capture/SimpleJpegEncoder.cs`](../../../src/QuanLyPhongMay.Agent/Capture/SimpleJpegEncoder.cs)
* **Kiểm thử tự động:** [`tests/QuanLyPhongMay.Tests/PacketFramerTests.cs`](../../../tests/QuanLyPhongMay.Tests/PacketFramerTests.cs), [`tests/QuanLyPhongMay.Tests/SimpleJpegEncoderAndCaptureTests.cs`](../../../tests/QuanLyPhongMay.Tests/SimpleJpegEncoderAndCaptureTests.cs), [`tests/QuanLyPhongMay.Tests/LatestFrameSlotTests.cs`](../../../tests/QuanLyPhongMay.Tests/LatestFrameSlotTests.cs)

[Xem cách kiểm thử trên Mac và Windows UTM](../../04-ban-giao/14-giam-sat-man-hinh-thich-ung.md).
