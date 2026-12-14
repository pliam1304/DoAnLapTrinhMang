# Biên bản thử nghiệm Mac Server – Windows 11 UTM Agent

Ngày thử: 12/12/2026 (giờ Việt Nam). Biên bản này tổng hợp thao tác đã báo trong phiên, ảnh Dashboard và log Server còn trên Mac. [Runbook cấu hình](11-macos-server-utm-windows-client.md) là tài liệu để lặp lại; kết quả dưới đây là của một máy ảo, chưa phải thử tải 30 máy.

## Kiểm tra mạng trước khi lặp lại bài thử

**Địa chỉ `172.20.10.4` trong nhật ký là IP Mac ngày 12/12/2026.** Khi chạy lại, lấy địa chỉ ở thời điểm thử và ghi vào bảng dưới đây. Các lệnh trong phần nhật ký lưu lại phiên cũ.

Trên Mac, chạy hai lệnh sau theo thứ tự.

```bash
networksetup -listallhardwareports
ifconfig
```

Tìm dòng `Device` dưới `Hardware Port: Wi-Fi` hoặc Ethernet đang kết nối với UTM. Trong kết quả lệnh thứ hai, tìm khối cùng tên thiết bị, kiểm tra `status: active` và đọc IPv4 sau `inet`. Ví dụ `inet 172.16.1.67 netmask 0xfffffc00 broadcast 172.16.3.255` cho biết Mac ở mạng `172.16.0.0/22`. Dùng `172.16.1.67` cho kết nối trực tiếp. Địa chỉ cuối dòng dùng để quảng bá UDP.

Trên Windows, chạy `ipconfig /all` và đọc IPv4 cùng Subnet Mask của Ethernet đang hoạt động. Với mặt nạ `255.255.252.0`, Windows có thể ở `172.16.2.x` và vẫn cùng mạng với Mac trong ví dụ. Nếu Windows có IP `169.254.x.x`, kiểm tra DHCP và cổng bridge của UTM trước.

| Ghi nhận cho lần chạy mới | Giá trị đo được |
|---|---|
| Ngày giờ, nhánh và commit | … |
| Cổng Mac, IPv4, mặt nạ, broadcast | … |
| Cổng Windows, IPv4, mặt nạ, ClientId | … |
| IP trong SAN và hạn của `server.pem` | … |
| TCP, UDP, HTTPS và URL dashboard | … |

### Chọn cách cấu hình và khởi chạy

Đọc [hướng dẫn 11](11-macos-server-utm-windows-client.md) để đối chiếu tệp, cấu hình khóa cụm giống nhau và chuẩn bị chứng thư nếu đây là lần đầu. Chỉ chọn một trong hai cách cho mỗi lần thử.

**Dùng script.** Chạy từ thư mục gốc dự án trên Mac. Đổi tên cổng và đường dẫn theo máy đang dùng.

```bash
export PHONGMAY_NETWORK_INTERFACE=en0
export PHONGMAY_CERT_DIR="$HOME/phongmay-utm-certs.kvhTpM"
zsh scripts/lan-server-macos.sh
```

Ghi nhận script giữ hay cấp lại `server.pem`. Sau khi Server lắng nghe, chạy trên Windows với IP Mac vừa đo. Nếu kiểm tra TCP thất bại, kiểm tra IP, cổng, firewall và định tuyến trước khi chạy Agent.

```powershell
Set-Location C:\Projects\DoAnLapTrinhMang
$ServerIp = '172.16.1.67'
Test-NetConnection $ServerIp -Port 8888
.\scripts\lan-agent-windows.ps1 -ServerIp $ServerIp
```

**Cấu hình thủ công.** Làm theo cách B của tài liệu 11. Cập nhật SAN trong `server.pem` khi IP thay đổi. Trên Mac, đặt `PHONGMAY_BIND_HOST` và `PHONGMAY_SERVER_IDENTITY` trong `.env` hoặc Terminal. Trên Windows, đặt `PHONGMAY_EXPECTED_SERVER_IDENTITY` và truyền cùng IP vào `--server`. Khi chỉ đổi mạng, giữ bộ tệp `C:\PhongMayCerts` hiện có. Nếu dùng cổng TCP khác, thay 8888 trong phép thử và đặt cùng cổng ở hai đầu.

### Đọc kết quả theo từng lớp

| Dấu hiệu | Điều đã xác nhận |
|---|---|
| `TcpTestSucceeded : True` | Windows mở được kết nối TCP đến cổng Server. |
| `TLS authenticated` | Bắt tay TLS thành công. Tiếp tục kiểm tra danh tính và khóa cụm. |
| `PONG accepted` và máy hiện Online | Server đã nhận phản hồi từ phiên Agent. |
| Bộ đếm JPEG tăng và ảnh thay đổi khi thao tác trên Windows | Luồng ảnh tới được dashboard. Mở `https://<IPv4-Mac>:5050` với cổng thực tế của phiên. |

