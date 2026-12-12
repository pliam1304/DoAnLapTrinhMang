# Biên bản thử nghiệm Mac Server – Windows 11 UTM Agent

Ngày thử: 12/12/2026 (giờ Việt Nam). Biên bản này tổng hợp thao tác đã báo trong phiên, ảnh Dashboard và log Server còn trên Mac. [Runbook cấu hình](11-macos-server-utm-windows-client.md) là tài liệu để lặp lại; kết quả dưới đây là của một máy ảo, chưa phải thử tải 30 máy.

## Môi trường và cách kiểm tra mạng

Mac chạy Server/Dashboard trên `172.20.10.4`, Windows 11 UTM chạy Agent thật với hostname `DESKTOP-78339H3`, địa chỉ `172.20.10.2`. Server nghe UDP `9999`, TCP mTLS `8888`, Dashboard HTTPS `5050`; profile `lan`, simulator tắt. UTM có interface Windows hiển thị `Ethernet 2`. Hai địa chỉ thuộc cùng dải `172.20.10.x`, nhưng chưa lưu subnet mask, mode network UTM hay packet capture để chứng minh chung broadcast domain.

Trên Windows, `Test-NetConnection 172.20.10.4 -Port 8888` trả `TcpTestSucceeded : True`, chứng minh có đường TCP đến Server. Dashboard trên Mac mở tại `https://172.20.10.4:5050`. Trình duyệt từng hiển thị “Not Secure”; phiên này chưa ghi bằng chứng CA đã được browser tin cậy, nên không ghi nhận kiểm thử browser trust là đạt.

Source Windows nằm tại `C:\Projects\DoAnLapTrinhMang`; `dotnet clean`/`dotnet build` Agent thành công với 0 warning, 0 error. Source đã pull bản sửa Windows TLS ở commit `8e0bee2` trên branch `codex/nguyen-network-hardening`. Không lưu phiên bản UTM/.NET SDK hay commit chính xác của lần chạy thành công sau cùng; người lặp lại cần ghi bổ sung.

## Diễn biến lỗi và cách xử lý

| Giai đoạn | Bằng chứng quan sát | Nguyên nhân đã xác định / xử lý |
|---|---|---|
| TCP tới Server nhưng TLS lỗi | `AuthenticationException: Cannot determine the frame size or a corrupted frame was received` (12:46–12:47); sau đó `IOException: Received an unexpected EOF` (13:04–13:05) | Các thông báo phía Server chỉ chứng minh TLS chưa xong, chưa đủ kết luận riêng. Bổ sung log lỗi phía Agent. |
| Agent báo `Authentication failed because the platform does not support ephemeral keys` | Console Windows in `[TCP Reconnect] AuthenticationException ...` nhiều lần | `CertificateLoader.CreateFromPemFile` cho key ephemeral không được Windows Schannel chấp nhận. Sửa loader nhập cặp PEM qua PKCS#12 với `PersistKeySet`; commit `8e0bee2`. Test Mac 274/274 sau sửa, nhưng chưa có bộ test tự động chạy trên Windows trong biên bản này. |
| Sau khi TLS lên, Agent in `[TCP Connected]` lặp lại, Dashboard vẫn 0 máy | `connection.log` ghi `TLS authenticated ... protocol=Tls12` rồi session đóng; ảnh Dashboard 13:17 ghi `Từ chối Handshake ... Sai khóa xác thực PHONGMAY_CLUSTER_KEY` | Key ứng dụng giữa Server và Agent khác nhau. Cùng một giá trị `PHONGMAY_CLUSTER_KEY` phải được đặt trong môi trường của **process Server** và **process Agent**. Terminal Mac mở sau không thừa hưởng biến của Terminal Server; `printf` rỗng ở terminal đó không chứng minh Server không có key. Sau khi đồng bộ key và khởi động lại process liên quan, người dùng xác nhận Dashboard đã có máy. Không lưu giá trị key trong tài liệu. |

Các cert đã đối chiếu: Server cert có SAN `IP Address:172.20.10.4` và EKU Server Authentication; Agent cert có SAN `URI:urn:phongmay:agent:host-desktop-78339h3`; CA Windows và Mac có cùng SHA-256 `0906f249bc7a232aa7ccd5df757ad0f7811c32e34054dfa1c61ac2e094c3ec89`. Đây là metadata công khai, không phải private key.

