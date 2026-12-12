# Demo Server–Client qua Tailscale

Ngày: 12/12/2026. Runbook chuẩn bị, chưa phải kết quả chạy thực tế.

## 1. Phạm vi minh họa

Tailscale tạo mạng riêng định tuyến IP (tailnet), không tạo broadcast domain Ethernet như LAN lớp 2. Dùng nó để demo TCP/TLS, JPEG, heartbeat và lệnh/ACK giữa các máy ở xa. Không dùng thành công của tailnet làm bằng chứng đã đạt yêu cầu UDP broadcast tự tìm Server. Phần UDP cần một phiên riêng với hai máy cùng LAN/bridge phù hợp.

Topology: một Server và nhiều Agent đều cài Tailscale; Agent kết nối trực tiếp tới IP Tailscale của Server. Không cần exit node, subnet router, port forwarding router hay public web endpoint cho mô hình này.

## 2. Chuẩn bị tailnet

1. Trưởng nhóm cài Tailscale từ https://tailscale.com/download trên máy Server và đăng nhập để tạo/chọn tailnet dành cho nhóm.
2. Mời từng thành viên vào cùng tailnet qua trang quản trị; mỗi người dùng tài khoản riêng, không chia sẻ mật khẩu. Cài và đăng nhập Tailscale trên từng máy chạy Agent.
3. Nếu dùng UTM, cài Tailscale **trong Windows guest**. Chỉ cài ở Mac host không tự làm Windows guest thành một node tailnet.
4. Duyệt thiết bị nếu tailnet yêu cầu approval. Ghi bảng hostname, IP Tailscale, vai trò, ClientId, chủ máy. Lấy IP thật bằng `tailscale ip -4`; các IP mẫu bên dưới phải được thay.
5. Kiểm access policy/grants của tailnet: cho Agent tới TCP 8888 của Server; cho máy quản trị tới TCP 5050. Không giả định mọi node đã được quyền truy cập. Việc cùng tailnet và việc ứng dụng cho phép đăng nhập là hai lớp riêng.

Trên mỗi client:

```powershell
tailscale status
tailscale ping 100.90.80.70
```

`100.90.80.70` chỉ là IP Server mẫu. Ghi trạng thái direct/relay; ping thành công chưa chứng minh cổng ứng dụng mở. Relay có thể ảnh hưởng độ trễ và thông lượng; không so số liệu đó với LAN vật lý mà bỏ qua đường truyền.

## 3. Chuẩn bị ứng dụng và certificate

Các máy phải dùng cùng phiên bản source/build. Restore và build trước buổi demo. Profile `dev` chỉ cho loopback nên không dùng với IP Tailscale. Sử dụng `lan` và giữ TLS/mTLS của ứng dụng dù Tailscale đã mã hóa đường mạng.

Điều kiện bắt buộc trước khi chạy: CA public, server certificate/key và certificate/key riêng cho từng Agent đã được cấp. Làm theo [hướng dẫn certificate](../05-dinh-huong-phat-trien/10-huong-dan-cau-hinh-bao-mat-local-lan.md). Tailscale không tự cấp client certificate phù hợp cho mTLS của ứng dụng này. Không copy CA private key xuống các máy.

- Server cert: SAN IP chứa IP Tailscale Server nếu chọn ví dụ IP bên dưới, EKU Server Authentication.
- Agent cert: EKU Client Authentication; URI SAN `urn:phongmay:agent:<ClientId>`.
- Agent thật: đặt `PHONGMAY_MASK_HOST_IDENTITY=false` để tránh nhiều máy đều dùng `host-master-pc`; ClientId hiện là `host-<hostname>` theo source. Kiểm đúng chữ hoa/thường của ClientId trước khi cấp URI SAN.
- Không dùng `--name` để tuyên bố native OS: nhánh này hiện tạo Agent synthetic. `--simulate` bị từ chối trong profile LAN.
- Browser quản trị phải tin CA cấp server cert qua quy trình trust của nhóm; dùng URL khớp SAN. Không bỏ qua cảnh báo cert để gọi HTTPS đã đạt.

Chưa có các file certificate thì dừng ở bước chuẩn bị; đổi profile hoặc tắt validation không thay thế provisioning.

## 4. Chạy Server (PowerShell Windows)