Nếu cần lưu log như phiên cũ, đặt `export PHONGMAY_DEMO_LOG_DIR="$(mktemp -d /tmp/phongmay-utm-logs.XXXXXX)"` và cấu hình PIN quản trị trước khi chạy Server. Dùng đường dẫn vừa tạo khi đọc log. Xem mục 6 của tài liệu 11.

## Môi trường đã ghi nhận ngày 12/12/2026

Mac chạy Server/Dashboard trên `172.20.10.4`, Windows 11 UTM chạy Agent thật với hostname `DESKTOP-78339H3`, địa chỉ `172.20.10.2`. Server nghe UDP `9999`, TCP mTLS `8888`, Dashboard HTTPS `5050`; profile `lan`, simulator tắt. UTM có interface Windows hiển thị `Ethernet 2`. Hai địa chỉ thuộc cùng dải `172.20.10.x`, nhưng chưa lưu subnet mask, mode network UTM hay packet capture để chứng minh chung broadcast domain.

Trên Windows, `Test-NetConnection 172.20.10.4 -Port 8888` trả `TcpTestSucceeded : True`, chứng minh có đường TCP đến Server. Dashboard trên Mac mở tại `https://172.20.10.4:5050`. Trình duyệt từng hiển thị “Not Secure”; phiên này chưa ghi bằng chứng CA đã được browser tin cậy, nên không ghi nhận kiểm thử browser trust là đạt.

Source Windows nằm tại `C:\Projects\DoAnLapTrinhMang`; `dotnet clean`/`dotnet build` Agent thành công với 0 warning, 0 error. Source đã pull bản sửa Windows TLS ở commit `8e0bee2` trên branch `codex/nguyen-network-hardening`. Không lưu phiên bản UTM/.NET SDK hay commit chính xác của lần chạy thành công sau cùng; người lặp lại cần ghi bổ sung.

## Nhật ký lệnh đã chạy và ý nghĩa

Các lệnh dưới đây được trích từ terminal đã gửi trong phiên. Giá trị khóa bí mật được thay bằng `KEY-GIỐNG-MAC`, không ghi khóa thật vào tài liệu.

### 1. Cấu hình Agent trên Windows

```powershell
Set-Location C:\Projects\DoAnLapTrinhMang
$env:PHONGMAY_SECURITY_PROFILE = 'lan'
$env:PHONGMAY_BIND_HOST = '127.0.0.1'
$env:PHONGMAY_TCP_PORT = '8888'
$env:PHONGMAY_UDP_PORT = '9999'
$env:PHONGMAY_EXPECTED_SERVER_IDENTITY_TYPE = 'ip'
$env:PHONGMAY_EXPECTED_SERVER_IDENTITY = '172.20.10.4'
$env:PHONGMAY_CLUSTER_KEY = 'KEY-GIỐNG-MAC'
$env:PHONGMAY_CA_CERTIFICATE_PATH = 'C:\PhongMayCerts\ca.pem'
$env:PHONGMAY_AGENT_CERTIFICATE_PATH = 'C:\PhongMayCerts\agent.pem'
$env:PHONGMAY_AGENT_PRIVATE_KEY_PATH = 'C:\PhongMayCerts\agent.key'
$env:PHONGMAY_AGENT_IDENTITY_TYPE = 'uri'
$env:PHONGMAY_MASK_HOST_IDENTITY = 'false'
```

`Set-Location` chọn đúng source. Các biến `PHONGMAY_*` chỉ có hiệu lực trong cửa sổ PowerShell hiện tại và các process con; chúng chọn profile LAN, cổng, địa chỉ Server, cluster key, CA và cặp certificate của Agent. `PHONGMAY_BIND_HOST=127.0.0.1` chỉ là địa chỉ bind cục bộ của Agent, không phải địa chỉ Server.

Kiểm tra biến và file certificate:

```powershell
'[' + $env:PHONGMAY_SECURITY_PROFILE + ']'
'[' + $env:PHONGMAY_EXPECTED_SERVER_IDENTITY + ']'
Test-Path 'C:\PhongMayCerts\ca.pem'
Test-Path 'C:\PhongMayCerts\agent.pem'
Test-Path 'C:\PhongMayCerts\agent.key'
```

Kết quả đã nhận là `[lan]`, `[172.20.10.4]`, sau đó ba dòng `True`. Điều này chỉ xác nhận biến và file tồn tại; không xác nhận certificate đúng CA hay đúng SAN.

### 2. Kiểm tra đường TCP trước khi chạy Agent

```powershell
Test-NetConnection 172.20.10.4 -Port 8888
```

Lệnh này thử TCP từ Windows đến cổng mTLS của Mac. Kết quả `TcpTestSucceeded : True`, `SourceAddress : 172.20.10.2`, `RemoteAddress : 172.20.10.4` chứng minh firewall/định tuyến cho phép mở socket. Nó chưa chứng minh TLS, cluster key hoặc handshake ứng dụng đúng.

### 3. Kiểm tra certificate

Trên Mac đã chạy:

```bash
openssl x509 -in /Users/caotiendattx/phongmay-utm-certs.kvhTpM/server.pem \\
  -noout -dates -ext subjectAltName -ext extendedKeyUsage
```