## Bằng chứng phiên thành công

Server đã được khởi động lại thành process `pid=7809`. Tại `13:19:51`, `connection.log` ghi:

```text
2026-12-12 13:19:51.447 +07:00 pid=7809 [TCP] Session accepted peer=172.20.10.2 tls=True
2026-12-12 13:19:51.543 +07:00 pid=7809 [TLS] TLS authenticated peer=172.20.10.2 protocol=Tls12; awaiting application identity mapping
```

Sau đó không có dòng đóng phiên ngay như các lần thất bại. `heartbeat.log` cho thấy Server tiếp tục nhận PONG hợp lệ từ Agent:

```text
2026-12-12 13:22:06.877 +07:00 pid=7809 [HEARTBEAT] PING peer=172.20.10.2 probe=27 sent=True timeoutMs=5000
2026-12-12 13:22:06.879 +07:00 pid=7809 [HEARTBEAT] PONG accepted peer=172.20.10.2 probe=27 rttMs=4
2026-12-12 13:22:51.928 +07:00 pid=7809 [HEARTBEAT] PING peer=172.20.10.2 probe=36 sent=True timeoutMs=5000
2026-12-12 13:22:51.929 +07:00 pid=7809 [HEARTBEAT] PONG accepted peer=172.20.10.2 probe=36 rttMs=1
```

`stream.log` ghi tổng frame JPEG nhận tăng đều, từ `193` lúc 13:21:13 lên `433` lúc 13:22:49:

```text
2026-12-12 13:21:13.247 +07:00 pid=7809 [STREAM] JPEG frames received total=193; summary interval >=5s; image bytes are not logged
2026-12-12 13:22:49.582 +07:00 pid=7809 [STREAM] JPEG frames received total=433; summary interval >=5s; image bytes are not logged
```

Người vận hành xác nhận Dashboard đã hiển thị máy trạm. Từ tổ hợp bằng chứng này có thể kết luận TCP mTLS, handshake ứng dụng, session sống, heartbeat PING/PONG và tiếp nhận frame JPEG đã hoạt động giữa Mac và Windows UTM. Chỉ số RTT trong log là 0–22 ms ở các probe được đọc, không phải benchmark mạng phòng máy; hai OS cùng chia sẻ một máy vật lý và tải nền chưa được kiểm soát.

## Phần chưa nghiệm thu và cách lặp lại

Phiên thành công dùng Agent với `--server 172.20.10.4`, tức đường chỉ định IP thủ công. Server log có phát UDP nhưng không có bằng chứng DISCOVER/ANNOUNCE hợp lệ từ VM, nên **UDP broadcast tự nhận diện chưa được nghiệm thu**. Cần chạy Agent không có `--server`, bắt gói UDP `9999` trên cả hai interface và ghi DISCOVER, ANNOUNCE, rồi kiểm tra Agent xuất hiện tự động.

Log JPEG chứng minh Server nhận frame; source Agent Windows hiện dùng ảnh dựng khi chưa có adapter chụp desktop Windows. Không ghi nhận chụp màn hình Windows thật, khóa chuột/bàn phím native, popup khẩn native hoặc shutdown thật là đạt. Chưa có ca gửi lệnh/ACK trong phiên thành công; cần test riêng và chụp kết quả theo từng lệnh. Dashboard browser trust cũng còn mở.

Để lặp lại, dùng [runbook Mac/UTM](11-macos-server-utm-windows-client.md), giữ cùng CA/cert/ClientId và đặt cùng cluster key qua cấu hình cục bộ trên hai process. Kiểm tra `Test-NetConnection`, rồi chạy Agent `--server` trước để nghiệm thu TCP/TLS; sau đó bỏ `--server` để kiểm UDP discovery. Lưu log `startup`, `discovery`, `connection`, `heartbeat`, `stream`, `auth`, `commands` cùng ảnh Dashboard đã che thông tin nhạy cảm. Log phiên này nằm ở `/private/tmp/phongmay-utm-logs.xT86Xa/` và có thể mất khi hệ thống dọn thư mục tạm.