Mở PowerShell tại repo. Thay IP, đường dẫn và secrets mẫu:

```powershell
$env:PHONGMAY_SECURITY_PROFILE = 'lan'
$env:PHONGMAY_BIND_HOST = '100.90.80.70'
$env:PHONGMAY_CLUSTER_KEY = '<KEY-RIENG-CHUNG-CHO-NHOM>'
$env:PHONGMAY_ADMIN_PIN = '<PIN-RIENG>'
$env:PHONGMAY_REQUIRE_PIN_ON_LOCALHOST = 'true'
$env:PHONGMAY_CA_CERTIFICATE_PATH = 'C:\PhongMayCerts\ca.pem'
$env:PHONGMAY_SERVER_CERTIFICATE_PATH = 'C:\PhongMayCerts\server.pem'
$env:PHONGMAY_SERVER_PRIVATE_KEY_PATH = 'C:\PhongMayCerts\server.key'
$env:PHONGMAY_SERVER_IDENTITY_TYPE = 'ip'
$env:PHONGMAY_SERVER_IDENTITY = '100.90.80.70'
$env:PHONGMAY_TCP_PORT = '8888'
$env:PHONGMAY_HTTP_PORT = '5050'
$env:PHONGMAY_ALLOW_REAL_SHUTDOWN = 'false'
$env:PHONGMAY_ALLOW_OS_CAPTURE = 'false'
$env:PHONGMAY_DEMO_LOG_DIR = "$PWD\logs\tailscale-demo"
dotnet run --project .\src\QuanLyPhongMay.Server\QuanLyPhongMay.Server.csproj --no-launch-profile
```

Server Mac dùng cùng tên biến qua `export TEN_BIEN='gia-tri'`, đường dẫn PEM trên Mac và project path dùng `/`. Không dùng script `demo-logs-macos.sh` cho ca này vì script ép profile dev/loopback.

Chỉ mở firewall inbound trên Server cho IP Tailscale các client được chọn và cổng TCP 8888/5050. Ví dụ PowerShell Administrator, thay đủ IP thật:

```powershell
New-NetFirewallRule -DisplayName 'PhongMay-Tailnet-TCP' -Direction Inbound -Action Allow -Protocol TCP -LocalAddress 100.90.80.70 -LocalPort 8888,5050 -RemoteAddress 100.90.80.71,100.90.80.72 -Profile Any
```

Rule dùng Any để không lệ thuộc loại network của adapter nhưng vẫn giới hạn local/remote IP và cổng; có thể tách 5050 chỉ cho máy quản trị. Không mở mọi địa chỉ hoặc tắt firewall. UDP 9999 không cần cho manual TCP path này.

## 5. Chạy từng Agent (Windows)

```powershell
$env:PHONGMAY_SECURITY_PROFILE = 'lan'
$env:PHONGMAY_BIND_HOST = '127.0.0.1'
$env:PHONGMAY_CLUSTER_KEY = '<CUNG-KEY-VOI-SERVER>'
$env:PHONGMAY_MASK_HOST_IDENTITY = 'false'
$env:PHONGMAY_CA_CERTIFICATE_PATH = 'C:\PhongMayCerts\ca.pem'
$env:PHONGMAY_AGENT_CERTIFICATE_PATH = 'C:\PhongMayCerts\agent.pem'
$env:PHONGMAY_AGENT_PRIVATE_KEY_PATH = 'C:\PhongMayCerts\agent.key'
$env:PHONGMAY_AGENT_IDENTITY_TYPE = 'uri'
Remove-Item Env:PHONGMAY_AGENT_IDENTITY -ErrorAction SilentlyContinue
$env:PHONGMAY_EXPECTED_SERVER_IDENTITY_TYPE = 'ip'
$env:PHONGMAY_EXPECTED_SERVER_IDENTITY = '100.90.80.70'
$env:PHONGMAY_TCP_PORT = '8888'
$env:PHONGMAY_ALLOW_REAL_SHUTDOWN = 'false'
$env:PHONGMAY_ALLOW_OS_CAPTURE = 'false'
Test-NetConnection 100.90.80.70 -Port 8888
dotnet run --project .\src\QuanLyPhongMay.Agent\QuanLyPhongMay.Agent.csproj -- --server 100.90.80.70
```