Lệnh đọc thời hạn, SAN và EKU của certificate Server; kết quả có EKU `TLS Web Server Authentication`. Trên Windows đã dùng `certutil -dump C:\PhongMayCerts\agent.pem` để xem certificate Agent. Hai bước này giúp phân biệt lỗi certificate/SAN với lỗi giao thức, nhưng không in private key.

### 4. Khởi chạy Agent

```powershell
dotnet run --project .\src\QuanLyPhongMay.Agent\QuanLyPhongMay.Agent.csproj `
  --no-launch-profile `
  --server 172.20.10.4
```

`--no-launch-profile` tránh biến môi trường ẩn từ `launchSettings`; `--server` chỉ định Server bằng IP để loại UDP discovery trong bài kiểm tra TCP đầu tiên. Khi thành công, terminal in:

```text
[QuanLyPhongMay.Agent] Đang khởi chạy Máy trạm thật: DESKTOP-78339H3 (172.20.10.2) -> Kết nối tới Server 172.20.10.4:8888
[TCP Connected] DESKTOP-78339H3 (172.20.10.2) đã kết nối tới Server 172.20.10.4:8888
```

### 5. Đọc log Server trên Mac

```bash
tail -n 15 /private/tmp/phongmay-utm-logs.xT86Xa/connection.log
tail -n 15 /private/tmp/phongmay-utm-logs.xT86Xa/auth.log
```

`tail` lấy các dòng mới nhất để đối chiếu thời điểm Agent kết nối. `connection.log` cho biết socket/TLS; `auth.log` cho biết xác thực ứng dụng. Có thể xem thêm heartbeat và luồng ảnh:

```bash
tail -n 30 /private/tmp/phongmay-utm-logs.xT86Xa/heartbeat.log
tail -n 30 /private/tmp/phongmay-utm-logs.xT86Xa/stream.log
```

### 6. Mở Dashboard

Trên Mac mở `https://172.20.10.4:5050`. Dashboard phải hiển thị máy `DESKTOP-78339H3`; bộ đếm máy trạm tăng lên và log giao thức có TCP/heartbeat/stream. Cảnh báo “Not Secure” chỉ liên quan browser chưa tin CA, không phải bằng chứng TCP thất bại.

## Lỗi gặp phải, nguyên nhân và cách sửa

1. `Cannot determine the frame size or a corrupted frame was received`: TCP đã nhận dữ liệu nhưng TLS/application framing chưa hợp lệ. Kiểm tra lại Agent đang nói đúng cổng `8888`, đúng profile và không chạy nhầm process; đọc log Agent cùng thời điểm thay vì kết luận chỉ từ Server.

2. `Received an unexpected EOF or 0 bytes from the transport stream`: peer đóng socket trong lúc handshake. Đây là triệu chứng của lần handshake thất bại, không phải lỗi UDP. Sau khi sửa lỗi certificate/TLS, lỗi này biến mất.

3. `Authentication failed because the platform does not support ephemeral keys`: Windows Schannel không chấp nhận private key ephemeral được tạo khi nạp PEM. Loader đã được sửa để đóng gói cặp PEM thành PKCS#12 và dùng `PersistKeySet` (commit `8e0bee2`), rồi build/test lại.

4. Dashboard báo `Sai khóa xác thực PHONGMAY_CLUSTER_KEY` khi hai tiến trình dùng khóa khác nhau. Đặt cùng khóa trong cấu hình cục bộ của hai máy, kiểm tra biến môi trường cũ có ghi đè `.env` hay không, rồi khởi động lại cả hai. Giữ giá trị khóa ngoài ảnh chụp và nhật ký.

5. Dashboard vẫn 0 dù Agent in `[TCP Connected]`: dòng console chỉ nói socket kết nối, không đủ chứng minh application handshake. Cần chờ `TLS authenticated`, `PONG accepted`, frame JPEG tăng và Dashboard có card máy trạm.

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

Phiên kết nối ban đầu chỉ xác nhận Server nhận JPEG. Các bài thử sau đã kiểm tra ảnh desktop Windows, tắt thật, trình chiếu và chuyển tệp trên cùng VM. Xem [biên bản tính năng LAN](15-tinh-nang-phong-may-lan.md).

Để lặp lại, dùng [runbook Mac/UTM](11-macos-server-utm-windows-client.md), giữ cùng CA/cert/ClientId và đặt cùng cluster key qua cấu hình cục bộ trên hai process. Kiểm tra `Test-NetConnection`, rồi chạy Agent `--server` trước để nghiệm thu TCP/TLS; sau đó bỏ `--server` để kiểm UDP discovery. Lưu log `startup`, `discovery`, `connection`, `heartbeat`, `stream`, `auth`, `commands` cùng ảnh Dashboard đã che thông tin nhạy cảm. Log phiên này nằm ở `/private/tmp/phongmay-utm-logs.xT86Xa/` và có thể mất khi hệ thống dọn thư mục tạm.
