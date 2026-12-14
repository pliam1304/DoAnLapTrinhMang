# Khởi động Server và Agent theo mạng hiện tại

## Mac Server

Chạy từ thư mục dự án:

```bash
zsh scripts/lan-server-macos.sh
```

Script đọc IPv4 của `en0`, hoặc interface mặc định nếu `en0` không có địa chỉ. Nó so sánh IP với SAN trong `server.pem`.

- Nếu IP giống nhau, certificate được giữ nguyên.
- Nếu IP đổi, script cấp lại `server.pem` bằng `ca.pem`, `ca.key` và `server.key` hiện có.
- `ca.pem`, `ca.key`, certificate Agent và private key Agent không bị thay đổi.
- Certificate cũ được lưu với hậu tố `.bak` theo thời gian.

Có thể chọn interface khác:

```bash
PHONGMAY_NETWORK_INTERFACE=en1 zsh scripts/lan-server-macos.sh
```

## Windows Agent

Chép `scripts/lan-agent-windows.ps1` sang Windows một lần. Những lần sau chỉ chạy:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\lan-agent-windows.ps1 -ServerIp 172.16.1.67
```

Script chỉ cập nhật biến môi trường Agent trong phiên chạy. Không cần chép lại `ca.pem`, `agent.pem` hoặc `agent.key` khi chỉ đổi IP Server. Nếu các file chương trình Agent đã đổi sau khi build, chép lại thư mục `src\QuanLyPhongMay.Agent\bin\Release\net8.0` cùng `QuanLyPhongMay.Common.dll`. Đổi IP mạng không tự tạo nhu cầu chép lại binary.

## Kiểm tra trước khi chạy

Trên Mac:

```bash
ipconfig getifaddr en0
openssl x509 -in "$HOME/phongmay-utm-certs.kvhTpM/server.pem" -noout -ext subjectAltName
```

Trên Windows:

```powershell
Test-NetConnection 172.16.1.67 -Port 8888
```

Nếu Windows UTM không nhận IP trong cùng subnet `172.16.0.0/22`, cần sửa Network của UTM sang Bridged hoặc cấu hình mạng phù hợp trước khi chạy Agent.