Đảm bảo `.env` cũng không chứa custom Agent identity cũ: bỏ biến process không xóa giá trị fallback trong `.env`. Không thêm `--simulate` hoặc `--name` cho Agent thật. Mỗi máy cần hostname/ClientId duy nhất.

## 6. Kiểm tra và thuyết trình

1. Mở `https://100.90.80.70:5050` từ máy quản trị. Cert phải hợp lệ, đăng nhập đúng quyền.
2. Xem `connection.log`: TLS thành công rồi application identity mapping/đăng ký máy; chỉ TLS handshake chưa đủ.
3. Xem `heartbeat.log`: PING/PONG và RTT. Xem `stream.log`: frame tăng. Khi capture thật tắt, hình là mô phỏng; không mô tả là desktop Windows thật.
4. Gửi lệnh cho một Agent. Kiểm `commands.log` và Dashboard: Agent chưa có native lock/alert phải báo unsupported/failed; đó không phải lỗi đường truyền Tailscale. Không hứa thao tác OS khi adapter chưa triển khai.
5. Dừng Agent bằng Ctrl+C; quan sát offline. Khởi động lại, xác nhận session mới và heartbeat phục hồi. Không tắt Tailscale nếu đang dùng nó làm đường điều khiển duy nhất tới máy.
6. Tăng dần số client sau khi một máy đã ổn. Ghi direct/relay, FPS, RTT, CPU/RAM và thời gian chạy. Đo qua tailnet/Internet phải ghi đúng tên môi trường, không gọi là benchmark LAN phòng máy.

Lời dẫn: “Các máy tham gia cùng mạng riêng Tailscale. Chúng tôi cấu hình IP Server để minh họa kênh TCP mTLS, JPEG và lệnh/ACK. UDP broadcast tự phát hiện máy được nghiệm thu riêng trên LAN lớp 2.”

## 7. Terminal log và xử lý lỗi

Server Windows: mở từng PowerShell tại repo và chạy `Get-Content .\logs\tailscale-demo\heartbeat.log -Tail 40 -Wait`; đổi tên thành startup/discovery/connection/commands/stream/auth để xem nhóm khác. Khi file xoay mà viewer ngừng cập nhật, chạy lại lệnh. File discovery có thể ghi broadcast trên NIC cục bộ; không coi đó là broadcast đi qua tailnet.

| Hiện tượng | Kiểm tra |
|---|---|
| Không thấy peer | đăng nhập đúng tailnet, approval, thiết bị online |
| Tailscale ping được nhưng TCP fail | Server bind đúng IP, process chạy, policy/grants và firewall |
| TCP được nhưng registry không có máy | CA/EKU/SAN, ClientId, key HMAC, clock, log TLS/handshake |
| Browser báo cert lỗi | CA trust và SAN khớp IP/hostname trong URL |
| Agent bị thay thế liên tục | ClientId trùng; mask identity hoặc hostname/cert sai |
| JPEG chậm | direct/relay, đường Internet, tải CPU và cấu hình ảnh |
| UDP không tự tìm Server | dự kiến trên Tailscale; dùng --server, test broadcast trên LAN riêng |

## 8. Kết thúc và minh chứng

Dừng Agent rồi Server bằng Ctrl+C; lưu log đã che secrets, danh sách IP/ClientId, commit/OS/SDK, đường direct/relay và pass/fail từng bước. Nếu rule firewall chỉ dùng cho demo, vô hiệu hóa bằng `Disable-NetFirewallRule -DisplayName 'PhongMay-Tailnet-TCP'`. Thu hồi thiết bị/thành viên demo không còn dùng trong trang quản trị.

## Nguồn và giới hạn

- [Tailscale download](https://tailscale.com/download)
- [CLI và kiểm tra peer](https://tailscale.com/docs/reference/tailscale-cli)
- [Direct và relay](https://tailscale.com/docs/reference/connection-types)
- [Phân biệt ping với TCP port](https://tailscale.com/docs/reference/troubleshooting/network-configuration/tcp-connection-two-devices)

Tài liệu được đối chiếu CLI Agent và cấu hình hiện tại; chưa cài tailnet, cấp certificate hay chạy thử giữa các máy trong lượt viết này.
